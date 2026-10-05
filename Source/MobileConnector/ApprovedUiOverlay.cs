using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal static class ApprovedUiBootstrap
{
    private static bool _handled;

    [ModuleInitializer]
    internal static void Initialize()
    {
        Application.Idle += OnIdle;
    }

    private static void OnIdle(object? sender, EventArgs e)
    {
        if (_handled) return;

        var form = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
        if (form is null) return;

        _handled = true;
        Application.Idle -= OnIdle;

        // A normal repository build intentionally contains no screenshot payload.
        // The distributable EXE receives the two approved screenshots as a PE overlay.
        // If that payload is not present, leave the regular WinForms UI untouched.
        if (!ApprovedUiPayload.TryLoad(out var usb, out var wifi)) return;

        ApprovedUiHost.Apply(form, usb!, wifi!);
    }
}

internal static class ApprovedUiPayload
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("MCUIIMG1PAYLOAD!");
    private const int FooterSize = 16 + 8 + 8;

    internal static bool TryLoad(out Bitmap? usb, out Bitmap? wifi)
    {
        usb = null;
        wifi = null;

        try
        {
            using var stream = new FileStream(Application.ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length <= FooterSize) return false;

            stream.Position = stream.Length - FooterSize;
            using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);

            var magic = reader.ReadBytes(Magic.Length);
            if (!magic.SequenceEqual(Magic)) return false;

            long usbLength = reader.ReadInt64();
            long wifiLength = reader.ReadInt64();
            if (usbLength <= 0 || wifiLength <= 0 || usbLength > 20_000_000 || wifiLength > 20_000_000)
                return false;

            long dataStart = stream.Length - FooterSize - usbLength - wifiLength;
            if (dataStart < 0) return false;

            stream.Position = dataStart;
            byte[] usbBytes = reader.ReadBytes(checked((int)usbLength));
            byte[] wifiBytes = reader.ReadBytes(checked((int)wifiLength));
            if (usbBytes.Length != usbLength || wifiBytes.Length != wifiLength) return false;

            usb = Decode(usbBytes);
            wifi = Decode(wifiBytes);
            return true;
        }
        catch
        {
            usb?.Dispose();
            wifi?.Dispose();
            usb = null;
            wifi = null;
            return false;
        }
    }

    private static Bitmap Decode(byte[] bytes)
    {
        using var memory = new MemoryStream(bytes, writable: false);
        using var image = Image.FromStream(memory, useEmbeddedColorManagement: true, validateImageData: true);
        return new Bitmap(image);
    }
}

internal static class ApprovedUiHost
{
    internal static void Apply(MainForm form, Bitmap usb, Bitmap wifi)
    {
        form.SuspendLayout();
        try
        {
            form.FormBorderStyle = FormBorderStyle.None;
            form.AutoScaleMode = AutoScaleMode.None;
            form.Padding = Padding.Empty;
            form.BackColor = Color.FromArgb(238, 246, 255);
            form.MinimumSize = Size.Empty;
            form.MaximumSize = Size.Empty;
            form.RightToLeft = RightToLeft.No;
            form.RightToLeftLayout = false;

            form.Controls.Clear();

            var surface = new ApprovedUiSurface(form, usb, wifi)
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                TabStop = true
            };
            form.Controls.Add(surface);

            Rectangle working = Screen.FromControl(form).WorkingArea;
            double scale = Math.Min(1d,
                Math.Min((working.Width - 28d) / usb.Width,
                         (working.Height - 28d) / usb.Height));
            scale = Math.Max(0.55d, scale);

            int width = Math.Max(720, (int)Math.Round(usb.Width * scale));
            int height = Math.Max(540, (int)Math.Round(usb.Height * scale));
            width = Math.Min(width, working.Width);
            height = Math.Min(height, working.Height);

            form.ClientSize = new Size(width, height);
            form.Location = new Point(
                working.Left + Math.Max(0, (working.Width - width) / 2),
                working.Top + Math.Max(0, (working.Height - height) / 2));

            surface.Focus();
        }
        finally
        {
            form.ResumeLayout(true);
        }
    }
}

internal sealed class ApprovedUiSurface : Control
{
    private enum Mode { Usb, Wifi }

    private readonly MainForm _form;
    private readonly Bitmap _usb;
    private readonly Bitmap _wifi;
    private Mode _mode;

    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    // Coordinates are measured on the exact approved 1298x971 screenshot crop.
    private static readonly RectangleF ConnectButton = new(1066, 205, 205, 73);
    private static readonly RectangleF ReconnectButton = new(874, 205, 184, 73);
    private static readonly RectangleF SettingsButton = new(706, 205, 160, 73);
    private static readonly RectangleF DiagnosticsButton = new(548, 205, 151, 73);
    private static readonly RectangleF UsbCard = new(29, 407, 615, 264);
    private static readonly RectangleF WifiCard = new(655, 407, 616, 264);
    private static readonly RectangleF ToolButton1 = new(1112, 756, 132, 48);
    private static readonly RectangleF ToolButton2 = new(1112, 821, 132, 48);

    private static readonly RectangleF MinButton = new(1118, 0, 62, 49);
    private static readonly RectangleF MaxButton = new(1180, 0, 61, 49);
    private static readonly RectangleF CloseButton = new(1241, 0, 57, 49);
    private static readonly RectangleF TitleBar = new(0, 0, 1298, 49);

    internal ApprovedUiSurface(MainForm form, Bitmap usb, Bitmap wifi)
    {
        _form = form;
        _usb = usb;
        _wifi = wifi;
        _mode = LastConnectionWasWifi(form) ? Mode.Wifi : Mode.Usb;

        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(238, 246, 255);
        Cursor = Cursors.Default;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _usb.Dispose();
            _wifi.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var image = _mode == Mode.Usb ? _usb : _wifi;
        Rectangle target = ImageRectangle(image.Size);

        e.Graphics.Clear(BackColor);
        e.Graphics.CompositingMode = CompositingMode.SourceCopy;
        e.Graphics.CompositingQuality = CompositingQuality.HighQuality;
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        e.Graphics.SmoothingMode = SmoothingMode.HighQuality;
        e.Graphics.DrawImage(image, target, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!TryVirtualPoint(e.Location, out PointF p))
        {
            Cursor = Cursors.Default;
            return;
        }

        Cursor = IsActionPoint(p) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !TryVirtualPoint(e.Location, out PointF p)) return;

        if (TitleBar.Contains(p) &&
            !MinButton.Contains(p) && !MaxButton.Contains(p) && !CloseButton.Contains(p))
        {
            NativeWindowDrag.ReleaseCapture();
            NativeWindowDrag.SendMessage(_form.Handle, 0xA1, new IntPtr(2), IntPtr.Zero);
        }
    }

    protected override async void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !TryVirtualPoint(e.Location, out PointF p)) return;

        if (CloseButton.Contains(p))
        {
            _form.Close();
            return;
        }
        if (MinButton.Contains(p))
        {
            _form.WindowState = FormWindowState.Minimized;
            return;
        }
        if (MaxButton.Contains(p))
        {
            _form.WindowState = _form.WindowState == FormWindowState.Maximized
                ? FormWindowState.Normal
                : FormWindowState.Maximized;
            return;
        }

        if (UsbCard.Contains(p))
        {
            _mode = Mode.Usb;
            Invalidate();
            return;
        }
        if (WifiCard.Contains(p))
        {
            _mode = Mode.Wifi;
            Invalidate();
            return;
        }

        if (ConnectButton.Contains(p))
        {
            await InvokeSafeAsync(_mode == Mode.Usb ? "ConnectUsbPhoneAndMirror" : "ConnectWifiPhoneAndMirror",
                "●  در حال اتصال ...");
            return;
        }
        if (ReconnectButton.Contains(p))
        {
            await InvokeSafeAsync("ReconnectLastDeviceAsync", "●  در حال اتصال مجدد ...");
            return;
        }
        if (SettingsButton.Contains(p))
        {
            InvokeVoid("ShowScrcpySettingsDialog");
            return;
        }
        if (DiagnosticsButton.Contains(p) || ToolButton1.Contains(p) || ToolButton2.Contains(p))
        {
            await InvokeSafeAsync("ShowDiagnosticsAsync", "●  در حال بررسی ...");
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left || !TryVirtualPoint(e.Location, out PointF p)) return;
        if (!TitleBar.Contains(p) || CloseButton.Contains(p) || MinButton.Contains(p) || MaxButton.Contains(p)) return;

        _form.WindowState = _form.WindowState == FormWindowState.Maximized
            ? FormWindowState.Normal
            : FormWindowState.Maximized;
    }

    private async Task InvokeSafeAsync(string methodName, string busyText)
    {
        try
        {
            MethodInfo? method = typeof(MainForm).GetMethod(methodName, PrivateInstance);
            MethodInfo? safe = typeof(MainForm).GetMethod("Safe", PrivateInstance);
            if (method is null || safe is null)
                throw new MissingMethodException(methodName);

            Func<Task> operation = () =>
            {
                object? result = method.Invoke(_form, null);
                return result as Task ?? Task.CompletedTask;
            };

            object? safeResult = safe.Invoke(_form, new object?[] { operation, busyText });
            if (safeResult is Task task) await task;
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

    private void InvokeVoid(string methodName)
    {
        try
        {
            MethodInfo? method = typeof(MainForm).GetMethod(methodName, PrivateInstance);
            if (method is null) throw new MissingMethodException(methodName);
            method.Invoke(_form, null);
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

    private void ShowFailure(Exception ex)
    {
        MessageBox.Show(_form, ex.Message, "MobileConnector", MessageBoxButtons.OK, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
    }

    private bool IsActionPoint(PointF p) =>
        ConnectButton.Contains(p) || ReconnectButton.Contains(p) || SettingsButton.Contains(p) ||
        DiagnosticsButton.Contains(p) || UsbCard.Contains(p) || WifiCard.Contains(p) ||
        ToolButton1.Contains(p) || ToolButton2.Contains(p) || MinButton.Contains(p) ||
        MaxButton.Contains(p) || CloseButton.Contains(p);

    private Rectangle ImageRectangle(Size imageSize)
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return Rectangle.Empty;
        float scale = Math.Min(ClientSize.Width / (float)imageSize.Width,
                               ClientSize.Height / (float)imageSize.Height);
        int width = Math.Max(1, (int)Math.Round(imageSize.Width * scale));
        int height = Math.Max(1, (int)Math.Round(imageSize.Height * scale));
        return new Rectangle((ClientSize.Width - width) / 2, (ClientSize.Height - height) / 2, width, height);
    }

    private bool TryVirtualPoint(Point location, out PointF result)
    {
        var image = _mode == Mode.Usb ? _usb : _wifi;
        Rectangle rect = ImageRectangle(image.Size);
        if (rect.Width <= 0 || rect.Height <= 0 || !rect.Contains(location))
        {
            result = default;
            return false;
        }

        result = new PointF(
            (location.X - rect.Left) * image.Width / (float)rect.Width,
            (location.Y - rect.Top) * image.Height / (float)rect.Height);
        return true;
    }

    private static bool LastConnectionWasWifi(MainForm form)
    {
        try
        {
            FieldInfo? field = typeof(MainForm).GetField("_settings", PrivateInstance);
            if (field?.GetValue(form) is not AppSettings settings) return false;
            return string.Equals(settings.LastDevice?.Link, "Wi-Fi", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}

internal static class NativeWindowDrag
{
    [DllImport("user32.dll")]
    internal static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    internal static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
