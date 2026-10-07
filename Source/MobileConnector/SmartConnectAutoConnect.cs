using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using MRR.MobileConnector.Services;

namespace MRR.MobileConnector;

/// <summary>
/// Completes the Smart Connect Wi-Fi path after mDNS discovery.
/// mDNS discovery alone is not treated as a connected device: ADB must report state=device
/// before scrcpy is launched automatically.
/// </summary>
internal sealed class SmartConnectAutoConnect : IDisposable
{
    private static readonly ConditionalWeakTable<SmartConnectVisualForm, SmartConnectAutoConnect> Instances = new();

    private readonly SmartConnectVisualForm _form;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 850 };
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

                // A normal manual "show phone" click already has a valid device and should
                // be handled by the form itself. All earlier Wi-Fi CTA states arm auto-connect.
                if (_primary.Text.Contains("نمایش", StringComparison.OrdinalIgnoreCase)) return;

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

    private async Task TimerTickAsync()
    {
        if (_running || !_wifiSelected || !_armed || _form.IsDisposed || !_form.Visible) return;
        if (DateTime.UtcNow - _armedAtUtc < TimeSpan.FromMilliseconds(1300)) return;

        // The form disables the main CTA while its own check/pair action is still running.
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
            return; // Keep the form's normal multi-device picker flow.
        }

        var services = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
        var connect = services.FirstOrDefault(s => s.ServiceType == "connect");
        var pairing = services.FirstOrDefault(s => s.ServiceType == "pairing");

        // Pairing service without a connect service means the user is at the pairing step.
        // Let the existing UI collect the six-digit code.
        if (connect is null)
        {
            if (pairing is not null)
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

        // adb connect may return before the transport appears in `adb devices`.
        // Wait for the actual source of truth instead of declaring success from mDNS alone.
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
                return;
            }
        }

        _armed = false;
        var refreshedServices = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
        bool pairingVisible = refreshedServices.Any(s => s.ServiceType == "pairing");
        SetIncompleteStatus(
            "گوشی روی شبکه پیدا شد، اما هنوز متصل نشده",
            pairingVisible
                ? "اگر اولین اتصال است، «Pair device with pairing code» را روی گوشی باز کن و دوباره بررسی کن."
                : $"ADB هنوز گوشی را با state=device تأیید نکرد. endpoint فعلی: {connect.Endpoint}");
    }

    private async Task<IReadOnlyList<AndroidDevice>> GetReadyWifiDevicesAsync()
    {
        if (_runtime is null) return Array.Empty<AndroidDevice>();
        var devices = await AdbClient.DevicesAsync(_runtime, _lifetime.Token);
        return devices
            .Where(d => d.Link.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase) &&
                        d.State.Equals("device", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private async Task LaunchMirrorAutomaticallyAsync(AndroidDevice device)
    {
        _armed = false;
        SetReadyStatus(device);

        // Reuse the form's own mirror path so LastDevice, scrcpy preferences and the
        // post-launch state stay consistent with manual "نمایش گوشی" behavior.
        MethodInfo? mirror = typeof(SmartConnectVisualForm).GetMethod(
            "MirrorDeviceAsync", BindingFlags.Instance | BindingFlags.NonPublic);
        if (mirror is null)
            throw new MissingMethodException(nameof(SmartConnectVisualForm), "MirrorDeviceAsync");

        object? invocation = mirror.Invoke(_form, new object[] { device });
        if (invocation is Task task)
            await task;
        else
            throw new InvalidOperationException("مسیر نمایش خودکار گوشی آماده نیست.");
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

    private void SetReadyStatus(AndroidDevice device)
    {
        SetLabel("_badge", "Wi‑Fi  •  متصل");
        SetLabel("_title", "اتصال Wi‑Fi برقرار شد");
        SetLabel("_message", "گوشی آماده است؛ تصویر آن را خودکار باز می‌کنم…");
        SetLabel("_detail", device.Serial);
    }

    private void SetIncompleteStatus(string title, string detail)
    {
        SetLabel("_badge", "نیاز به تکمیل اتصال");
        SetLabel("_title", title);
        SetLabel("_message", "Wireless debugging را روشن نگه دار. بعد از انجام راهنما دوباره بررسی کن.");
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
