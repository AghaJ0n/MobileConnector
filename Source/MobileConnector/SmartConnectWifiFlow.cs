using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using MRR.MobileConnector.Services;

namespace MRR.MobileConnector;

/// <summary>
/// Wi-Fi Smart Connect flow used by the visual shell.
/// It discovers pairing/connect endpoints through ADB mDNS, waits for a real
/// state=device transport, collapses duplicate endpoints for the same phone IP,
/// and then hands the result back to the form's real Ready/Multiple state.
/// </summary>
internal sealed class SmartConnectWifiFlow : IDisposable
{
    private const string PairGuideTag = "MobileConnector.PairGuideAction.V2";
    private static readonly ConditionalWeakTable<SmartConnectVisualForm, SmartConnectWifiFlow> Instances = new();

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

    private SmartConnectWifiFlow(SmartConnectVisualForm form)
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

        // MouseDown runs before the form's async Click handler can replace the button text
        // with a Working state, so we can reliably decide whether this click should arm
        // the robust Wi-Fi completion check.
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
        var helper = new SmartConnectWifiFlow(form);
        Instances.Add(form, helper);
    }

    private static bool ShouldArm(string text) =>
        text.Contains("Wireless debugging", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("بررسی", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("Pairing", StringComparison.OrdinalIgnoreCase);

    private async Task TimerTickAsync()
    {
        PatchWifiGuideDialog();

        if (_running || !_wifiSelected || !_armed || _form.IsDisposed || !_form.Visible) return;
        if (DateTime.UtcNow - _armedAtUtc < TimeSpan.FromMilliseconds(1100)) return;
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

            var alreadyReady = await GetReadyWifiDevicesAsync();
            if (alreadyReady.Count > 0)
            {
                ApplyReadyState(alreadyReady);
                return;
            }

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

        AdbMdnsService? connect = await WaitForConnectServiceAsync(pairing.Ip, TimeSpan.FromSeconds(12));
        if (connect is null)
            throw new InvalidOperationException("Pairing انجام شد، اما پورت اتصال Wi‑Fi هنوز از گوشی دریافت نشده است.");

        SetConnectingStatus(connect.Endpoint);
        var connectResult = await AdbClient.ConnectAsync(_runtime, connect.Endpoint, _lifetime.Token);
        if (ConnectFailed(connectResult))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(connectResult.Output)
                ? "اتصال ADB بعد از Pairing کامل نشد."
                : connectResult.Output);

        var ready = await WaitForReadyWifiDevicesAsync(TimeSpan.FromSeconds(15));
        if (ready.Count == 0)
            throw new InvalidOperationException("ADB هنوز گوشی را با state=device تأیید نکرد.");

        ApplyReadyState(ready);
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
        if (ready.Count > 0)
        {
            ApplyReadyState(ready);
            return;
        }

        var services = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
        var connect = services.FirstOrDefault(s => s.ServiceType == "connect");
        if (connect is null)
        {
            _armed = false;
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

        ready = await WaitForReadyWifiDevicesAsync(TimeSpan.FromSeconds(12));
        if (ready.Count > 0)
        {
            ApplyReadyState(ready);
            return;
        }

        _armed = false;
        SetIncompleteStatus(
            "گوشی روی شبکه پیدا شد، اما هنوز متصل نشده",
            $"ADB هنوز گوشی را با state=device تأیید نکرد. endpoint فعلی: {connect.Endpoint}");
    }

    private async Task<IReadOnlyList<AndroidDevice>> WaitForReadyWifiDevicesAsync(TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(450, _lifetime.Token);
            var ready = await GetReadyWifiDevicesAsync();
            if (ready.Count > 0) return ready;
        }
        return Array.Empty<AndroidDevice>();
    }

    private async Task<IReadOnlyList<AndroidDevice>> GetReadyWifiDevicesAsync()
    {
        if (_runtime is null) return Array.Empty<AndroidDevice>();

        var devices = await AdbClient.DevicesAsync(_runtime, _lifetime.Token);
        var ready = devices
            .Where(d => d.Link.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase) &&
                        d.State.Equals("device", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // Wireless debugging ports rotate. A single physical phone can temporarily
        // remain listed under more than one live endpoint. Treat endpoints that share
        // the same IP as one phone so the UI does not falsely report multiple devices.
        var unique = new List<AndroidDevice>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in ready)
        {
            string key = device.Serial;
            if (AdbClient.TryGetEndpointAddress(device.Serial, out string address))
                key = "ip:" + address;

            if (seen.Add(key)) unique.Add(device);
        }

        return unique;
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

        // Product wording requested for the single-device Ready state.
        if (ready.Count == 1 && _primary is not null)
            _primary.Text = "نمایش تصویر";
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
        SetPrimaryAction(InvokeCheckSelectedModeAsync);
    }

    private void SetPrimaryAction(Func<Task> action)
    {
        FieldInfo? field = typeof(SmartConnectVisualForm).GetField(
            "_primaryAction", BindingFlags.Instance | BindingFlags.NonPublic);
        field?.SetValue(_form, action);
    }

    private async Task InvokeCheckSelectedModeAsync()
    {
        MethodInfo? method = typeof(SmartConnectVisualForm).GetMethod(
            "CheckSelectedModeAsync", BindingFlags.Instance | BindingFlags.NonPublic);
        if (method is null) return;

        object? invocation = method.Invoke(_form, null);
        if (invocation is Task task) await task;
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
        FieldInfo? field = typeof(SmartConnectVisualForm).GetField(
            name, BindingFlags.Instance | BindingFlags.NonPublic);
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
