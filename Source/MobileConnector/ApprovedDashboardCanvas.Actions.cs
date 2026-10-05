using System.Reflection;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal sealed partial class ApprovedDashboardCanvas
{
    private static readonly Rectangle ConnectHit = new(1096, 140, 202, 76);
    private static readonly Rectangle ReconnectHit = new(899, 140, 190, 76);
    private static readonly Rectangle SettingsHit = new(730, 140, 160, 76);
    private static readonly Rectangle DiagnosticsHit = new(568, 140, 153, 76);
    private static readonly Rectangle UsbCardHit = new(30, 372, 635, 268);
    private static readonly Rectangle WifiCardHit = new(675, 372, 623, 268);
    private static readonly Rectangle SettingsCardHit = new(30, 657, 635, 262);
    private static readonly Rectangle ToolsCardHit = new(675, 657, 623, 262);

    private Point? SourcePoint(Point p)
    {
        var r = LogicalRect();
        if (!r.Contains(p.X, p.Y)) return null;
        int x = (int)Math.Round((p.X - r.X) * W / r.Width);
        int y = (int)Math.Round((p.Y - r.Y) * H / r.Height);
        return new Point(x, y);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = SourcePoint(e.Location);
        bool hand = p is Point s &&
            (ConnectHit.Contains(s) || ReconnectHit.Contains(s) ||
             SettingsHit.Contains(s) || DiagnosticsHit.Contains(s) ||
             UsbCardHit.Contains(s) || WifiCardHit.Contains(s) ||
             SettingsCardHit.Contains(s) || ToolsCardHit.Contains(s));
        Cursor = hand ? Cursors.Hand : Cursors.Default;
    }

    protected override async void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_busy || e.Button != MouseButtons.Left) return;

        var p = SourcePoint(e.Location);
        if (p is not Point s) return;

        if (UsbCardHit.Contains(s))
        {
            _mode = Mode.Usb;
            Invalidate();
            return;
        }

        if (WifiCardHit.Contains(s))
        {
            _mode = Mode.Wifi;
            Invalidate();
            return;
        }

        if (SettingsHit.Contains(s) || SettingsCardHit.Contains(s))
        {
            InvokeVoid("ShowScrcpySettingsDialog");
            Invalidate();
            return;
        }

        if (DiagnosticsHit.Contains(s) || ToolsCardHit.Contains(s))
        {
            await RunSafeAsync("ShowDiagnosticsAsync", "●  در حال بررسی ...");
            return;
        }

        if (ReconnectHit.Contains(s))
        {
            await RunSafeAsync("ReconnectLastDeviceAsync", "●  در حال اتصال مجدد ...");
            return;
        }

        if (ConnectHit.Contains(s))
            await RunSafeAsync(_mode == Mode.Usb ? "ConnectUsbPhoneAndMirror" : "ConnectWifiPhoneAndMirror",
                "●  در حال اتصال ...");
    }

    private void InvokeVoid(string methodName)
    {
        try
        {
            var method = _form.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            method?.Invoke(_form, null);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            MessageBox.Show(_form, ex.InnerException.Message, "MobileConnector",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(_form, ex.Message, "MobileConnector",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task RunSafeAsync(string methodName, string busyText)
    {
        _busy = true;
        Invalidate();
        try
        {
            var method = _form.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(methodName);

            Func<Task> action = () =>
            {
                try { return method.Invoke(_form, null) as Task ?? Task.CompletedTask; }
                catch (TargetInvocationException ex) when (ex.InnerException is not null)
                { return Task.FromException(ex.InnerException); }
            };

            var safe = _form.GetType().GetMethod("Safe", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException("Safe");

            if (safe.Invoke(_form, new object[] { action, busyText }) is Task task)
                await task;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            MessageBox.Show(_form, ex.InnerException.Message, "MobileConnector",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(_form, ex.Message, "MobileConnector",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _busy = false;
            Invalidate();
        }
    }
}
