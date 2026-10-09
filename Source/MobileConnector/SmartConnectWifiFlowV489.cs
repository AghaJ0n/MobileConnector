using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using MRR.MobileConnector.Services;

namespace MRR.MobileConnector;

/// <summary>
/// Smart Connect Wi-Fi flow for 4.8.9.
/// It connects every live mDNS connect endpoint before deciding which phone is ready.
/// One physical phone is de-duplicated by IP even if Android rotates its ADB port.
/// </summary>
internal sealed class SmartConnectWifiFlowV489 : IDisposable
{
    private const string PairGuideTag = "MobileConnector.PairGuideAction.V489";
    private static readonly ConditionalWeakTable<SmartConnectVisualForm, SmartConnectWifiFlowV489> Instances = new();

    private readonly SmartConnectVisualForm _form;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 600 };
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Button? _wifiButton;
    private readonly Button? _usbButton;
    private readonly Button? _primary;

    private ToolRuntime? _runtime;
    private bool _wifiSelected;
    private bool _armed;
    private bool _running;
    private DateTime _armedAtUtc;

    private SmartConnectWifiFlowV489(SmartConnectVisualForm form)
    {
        _form = form;
        _wifiButton = GetPrivateField<Button>("_wifiMode");
        _usbButton = GetPrivateField<Button>("_usbMode");
        _primary = GetPrivateField<Button>("_primary");

        if (_wifiButton is not null)
        {
            _wifiButton.Click += (_, _) =>
            {
                _wifiSelected = true;
                _armed = false;
            };
        }

        if (_usbButton is not null)
        {
            _usbButton.Click += (_, _) =>
            {
                _wifiSelected = false;
                _armed = false;
            };
        }

        if (_primary is not null)
        {
            _primary.MouseDown += (_, _) =>
            {
                if (!_wifiSelected || !ShouldArm(_primary.Text)) return;
                _armed = true;
                _armedAtUtc = DateTime.UtcNow;
            };
        }

        _timer.Tick += async (_, _) => await TimerTickAsync();
        _form.Shown += (_, _) => _timer.Start();
        _form.FormClosed += (_, _) => Dispose();
    }

    public static void Attach(SmartConnectVisualForm form)
    {
        if (Instances.TryGetValue(form, out _)) return;
        var helper = new SmartConnectWifiFlowV489(form);
        Instances.Add(form, helper);
    }

    private static bool ShouldArm(string text) =>
        text.Contains("Wireless debugging", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("بررسی", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("Pairing", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("دوباره", StringComparison.OrdinalIgnoreCase);

    private async Task TimerTickAsync()
    {
        PatchWifiGuideDialog();

        if (_running || !_wifiSelected || !_armed || _form.IsDisposed || !_form.Visible) return;
        if (DateTime.UtcNow - _armedAtUtc < TimeSpan.FromMilliseconds(1000)) return;
        if (_primary is null || !_primary.Enabled) return;

        _running = true;
        try
        {
            await CompleteWifiConnectionAsync();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _armed = false;
            SetIncompleteStatus("اتصال Wi‑Fi کامل نشد", Friendly(ex.Message));
        }
        finally
        {
            _running = false;
        }
    }

    private void PatchWifiGuideDialog()
    {
        if (!_wifiSelected || _form.IsDisposed) return;

        foreach (Form dialog in Application.OpenForms.Cast<Form>().ToArray())
        {
            if (ReferenceEquals(dialog, _form) || dialog.IsDisposed ||
                !dialog.Text.Contains("Wi", StringComparison.OrdinalIgnoreCase))
                continue;

            Button? action = EnumerateControls(dialog)
                .OfType<Button>()
                .FirstOrDefault(b => b.Text.Contains("متوجه شدم", StringComparison.OrdinalIgnoreCase));

            if (action is null || Equals(action.Tag, PairGuideTag)) continue;

            action.Text = "کد Pairing را دارم";
            action.Tag = PairGuideTag;
            action.Click += (_, _) =>
            {
                if (_form.IsDisposed || !_form.IsHandleCreated) return;
                _form.BeginInvoke(new Action(() => _ = BeginPairingFromGuideAsync()));
            };
        }
    }

    private static IEnumerable<Control> EnumerateControls(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control nested in EnumerateControls(child))
                yield return nested;
        }
    }

    private async Task BeginPairingFromGuideAsync()
    {
        if (_running || !_wifiSelected || _form.IsDisposed) return;

        _running = true;
        _armed = false;
        try
        {
            _runtime ??= ToolRuntime.GetOrAsk(_form);
            if (_runtime is null) return;

            SetPairingDiscoveryStatus();

            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(18);
            while (DateTime.UtcNow < deadline)
            {
                var services = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
                var pairing = services.FirstOrDefault(s => s.ServiceType == "pairing");
                if (pairing is not null)
                {
                    await PairAndPrepareAsync(pairing);
                    return;
                }

                await Task.Delay(500, _lifetime.Token);
            }

            var ready = await GetReadyWifiDevicesAsync();
            if (ready.Count > 0)
            {
                await HandleReadyDevicesAsync(ready, autoLaunchSingle: false);
                return;
            }

            SetIncompleteStatus(
                "صفحه Pairing گوشی پیدا نشد",
                "روی گوشی Wireless debugging → Pair device with pairing code را باز نگه دار و دوباره امتحان کن.");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            SetIncompleteStatus("Pairing کامل نشد", Friendly(ex.Message));
        }
        finally
        {
            _running = false;
        }
    }

    private async Task PairAndPrepareAsync(AdbMdnsService pairing)
    {
        if (_runtime is null) return;

        string? code = ShowPairCodeOnly(pairing);
        if (code is null)
        {
            SetIncompleteStatus("Pairing لغو شد", "وقتی کد ۶ رقمی روی گوشی آماده بود دوباره ادامه بده.");
            return;
        }

        SetLabel("_badge", "در حال Pairing");
        SetLabel("_title", "دارم گوشی را جفت می‌کنم…");
        SetLabel("_message", "فقط کد ۶ رقمی لازم است؛ IP و Port را برنامه خودش پیدا می‌کند.");
        SetLabel("_detail", pairing.Endpoint);
        if (_primary is not null)
        {
            _primary.Text = "در حال Pairing…";
            _primary.Enabled = false;
        }

        var pairResult = await AdbClient.PairAsync(_runtime, pairing.Endpoint, code, _lifetime.Token);
        if (!pairResult.Ok || !pairResult.Output.Contains("success", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(pairResult.Output)
                ? "کد Pairing پذیرفته نشد. یک کد جدید بگیر و دوباره امتحان کن."
                : pairResult.Output);

        await ConnectAllAdvertisedEndpointsAsync(preferredIp: pairing.Ip);

        var ready = await WaitForReadyWifiDevicesAsync(
            TimeSpan.FromSeconds(15),
            TimeSpan.FromSeconds(2.2));

        if (ready.Count == 0)
            throw new InvalidOperationException("ADB هنوز هیچ گوشی Wi‑Fi را با state=device تأیید نکرد.");

        await HandleReadyDevicesAsync(ready, autoLaunchSingle: true);
    }

    private string? ShowPairCodeOnly(AdbMdnsService service)
    {
        MethodInfo? method = typeof(SmartConnectVisualForm).GetMethod(
            "ShowPairCodeDialog", BindingFlags.Instance | BindingFlags.NonPublic);
        if (method is null)
            throw new MissingMethodException(nameof(SmartConnectVisualForm), "ShowPairCodeDialog");

        object? result = method.Invoke(_form, new object[] { service });
        return result as string;
    }

    private async Task CompleteWifiConnectionAsync()
    {
        _runtime ??= ToolRuntime.GetOrAsk(_form);
        if (_runtime is null)
        {
            _armed = false;
            return;
        }

        var services = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
        var connectServices = services
            .Where(s => s.ServiceType == "connect")
            .GroupBy(s => s.Endpoint, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        if (connectServices.Count == 0)
        {
            var alreadyReady = await GetReadyWifiDevicesAsync();
            if (alreadyReady.Count > 0)
            {
                await HandleReadyDevicesAsync(alreadyReady, autoLaunchSingle: false);
                return;
            }

            if (services.Any(s => s.ServiceType == "pairing"))
            {
                _armed = false;
                SetIncompleteStatus(
                    "کد Pairing آماده است",
                    "راهنمای Wi‑Fi را باز کن و روی «کد Pairing را دارم» بزن.");
            }
            return;
        }

        await ConnectAllAdvertisedEndpointsAsync();

        var ready = await WaitForReadyWifiDevicesAsync(
            TimeSpan.FromSeconds(12),
            TimeSpan.FromSeconds(2.2));

        if (ready.Count > 0)
        {
            await HandleReadyDevicesAsync(ready, autoLaunchSingle: true);
            return;
        }

        _armed = false;
        SetIncompleteStatus(
            "گوشی روی شبکه پیدا شد، اما هنوز متصل نشده",
            "ADB هیچ‌کدام از گوشی‌های پیدا‌شده را با state=device تأیید نکرد.");
    }

    private async Task ConnectAllAdvertisedEndpointsAsync(string? preferredIp = null)
    {
        if (_runtime is null) return;

        var services = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
        var endpoints = services
            .Where(s => s.ServiceType == "connect")
            .GroupBy(s => s.Endpoint, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderByDescending(s => preferredIp is not null &&
                                    s.Ip.Equals(preferredIp, StringComparison.OrdinalIgnoreCase))
            .ThenBy(s => s.Ip, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (endpoints.Count == 0)
            return;

        SetConnectingStatus(endpoints.Count);

        int succeeded = 0;
        string? lastFailure = null;
        foreach (var endpoint in endpoints)
        {
            var result = await AdbClient.ConnectAsync(_runtime, endpoint.Endpoint, _lifetime.Token);
            if (ConnectFailed(result))
            {
                lastFailure = Friendly(result.Output);
                continue;
            }

            succeeded++;
        }

        if (succeeded == 0 && !string.IsNullOrWhiteSpace(lastFailure))
            throw new InvalidOperationException(lastFailure);
    }

    private async Task<IReadOnlyList<AndroidDevice>> WaitForReadyWifiDevicesAsync(
        TimeSpan timeout,
        TimeSpan singleDeviceSettle)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        DateTime? singleSeenAt = null;
        IReadOnlyList<AndroidDevice> last = Array.Empty<AndroidDevice>();

        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(450, _lifetime.Token);
            var ready = await GetReadyWifiDevicesAsync();
            last = ready;

            if (ready.Count > 1)
                return ready;

            if (ready.Count == 1)
            {
                singleSeenAt ??= DateTime.UtcNow;
                if (DateTime.UtcNow - singleSeenAt.Value >= singleDeviceSettle)
                    return ready;
            }
            else
            {
                singleSeenAt = null;
            }
        }

        return last;
    }

    private async Task<IReadOnlyList<AndroidDevice>> GetReadyWifiDevicesAsync()
    {
        if (_runtime is null) return Array.Empty<AndroidDevice>();

        var devices = await AdbClient.DevicesAsync(_runtime, _lifetime.Token);
        var ready = devices
            .Where(d => d.Link.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase) &&
                        d.State.Equals("device", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (ready.Count <= 1) return ready;

        var services = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
        var liveEndpoints = services
            .Where(s => s.ServiceType == "connect")
            .Select(s => s.Endpoint)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        string DeviceKey(AndroidDevice device) =>
            AdbClient.TryGetEndpointAddress(device.Serial, out string address)
                ? "ip:" + address
                : "serial:" + device.Serial;

        return ready
            .GroupBy(DeviceKey, StringComparer.OrdinalIgnoreCase)
            .Select(group => group
                .OrderByDescending(device => liveEndpoints.Contains(device.Serial))
                .ThenByDescending(device => device.Serial, StringComparer.OrdinalIgnoreCase)
                .First())
            .ToList();
    }

    private async Task HandleReadyDevicesAsync(
        IReadOnlyList<AndroidDevice> ready,
        bool autoLaunchSingle)
    {
        _armed = false;
        if (ready.Count == 0) return;

        if (ready.Count == 1)
        {
            ApplyReadyState(ready);
            if (autoLaunchSingle)
                await MirrorDeviceFromHelperAsync(ready[0]);
            return;
        }

        ApplyReadyState(ready);
        SetPrimaryAction(() => ChooseAndMirrorFromHelperAsync(ready));
        await ChooseAndMirrorFromHelperAsync(ready);
    }

    private async Task MirrorDeviceFromHelperAsync(AndroidDevice device)
    {
        MethodInfo? mirror = typeof(SmartConnectVisualForm).GetMethod(
            "MirrorDeviceAsync", BindingFlags.Instance | BindingFlags.NonPublic);
        if (mirror is null)
            throw new MissingMethodException(nameof(SmartConnectVisualForm), "MirrorDeviceAsync");

        object? invocation = mirror.Invoke(_form, new object[] { device });
        if (invocation is Task task)
            await task;
        else
            throw new InvalidOperationException("مسیر نمایش گوشی آماده نیست.");
    }

    private async Task ChooseAndMirrorFromHelperAsync(IReadOnlyList<AndroidDevice> devices)
    {
        if (devices.Count == 0) return;

        AndroidDevice? selected = ShowDevicePicker(devices);
        if (selected is not null)
            await MirrorDeviceFromHelperAsync(selected);
    }

    private AndroidDevice? ShowDevicePicker(IReadOnlyList<AndroidDevice> devices)
    {
        using var dialog = new Form
        {
            Text = "انتخاب گوشی",
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(590, 250),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            BackColor = Color.FromArgb(246, 248, 252),
            Font = new Font("Segoe UI", 10f),
            RightToLeft = RightToLeft.Yes,
            RightToLeftLayout = false
        };
        try { dialog.Icon = _form.Icon; } catch { }

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 4,
            ColumnCount = 1,
            Padding = new Padding(24),
            Margin = Padding.Empty,
            BackColor = dialog.BackColor,
            RightToLeft = RightToLeft.Yes
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        root.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "کدام گوشی را می‌خواهی نمایش بدهم؟",
            ForeColor = Color.FromArgb(20, 32, 49),
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight,
            RightToLeft = RightToLeft.Yes
        }, 0, 0);

        root.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = $"{devices.Count} گوشی روی Wi‑Fi آماده‌اند.",
            ForeColor = Color.FromArgb(103, 116, 135),
            Font = new Font("Segoe UI", 9.3f),
            TextAlign = ContentAlignment.MiddleRight,
            RightToLeft = RightToLeft.Yes
        }, 0, 1);

        var combo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            RightToLeft = RightToLeft.No,
            Font = new Font("Segoe UI", 10.5f),
            FlatStyle = FlatStyle.Flat
        };

        foreach (var device in devices)
        {
            string ip = AdbClient.TryGetEndpointAddress(device.Serial, out string address)
                ? address
                : device.Serial;
            combo.Items.Add($"{CleanModel(device.Model)} — {ip}");
        }

        combo.SelectedIndex = 0;
        root.Controls.Add(combo, 0, 2);

        var buttonHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(0, 8, 0, 0)
        };
        buttonHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        buttonHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 245));
        buttonHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        var ok = new Button
        {
            Text = "نمایش این گوشی",
            Dock = DockStyle.Fill,
            DialogResult = DialogResult.OK,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 10.2f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        ok.FlatAppearance.BorderSize = 0;
        buttonHost.Controls.Add(ok, 1, 0);
        root.Controls.Add(buttonHost, 0, 3);

        dialog.Controls.Add(root);
        dialog.AcceptButton = ok;

        return dialog.ShowDialog(_form) == DialogResult.OK
            ? devices[combo.SelectedIndex]
            : null;
    }

    private void ApplyReadyState(IReadOnlyList<AndroidDevice> ready)
    {
        if (ready.Count == 0) return;
        _armed = false;

        Type formType = typeof(SmartConnectVisualForm);
        Type kindType = formType.GetNestedType("SmartStateKind", BindingFlags.NonPublic)
            ?? throw new MissingMemberException(nameof(SmartConnectVisualForm), "SmartStateKind");
        Type modeType = formType.GetNestedType("ConnectionMode", BindingFlags.NonPublic)
            ?? throw new MissingMemberException(nameof(SmartConnectVisualForm), "ConnectionMode");
        Type snapshotType = formType.GetNestedType("SmartSnapshot", BindingFlags.NonPublic)
            ?? throw new MissingMemberException(nameof(SmartConnectVisualForm), "SmartSnapshot");

        object kind = Enum.Parse(kindType, ready.Count == 1 ? "Ready" : "Multiple");
        object mode = Enum.Parse(modeType, "Wifi");
        ConstructorInfo ctor = snapshotType
            .GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(c => c.GetParameters().Length == 7)
            ?? throw new MissingMethodException("SmartSnapshot primary constructor not found.");

        object snapshot = ctor.Invoke(new object?[]
        {
            kind,
            mode,
            ready.Count == 1 ? ready[0] : null,
            null,
            ready.Count > 1 ? ready : null,
            null,
            null
        });

        MethodInfo apply = formType.GetMethod("ApplySnapshot", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(nameof(SmartConnectVisualForm), "ApplySnapshot");
        apply.Invoke(_form, new[] { snapshot });

        if (_primary is not null)
        {
            if (ready.Count == 1)
                _primary.Text = "نمایش تصویر";
            else
                _primary.Text = "انتخاب گوشی";
        }
    }

    private void SetPrimaryAction(Func<Task> action)
    {
        FieldInfo? field = typeof(SmartConnectVisualForm).GetField(
            "_primaryAction", BindingFlags.Instance | BindingFlags.NonPublic);
        field?.SetValue(_form, action);
    }

    private void SetPairingDiscoveryStatus()
    {
        SetLabel("_badge", "در حال پیدا کردن Pairing");
        SetLabel("_title", "صفحه Pairing گوشی را باز نگه دار");
        SetLabel("_message", "دارم endpoint جفت‌سازی را روی شبکه پیدا می‌کنم…");
        SetLabel("_detail", "Wireless debugging → Pair device with pairing code");
        if (_primary is not null)
        {
            _primary.Text = "در حال پیدا کردن…";
            _primary.Enabled = false;
        }
    }

    private void SetConnectingStatus(int endpointCount)
    {
        SetLabel("_badge", "در حال تکمیل اتصال");
        SetLabel("_title", endpointCount > 1 ? "چند گوشی روی شبکه پیدا شد" : "گوشی روی شبکه پیدا شد");
        SetLabel("_message", endpointCount > 1
            ? "دارم اتصال همه گوشی‌های پیدا‌شده را بررسی می‌کنم…"
            : "دارم اتصال ADB گوشی را کامل می‌کنم…");
        SetLabel("_detail", endpointCount > 1
            ? $"{endpointCount} endpoint زنده از mDNS"
            : "در انتظار تأیید ADB");
        if (_primary is not null)
        {
            _primary.Text = "در حال اتصال…";
            _primary.Enabled = false;
        }
    }

    private void SetIncompleteStatus(string title, string detail)
    {
        SetLabel("_badge", "نیاز به تکمیل اتصال");
        SetLabel("_title", title);
        SetLabel("_message", "اتصال هنوز برای نمایش تصویر آماده نیست.");
        SetLabel("_detail", detail);
        SetFooter("●  Wi‑Fi نیاز به بررسی", Color.FromArgb(194, 120, 3));

        if (_primary is not null)
        {
            _primary.Text = "بررسی مجدد";
            _primary.Enabled = true;
            _primary.Visible = true;
        }
    }

    private void SetFooter(string text, Color color)
    {
        var footer = GetPrivateField<Label>("_footerStatus");
        if (footer is null) return;
        footer.Text = text;
        footer.ForeColor = color;
    }

    private void SetLabel(string fieldName, string text)
    {
        var label = GetPrivateField<Label>(fieldName);
        if (label is not null) label.Text = text;
    }

    private T? GetPrivateField<T>(string name) where T : class
    {
        FieldInfo? field = typeof(SmartConnectVisualForm).GetField(
            name, BindingFlags.Instance | BindingFlags.NonPublic);
        return field?.GetValue(_form) as T;
    }

    private static bool ConnectFailed(CommandResult result)
    {
        if (!result.Ok) return true;
        string output = result.Output ?? string.Empty;
        return output.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
               output.Contains("cannot", StringComparison.OrdinalIgnoreCase) ||
               output.Contains("unable", StringComparison.OrdinalIgnoreCase) ||
               output.Contains("refused", StringComparison.OrdinalIgnoreCase);
    }

    private static string CleanModel(string? model) =>
        string.IsNullOrWhiteSpace(model) || model == "—" ? "گوشی Android" : model.Replace('_', ' ');

    private static string Friendly(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "جزئیات بیشتری از ADB دریافت نشد.";
        return message.Replace("\r", " ").Replace("\n", " ").Trim();
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Dispose();
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
