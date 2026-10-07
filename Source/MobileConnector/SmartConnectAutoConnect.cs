using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using MRR.MobileConnector.Services;

namespace MRR.MobileConnector;

/// <summary>
/// Completes Smart Connect Wi-Fi setup. mDNS discovery alone is never treated
/// as a connected device: ADB must report state=device before the UI becomes ready.
/// It also turns the last illustrated Wi-Fi guide action into the real pairing flow.
/// </summary>
internal sealed class SmartConnectAutoConnect : IDisposable
{
    private const string PairGuideTag = "MobileConnector.PairGuideAction";
    private static readonly ConditionalWeakTable<SmartConnectVisualForm, SmartConnectAutoConnect> Instances = new();

    private readonly SmartConnectVisualForm _form;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 700 };
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Button? _wifiButton;
    private readonly Button? _usbButton;
    private readonly Button? _primary;

    private ToolRuntime? _runtime;
    private bool _wifiSelected;
    private bool _armed;
    private bool _running;
    private DateTime _armedAtUtc;

    private SmartConnectAutoConnect(SmartConnectVisualForm form)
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
            _primary.Click += (_, _) =>
            {
                if (!_wifiSelected) return;
                if (IsReadyActionText(_primary.Text)) return;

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
        var helper = new SmartConnectAutoConnect(form);
        Instances.Add(form, helper);
    }

    private static bool IsReadyActionText(string text) =>
        text.Contains("نمایش", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("انتخاب گوشی", StringComparison.OrdinalIgnoreCase);

    private async Task TimerTickAsync()
    {
        PatchWifiGuideDialog();

        if (_running || !_wifiSelected || !_armed || _form.IsDisposed || !_form.Visible) return;
        if (DateTime.UtcNow - _armedAtUtc < TimeSpan.FromMilliseconds(1300)) return;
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
                var ready = await GetReadyWifiDevicesAsync();
                if (ready.Count == 1)
                {
                    ShowReadyState(ready[0]);
                    return;
                }
                if (ready.Count > 1)
                {
                    ShowMultipleReadyState(ready);
                    return;
                }

                var services = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
                var pairing = services.FirstOrDefault(s => s.ServiceType == "pairing");
                if (pairing is not null)
                {
                    await PairAndPrepareAsync(pairing);
                    return;
                }

                await Task.Delay(550, _lifetime.Token);
            }

            SetIncompleteStatus(
                "صفحه Pairing گوشی پیدا نشد",
                "روی گوشی Wireless debugging → Pair device with pairing code را باز نگه دار، سپس دوباره «کد Pairing را دارم» را بزن.");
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
        SetLabel("_message", "فقط کد ۶ رقمی استفاده می‌شود؛ IP و Port را برنامه خودش پیدا کرده است.");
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

        AdbMdnsService? connect = await WaitForConnectServiceAsync(pairing.Ip, TimeSpan.FromSeconds(12));
        if (connect is null)
            throw new InvalidOperationException("Pairing انجام شد، اما پورت اتصال Wi‑Fi هنوز از گوشی دریافت نشده است.");

        SetConnectingStatus(connect.Endpoint);
        var connectResult = await AdbClient.ConnectAsync(_runtime, connect.Endpoint, _lifetime.Token);
        if (ConnectFailed(connectResult))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(connectResult.Output)
                ? "اتصال ADB بعد از Pairing کامل نشد."
                : connectResult.Output);

        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(12);
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(500, _lifetime.Token);
            var ready = await GetReadyWifiDevicesAsync();
            if (ready.Count == 1)
            {
                ShowReadyState(ready[0]);
                return;
            }
            if (ready.Count > 1)
            {
                ShowMultipleReadyState(ready);
                return;
            }
        }

        throw new InvalidOperationException("ADB هنوز گوشی را با state=device تأیید نکرد.");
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

    private async Task<AdbMdnsService?> WaitForConnectServiceAsync(string ip, TimeSpan timeout)
    {
        if (_runtime is null) return null;
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var services = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
            var connect = services.FirstOrDefault(s =>
                s.ServiceType == "connect" && s.Ip.Equals(ip, StringComparison.OrdinalIgnoreCase));
            if (connect is not null) return connect;
            await Task.Delay(500, _lifetime.Token);
        }
        return null;
    }

    private async Task CompleteWifiConnectionAsync()
    {
        _runtime ??= ToolRuntime.GetOrAsk(_form);
        if (_runtime is null)
        {
            _armed = false;
            return;
        }

        var ready = await GetReadyWifiDevicesAsync();
        if (ready.Count == 1)
        {
            await LaunchMirrorAutomaticallyAsync(ready[0]);
            return;
        }
        if (ready.Count > 1)
        {
            _armed = false;
            ShowMultipleReadyState(ready);
            return;
        }

        var services = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
        var connect = services.FirstOrDefault(s => s.ServiceType == "connect");
        var pairing = services.FirstOrDefault(s => s.ServiceType == "pairing");

        if (connect is null)
        {
            if (pairing is not null)
            {
                _armed = false;
                SetIncompleteStatus(
                    "کد Pairing آماده است",
                    "راهنمای Wi‑Fi را باز کن و روی «کد Pairing را دارم» بزن؛ برنامه IP و Port را خودش پیدا می‌کند.");
            }
            return;
        }

        SetConnectingStatus(connect.Endpoint);
        var result = await AdbClient.ConnectAsync(_runtime, connect.Endpoint, _lifetime.Token);
        if (ConnectFailed(result))
        {
            _armed = false;
            SetIncompleteStatus(
                "گوشی روی شبکه پیدا شد، اما اتصال ADB کامل نشد",
                string.IsNullOrWhiteSpace(result.Output) ? connect.Endpoint : Friendly(result.Output));
            return;
        }

        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(12);
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(550, _lifetime.Token);
            ready = await GetReadyWifiDevicesAsync();

            if (ready.Count == 1)
            {
                await LaunchMirrorAutomaticallyAsync(ready[0]);
                return;
            }
            if (ready.Count > 1)
            {
                _armed = false;
                ShowMultipleReadyState(ready);
                return;
            }
        }

        _armed = false;
        var refreshedServices = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
        bool pairingVisible = refreshedServices.Any(s => s.ServiceType == "pairing");
        SetIncompleteStatus(
            "گوشی روی شبکه پیدا شد، اما هنوز متصل نشده",
            pairingVisible
                ? "برای اولین اتصال، راهنمای Wi‑Fi را باز کن و مرحله Pairing را انجام بده."
                : $"ADB هنوز گوشی را با state=device تأیید نکرد. endpoint فعلی: {connect.Endpoint}");
    }

    private async Task<IReadOnlyList<AndroidDevice>> GetReadyWifiDevicesAsync()
    {
        if (_runtime is null) return Array.Empty<AndroidDevice>();

        var ready = (await AdbClient.DevicesAsync(_runtime, _lifetime.Token))
            .Where(d => d.Link.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase) &&
                        d.State.Equals("device", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (ready.Count <= 1) return ready;

        // Wireless debugging can leave an older ADB port alive briefly after a new
        // mDNS connect port appears. Treat endpoints from the same phone IP as one
        // physical phone and prefer the endpoint currently advertised by mDNS.
        var services = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
        var liveEndpoints = services
            .Where(s => s.ServiceType == "connect")
            .Select(s => s.Endpoint)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        string DeviceKey(AndroidDevice device)
        {
            return AdbClient.TryGetEndpointAddress(device.Serial, out string address)
                ? "ip:" + address
                : "serial:" + device.Serial;
        }

        return ready
            .GroupBy(DeviceKey, StringComparer.OrdinalIgnoreCase)
            .Select(group => group
                .OrderByDescending(device => liveEndpoints.Contains(device.Serial))
                .ThenByDescending(device => device.Serial, StringComparer.OrdinalIgnoreCase)
                .First())
            .ToList();
    }

    private async Task LaunchMirrorAutomaticallyAsync(AndroidDevice device)
    {
        _armed = false;
        SetReadyStatus(device, autoLaunch: true);
        await MirrorDeviceFromHelperAsync(device);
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
        MethodInfo? picker = typeof(SmartConnectVisualForm).GetMethod(
            "ShowDevicePicker", BindingFlags.Instance | BindingFlags.NonPublic);
        if (picker is null)
            throw new MissingMethodException(nameof(SmartConnectVisualForm), "ShowDevicePicker");

        object? selected = picker.Invoke(_form, new object[] { devices });
        if (selected is AndroidDevice device)
            await MirrorDeviceFromHelperAsync(device);
    }

    private void ShowReadyState(AndroidDevice device)
    {
        _armed = false;
        SetReadyStatus(device, autoLaunch: false);
        SetPrimaryAction(() => MirrorDeviceFromHelperAsync(device));
        HideHelp();
    }

    private void ShowMultipleReadyState(IReadOnlyList<AndroidDevice> devices)
    {
        _armed = false;
        SetLabel("_badge", "Wi‑Fi  •  آماده");
        SetLabel("_title", "چند گوشی روی Wi‑Fi آماده‌اند");
        SetLabel("_message", "گوشی موردنظرت را انتخاب کن.");
        SetLabel("_detail", $"{devices.Count} دستگاه آماده برای نمایش");
        SetFooter("●  Wi‑Fi آماده", Color.FromArgb(16, 142, 103));
        SetPrimary("انتخاب گوشی", () => ChooseAndMirrorFromHelperAsync(devices));
        HideHelp();
    }

    private void SetPrimary(string text, Func<Task> action)
    {
        SetPrimaryAction(action);
        if (_primary is null) return;
        _primary.Text = text;
        _primary.Enabled = true;
        _primary.Visible = true;
    }

    private void SetPrimaryAction(Func<Task> action)
    {
        FieldInfo? field = typeof(SmartConnectVisualForm).GetField(
            "_primaryAction", BindingFlags.Instance | BindingFlags.NonPublic);
        field?.SetValue(_form, action);
    }

    private void HideHelp()
    {
        var help = GetPrivateField<LinkLabel>("_help");
        if (help is not null) help.Visible = false;
    }

    private void SetFooter(string text, Color color)
    {
        var footer = GetPrivateField<Label>("_footerStatus");
        if (footer is null) return;
        footer.Text = text;
        footer.ForeColor = color;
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

    private void SetConnectingStatus(string endpoint)
    {
        SetLabel("_badge", "در حال تکمیل اتصال");
        SetLabel("_title", "گوشی روی شبکه پیدا شد");
        SetLabel("_message", "دارم اتصال ADB را با پورت فعلی گوشی کامل می‌کنم…");
        SetLabel("_detail", endpoint);
        if (_primary is not null)
        {
            _primary.Text = "در حال اتصال…";
            _primary.Enabled = false;
        }
    }

    private void SetReadyStatus(AndroidDevice device, bool autoLaunch)
    {
        SetLabel("_badge", "Wi‑Fi  •  آماده");
        SetLabel("_title", "اتصال Wi‑Fi برقرار شد");
        SetLabel("_message", autoLaunch
            ? "گوشی آماده است؛ تصویر آن را خودکار باز می‌کنم…"
            : "گوشی آماده است؛ برای باز کردن تصویر روی دکمه زیر بزن.");
        SetLabel("_detail", device.Serial);
        SetFooter("●  Wi‑Fi آماده", Color.FromArgb(16, 142, 103));
        if (!autoLaunch)
            SetPrimary("نمایش تصویر", () => MirrorDeviceFromHelperAsync(device));
    }

    private void SetIncompleteStatus(string title, string detail)
    {
        SetLabel("_badge", "نیاز به تکمیل اتصال");
        SetLabel("_title", title);
        SetLabel("_message", "Wireless debugging را روشن نگه دار و مرحله نمایش‌داده‌شده را انجام بده.");
        SetLabel("_detail", detail);
        if (_primary is not null)
        {
            _primary.Text = "بررسی مجدد";
            _primary.Enabled = true;
        }
    }

    private static bool ConnectFailed(CommandResult result)
    {
        if (!result.Ok) return true;
        string text = result.Output ?? string.Empty;
        string[] failureMarkers = { "failed", "cannot", "unable", "refused", "offline", "no route", "timed out" };
        return failureMarkers.Any(x => text.Contains(x, StringComparison.OrdinalIgnoreCase));
    }

    private static string Friendly(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "اتصال کامل نشد.";
        string value = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return value.Length <= 190 ? value : value[..190] + "…";
    }

    private void SetLabel(string fieldName, string text)
    {
        var label = GetPrivateField<Label>(fieldName);
        if (label is not null) label.Text = text;
    }

    private T? GetPrivateField<T>(string name) where T : class
    {
        FieldInfo? field = typeof(SmartConnectVisualForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        return field?.GetValue(_form) as T;
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Dispose();
        if (!_lifetime.IsCancellationRequested) _lifetime.Cancel();
        _lifetime.Dispose();
        Instances.Remove(_form);
    }
}
