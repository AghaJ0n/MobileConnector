using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal static class ApprovedUiBootstrap
{
    private static bool _applied;

    [ModuleInitializer]
    internal static void Initialize() => Application.Idle += ApplyWhenReady;

    private static void ApplyWhenReady(object? sender, EventArgs e)
    {
        if (_applied) return;
        var form = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
        if (form is null) return;

        _applied = true;
        Application.Idle -= ApplyWhenReady;
        ApprovedUiHost.Apply(form);
    }
}

internal static class ApprovedUiHost
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static void Apply(MainForm form)
    {
        form.SuspendLayout();
        try
        {
            form.Text = "MobileConnector  •  v4.8.3";
            form.FormBorderStyle = FormBorderStyle.Sizable;
            form.MaximizeBox = true;
            form.MinimizeBox = true;
            form.AutoScaleMode = AutoScaleMode.None;
            form.RightToLeft = RightToLeft.No;
            form.RightToLeftLayout = false;
            form.BackColor = UiPalette.Canvas;
            form.MinimumSize = new Size(1160, 830);

            var work = Screen.FromControl(form).WorkingArea;
            int width = Math.Min(1320, Math.Max(1160, work.Width - 80));
            int height = Math.Min(950, Math.Max(800, work.Height - 60));
            form.ClientSize = new Size(width, height);
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(
                work.Left + Math.Max(0, (work.Width - form.Width) / 2),
                work.Top + Math.Max(0, (work.Height - form.Height) / 2));

            form.Controls.Clear();
            form.Controls.Add(new ApprovedDashboard(form) { Dock = DockStyle.Fill });
        }
        finally
        {
            form.ResumeLayout(true);
        }
    }

    internal static T? GetField<T>(MainForm form, string name) where T : class =>
        typeof(MainForm).GetField(name, PrivateInstance)?.GetValue(form) as T;

    internal static object? GetField(MainForm form, string name) =>
        typeof(MainForm).GetField(name, PrivateInstance)?.GetValue(form);

    internal static MethodInfo? GetMethod(string name) =>
        typeof(MainForm).GetMethod(name, PrivateInstance);
}

internal static class UiPalette
{
    internal static readonly Color Canvas = Color.FromArgb(238, 246, 255);
    internal static readonly Color Surface = Color.White;
    internal static readonly Color Ink = Color.FromArgb(10, 31, 72);
    internal static readonly Color Muted = Color.FromArgb(95, 118, 160);
    internal static readonly Color Border = Color.FromArgb(216, 229, 247);
    internal static readonly Color Blue = Color.FromArgb(36, 99, 235);
    internal static readonly Color BlueSoft = Color.FromArgb(239, 245, 255);
    internal static readonly Color Green = Color.FromArgb(15, 169, 91);
    internal static readonly Color GreenSoft = Color.FromArgb(238, 251, 244);
    internal static readonly Color InfoSoft = Color.FromArgb(241, 247, 255);
}

internal sealed partial class ApprovedDashboard : UserControl
{
    private enum ConnectionMode { Usb, Wifi }

    private readonly MainForm _form;
    private readonly PictureBox _hero = new();
    private readonly Bitmap _usbHero;
    private readonly Bitmap _wifiHero;
    private readonly ConnectionCard _usbCard;
    private readonly ConnectionCard _wifiCard;
    private readonly Label _readyTitle = new();
    private readonly Label _readySub = new();
    private readonly Label _lastDevice = new();
    private readonly Label _bitrateValue = new();
    private readonly Label _fpsValue = new();
    private readonly Label _fullscreenValue = new();
    private readonly Label _profileValue = new();
    private readonly Button _reconnectButton;
    private readonly System.Windows.Forms.Timer _pollTimer = new() { Interval = 450 };
    private ConnectionMode _mode;
    private string? _busyText;

    internal ApprovedDashboard(MainForm form)
    {
        _form = form;
        BackColor = UiPalette.Canvas;
        RightToLeft = RightToLeft.No;
        DoubleBuffered = true;
        Padding = new Padding(22, 14, 22, 16);

        ApprovedHeroPayload.TryLoad(out _usbHero, out _wifiHero);
        _usbHero ??= HeroFallback.Create(false);
        _wifiHero ??= HeroFallback.Create(true);

        _mode = LastConnectionWasWifi() ? ConnectionMode.Wifi : ConnectionMode.Usb;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 7,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = UiPalette.Canvas,
            RightToLeft = RightToLeft.No
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 224));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 10));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 12));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 236));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 12));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(BuildStatusStrip(), 0, 2);

        var connections = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        connections.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        connections.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        _usbCard = new ConnectionCard(ConnectionCard.Kind.Usb)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 7, 0)
        };
        _wifiCard = new ConnectionCard(ConnectionCard.Kind.Wifi)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(7, 0, 0, 0)
        };
        _usbCard.SelectedByUser += (_, _) => SetMode(ConnectionMode.Usb);
        _wifiCard.SelectedByUser += (_, _) => SetMode(ConnectionMode.Wifi);
        connections.Controls.Add(_usbCard, 0, 0);
        connections.Controls.Add(_wifiCard, 1, 0);
        root.Controls.Add(connections, 0, 4);

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        bottom.Controls.Add(BuildSettingsCard(), 0, 0);
        bottom.Controls.Add(BuildToolsCard(), 1, 0);
        root.Controls.Add(bottom, 0, 6);

        SetMode(_mode);
        RefreshLiveState();

        _pollTimer.Tick += (_, _) => RefreshLiveState();
        _pollTimer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _pollTimer.Stop();
            _pollTimer.Dispose();
            _usbHero.Dispose();
            _wifiHero.Dispose();
        }
        base.Dispose(disposing);
    }
}
