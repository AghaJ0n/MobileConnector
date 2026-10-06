using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal sealed partial class ApprovedDashboard
{
    private void SetMode(ConnectionMode mode)
    {
        _mode = mode;
        _usbCard.IsSelected = mode == ConnectionMode.Usb;
        _wifiCard.IsSelected = mode == ConnectionMode.Wifi;
        _hero.Image = mode == ConnectionMode.Usb ? _usbHero : _wifiHero;
        RefreshLiveState();
    }

    private async Task RunConnectionAsync()
    {
        string method = _mode == ConnectionMode.Usb ? "ConnectUsbPhoneAndMirror" : "ConnectWifiPhoneAndMirror";
        await InvokeSafeAsync(method, _mode == ConnectionMode.Usb ? "در حال اتصال USB ..." : "در حال اتصال Wi‑Fi ...");
    }

    private async Task InvokeSafeAsync(string methodName, string busyText)
    {
        _busyText = busyText;
        RefreshLiveState();
        try
        {
            MethodInfo? method = ApprovedUiHost.GetMethod(methodName);
            if (method is null) throw new MissingMethodException(methodName);

            MethodInfo? safe = ApprovedUiHost.GetMethod("Safe");
            if (safe is not null)
            {
                Func<Task> operation = () =>
                {
                    object? result = method.Invoke(_form, null);
                    return result as Task ?? Task.CompletedTask;
                };
                object? safeResult = safe.Invoke(_form, new object?[] { operation, "●  " + busyText });
                if (safeResult is Task safeTask) await safeTask;
            }
            else
            {
                object? result = method.Invoke(_form, null);
                if (result is Task task) await task;
            }
        }
        catch (TargetInvocationException ex)
        {
            ShowFailure(ex.InnerException ?? ex);
        }
        catch (Exception ex)
        {
            ShowFailure(ex);
        }
        finally
        {
            _busyText = null;
            RefreshLiveState();
        }
    }

    private void InvokeVoid(string methodName)
    {
        try
        {
            MethodInfo? method = ApprovedUiHost.GetMethod(methodName);
            if (method is null) throw new MissingMethodException(methodName);
            method.Invoke(_form, null);
            RefreshLiveState();
        }
        catch (TargetInvocationException ex)
        {
            ShowFailure(ex.InnerException ?? ex);
        }
        catch (Exception ex)
        {
            ShowFailure(ex);
        }
    }

    private void ShowFailure(Exception ex) => MessageBox.Show(
        _form, ex.Message, "MobileConnector", MessageBoxButtons.OK, MessageBoxIcon.Warning,
        MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);

    private void RefreshLiveState()
    {
        if (IsDisposed) return;
        var settings = ApprovedUiHost.GetField<AppSettings>(_form, "_settings") ?? new AppSettings();
        settings.Scrcpy ??= new ScrcpyPreferences();

        _readyTitle.Text = string.IsNullOrWhiteSpace(_busyText) ? "آماده برای اتصال" : _busyText;
        _readySub.Text = _mode == ConnectionMode.Usb
            ? "ADB و scrcpy برای اتصال با کابل آماده هستند."
            : "گوشی و کامپیوتر باید در یک شبکه Wi‑Fi باشند.";

        if (settings.LastDevice is { } last && (!string.IsNullOrWhiteSpace(last.Model) || !string.IsNullOrWhiteSpace(last.Serial)))
        {
            string device = string.IsNullOrWhiteSpace(last.Model) ? last.Serial : last.Model;
            string link = string.IsNullOrWhiteSpace(last.Link) ? "—" : last.Link;
            _lastDevice.Text = $"آخرین گوشی: {device}   •   {link}";
            _reconnectButton.Enabled = true;
        }
        else
        {
            _lastDevice.Text = "آخرین گوشی: هنوز دستگاهی ثبت نشده";
            _reconnectButton.Enabled = false;
        }

        _bitrateValue.Text = settings.Scrcpy.VideoBitRateMbps + " Mbps";
        _fpsValue.Text = settings.Scrcpy.MaxFps.ToString();
        _fullscreenValue.Text = settings.Scrcpy.Fullscreen ? "فعال" : "غیرفعال";
        _profileValue.Text = settings.Scrcpy.ControlProfile switch
        {
            "Desktop" => "دسکتاپ",
            "Normal" => "معمولی",
            _ => "کیبورد دقیق + موس راحت"
        };
    }

    private bool LastConnectionWasWifi()
    {
        var settings = ApprovedUiHost.GetField<AppSettings>(_form, "_settings");
        return string.Equals(settings?.LastDevice?.Link, "Wi-Fi", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(settings?.LastDevice?.Link, "WiFi", StringComparison.OrdinalIgnoreCase);
    }
}
