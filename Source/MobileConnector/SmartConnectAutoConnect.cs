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
    private readonly HashSet<IntPtr> _upgradedGuideDialogs = new();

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
        TryUpgradeWifiGuideDialog();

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

    /// <summary>
    /// The illustrated Wi-Fi guide used to end with a generic "متوجه شدم" button.
    /// When the user reaches the final pairing step, turn that button into the next real action.
    /// The existing guide UI stays untouched; after the dialog closes we continue directly
    /// to the six-digit pairing-code dialog.
    /// </summary>
    private void TryUpgradeWifiGuideDialog()
    {
        if (!_wifiSelected || _form.IsDisposed) return;

        foreach (Form dialog in Application.OpenForms.Cast<Form>().ToArray())
        {
            if (ReferenceEquals(dialog, _form) || dialog.IsDisposed || !dialog.Visible) continue;
            if (!dialog.Text.Contains("Wi", StringComparison.OrdinalIgnoreCase)) continue;
            if (_upgradedGuideDialogs.Contains(dialog.Handle)) continue;

            Button? close = FindButtonByText(dialog, "متوجه شدم");
            if (close is null) continue;

            _upgradedGuideDialogs.Add(dialog.Handle);
            close.Text = "کد Pairing را دارم";
            bool requested = false;
            close.Click += (_, _) => requested = true;
            dialog.FormClosed += (_, _) =>
            {
                _upgradedGuideDialogs.Remove(dialog.Handle);
                if (!requested || _form.IsDisposed) return;

                _form.BeginInvoke(new Action(async () =>
                {
                    await StartPairingFromGuideAsync();
                }));
            };
        }
    }

    private async Task StartPairingFromGuideAsync()
    {
        if (_running || !_wifiSelected || _form.IsDisposed) return;

        _running = true;
        _armed = false;
        try
        {
            _runtime ??= ToolRuntime.GetOrAsk(_form);
            if (_runtime is null) return;

            SetLabel("_badge", "مرحله Pairing");
            SetLabel("_title", "در انتظار کد Pairing گوشی");
            SetLabel("_message", "روی گوشی «Pair device with pairing code» را باز نگه دار؛ صفحه ورود کد خودکار باز می‌شود.");
            SetLabel("_detail", "در حال پیدا کردن endpoint جفت‌سازی…");
            if (_primary is not null)
            {
                _primary.Text = "در حال آماده‌سازی Pairing…";
                _primary.Enabled = false;
            }

            AdbMdnsService? pairing = null;
            DateTime pairingDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            while (DateTime.UtcNow < pairingDeadline)
            {
                var services = await AdbClient.MdnsServicesAsync(_runtime, _lifetime.Token);
                pairing = services.FirstOrDefault(s => s.ServiceType == "pairing");
                if (pairing is not null) break;
                await Task.Delay(500, _lifetime.Token);
            }

            if (pairing is null)
            {
                SetIncompleteStatus(
                    "صفحه Pairing گوشی هنوز پیدا نشد",
                    "روی گوشی Wireless debugging → Pair device with pairing code را باز کن، سپس «بررسی مجدد» را بزن.");
                return;
            }

            SetLabel("_title", "کد ۶ رقمی Pairing را وارد کن");
            SetLabel("_message", "IP و Port را برنامه خودش پیدا کرده؛ فقط کد شش‌رقمی گوشی لازم است.");
            SetLabel("_detail", pairing.Endpoint);

            MethodInfo? pairMethod = typeof(SmartConnectVisualForm).GetMethod(
                "PairWifiAsync", BindingFlags.Instance | BindingFlags.NonPublic);
            if (pairMethod is null)
                throw new MissingMethodException(nameof(SmartConnectVisualForm), "PairWifiAsync");

            object? invocation = pairMethod.Invoke(_form, new object[] { pairing });
            if (invocation is Task pairTask)
                await pairTask;
            else
                throw new InvalidOperationException("مسیر Pairing برنامه آماده نیست.");

            // PairWifiAsync performs pair + discovery of the live connect port + adb connect.
            // Wait for the actual ADB transport before opening scrcpy.
            DateTime readyDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(12);
            while (DateTime.UtcNow < readyDeadline)
            {
                var ready = await GetReadyWifiDevicesAsync();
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
                await Task.Delay(500, _lifetime.Token);
            }

            SetIncompleteStatus(
                "Pairing انجام شد، اما اتصال هنوز آماده نیست",
                "ADB هنوز گوشی را با state=device تأیید نکرد. Wireless debugging را روشن نگه دار و دوباره بررسی کن.");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            SetIncompleteStatus("Pairing کامل نشد", Friendly(ex.InnerException.Message));
        }
        catch (Exception ex)
        {
            SetIncompleteStatus("Pairing کامل نشد", Friendly(ex.Message));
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

    private static Button? FindButtonByText(Control root, string text)
    {
        foreach (Control child in root.Controls)
        {
            if (child is Button button && button.Text.Equals(text, StringComparison.Ordinal))
                return button;
            Button? nested = FindButtonByText(child, text);
            if (nested is not null) return nested;
        }
        return null;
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
