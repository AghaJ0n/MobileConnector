using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;
using MRR.MobileConnector.Services;

namespace MRR.MobileConnector;

internal sealed class SmartMainForm : Form
{
    private static readonly Color Ink = Color.FromArgb(20, 32, 49);
    private static readonly Color Muted = Color.FromArgb(103, 116, 135);
    private static readonly Color Canvas = Color.FromArgb(246, 248, 252);
    private static readonly Color Surface = Color.White;
    private static readonly Color Border = Color.FromArgb(224, 230, 239);
    private static readonly Color Accent = Color.FromArgb(37, 99, 235);
    private static readonly Color AccentHover = Color.FromArgb(29, 78, 216);
    private static readonly Color AccentSoft = Color.FromArgb(236, 242, 255);
    private static readonly Color Success = Color.FromArgb(16, 142, 103);
    private static readonly Color SuccessSoft = Color.FromArgb(231, 248, 240);
    private static readonly Color Warning = Color.FromArgb(194, 120, 3);
    private static readonly Color WarningSoft = Color.FromArgb(255, 247, 225);
    private static readonly Color Danger = Color.FromArgb(190, 55, 62);
    private static readonly Color DangerSoft = Color.FromArgb(255, 238, 239);

    private enum SmartStateKind
    {
        Detecting,
        NoPhone,
        ReadyUsb,
        ReadyWifi,
        Unauthorized,
        Offline,
        DriverProblem,
        UsbDebugging,
        Multiple,
        Working,
        Error
    }

    private sealed record SmartSnapshot(
        SmartStateKind Kind,
        AndroidDevice? Device = null,
        UsbPhone? Usb = null,
        IReadOnlyList<AndroidDevice>? Devices = null,
        string? Error = null);

    private sealed record HelpTopic(string Id, string Title, string Summary, string Body);

    private readonly CancellationTokenSource _lifetime = new();
    private readonly DriverBankService _driverBank = new();
    private readonly System.Windows.Forms.Timer _pollTimer = new() { Interval = 2800 };
    private readonly HashSet<string> _autoRepairAttempted = new(StringComparer.OrdinalIgnoreCase);
    private AppSettings _settings = AppSettingsStore.Load();
    private ToolRuntime? _runtime;
    private bool _refreshing;
    private bool _working;
    private DateTime _lastPnpScanUtc = DateTime.MinValue;
    private IReadOnlyList<UsbPhone> _lastPnpPhones = Array.Empty<UsbPhone>();
    private SmartSnapshot _snapshot = new(SmartStateKind.Detecting);

    private Label _deviceName = null!;
    private Label _stateTitle = null!;
    private Label _stateMessage = null!;
    private Label _badge = null!;
    private Label _lastDevice = null!;
    private Label _footerStatus = null!;
    private Panel _glyph = null!;
    private Button _primary = null!;
    private Button _contextHelp = null!;

    private Func<Task>? _primaryAction;
    private string _currentHelpTopic = "start";

    public SmartMainForm()
    {
        Text = "Mobile Connector  •  v" + Application.ProductVersion;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(820, 590);
        Size = new Size(980, 660);
        BackColor = Canvas;
        Font = new Font("Segoe UI", 10f);
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ShowIcon = true;
        ShowInTaskbar = true;

        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch { }

        BuildUi();
        ApplySnapshot(new SmartSnapshot(SmartStateKind.Detecting));

        _pollTimer.Tick += async (_, _) => await RefreshStateAsync();
        Shown += async (_, _) =>
        {
            _pollTimer.Start();
            await RefreshStateAsync(forcePnp: true);
        };
        FormClosing += (_, _) =>
        {
            _pollTimer.Stop();
            _lifetime.Cancel();
        };
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Canvas,
            RightToLeft = RightToLeft.No
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        Controls.Add(root);

        var header = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(18, 37, 63),
            Padding = new Padding(28, 0, 28, 0)
        };
        var headerGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        headerGrid.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "MOBILE CONNECTOR",
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 17.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        headerGrid.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "گوشی را وصل کن؛ بقیه کارها را برنامه انجام می‌دهد",
            ForeColor = Color.FromArgb(202, 214, 233),
            Font = new Font("Segoe UI", 9.7f),
            TextAlign = ContentAlignment.MiddleRight,
            RightToLeft = RightToLeft.Yes
        }, 1, 0);
        header.Controls.Add(headerGrid);
        root.Controls.Add(header, 0, 0);

        var stage = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 3,
            BackColor = Canvas,
            Margin = Padding.Empty,
            Padding = new Padding(18, 14, 18, 12),
            RightToLeft = RightToLeft.No
        };
        stage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 13));
        stage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 74));
        stage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 13));
        stage.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        stage.RowStyles.Add(new RowStyle(SizeType.Absolute, 452));
        stage.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        root.Controls.Add(stage, 0, 1);

        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Surface,
            Padding = new Padding(34, 24, 34, 20),
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes
        };
        Round(card, 20);
        SoftBorder(card, 20);
        stage.Controls.Add(card, 1, 1);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 9,
            Margin = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.Yes
        };
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        card.Controls.Add(content);

        _badge = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes
        };
        content.Controls.Add(_badge, 0, 0);

        var glyphHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty
        };
        glyphHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        glyphHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
        glyphHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _glyph = new Panel { Dock = DockStyle.Fill, Margin = new Padding(3), BackColor = AccentSoft };
        Round(_glyph, 30);
        _glyph.Paint += (_, e) => PaintPhoneGlyph(e.Graphics, _glyph.ClientRectangle);
        glyphHost.Controls.Add(_glyph, 1, 0);
        content.Controls.Add(glyphHost, 0, 1);

        _deviceName = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 17f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes,
            AutoEllipsis = true
        };
        content.Controls.Add(_deviceName, 0, 2);

        _stateTitle = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 14.2f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes,
            AutoEllipsis = true
        };
        content.Controls.Add(_stateTitle, 0, 3);

        _stateMessage = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.TopCenter,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 9.7f),
            RightToLeft = RightToLeft.Yes,
            Padding = new Padding(12, 4, 12, 0)
        };
        content.Controls.Add(_stateMessage, 0, 4);

        var primaryHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(0, 4, 0, 6)
        };
        primaryHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        primaryHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 270));
        primaryHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _primary = MakeButton("نمایش گوشی", true);
        _primary.Dock = DockStyle.Fill;
        _primary.Margin = new Padding(5, 0, 5, 0);
        _primary.Click += async (_, _) => await RunPrimaryAsync();
        primaryHost.Controls.Add(_primary, 1, 0);
        content.Controls.Add(primaryHost, 0, 5);

        var quick = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(30, 2, 30, 2),
            RightToLeft = RightToLeft.Yes
        };
        for (int i = 0; i < 3; i++) quick.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        var wifi = MakeLinkButton("اتصال بی‌سیم");
        wifi.Click += async (_, _) => await RunFriendlyAsync(ConnectWifiAsync);
        var settings = MakeLinkButton("تنظیمات");
        settings.Click += (_, _) => ShowSimpleSettings();
        var help = MakeLinkButton("راهنما");
        help.Click += (_, _) => ShowHelpCenter("start");
        quick.Controls.Add(wifi, 0, 0);
        quick.Controls.Add(settings, 1, 0);
        quick.Controls.Add(help, 2, 0);
        content.Controls.Add(quick, 0, 6);

        _contextHelp = MakeLinkButton("راهنمای همین مرحله");
        _contextHelp.Dock = DockStyle.Fill;
        _contextHelp.TextAlign = ContentAlignment.MiddleCenter;
        _contextHelp.Click += (_, _) => ShowHelpCenter(_currentHelpTopic);
        content.Controls.Add(_contextHelp, 0, 7);

        _lastDevice = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(137, 149, 166),
            Font = new Font("Segoe UI", 8.7f),
            RightToLeft = RightToLeft.Yes
        };
        content.Controls.Add(_lastDevice, 0, 8);
        UpdateLastDeviceText();

        var footer = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Surface,
            Padding = new Padding(22, 0, 22, 0)
        };
        var footerGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        footerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        footerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        footerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        footerGrid.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "Mobile Connector  •  v" + Application.ProductVersion,
            ForeColor = Color.FromArgb(145, 155, 170),
            Font = new Font("Segoe UI", 8.6f),
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        _footerStatus = new Label
        {
            Dock = DockStyle.Fill,
            Text = "●  Smart Connect",
            ForeColor = Success,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            RightToLeft = RightToLeft.Yes
        };
        footerGrid.Controls.Add(_footerStatus, 1, 0);
        var advanced = MakeLinkButton("حالت پیشرفته  ›");
        advanced.TextAlign = ContentAlignment.MiddleRight;
        advanced.Click += (_, _) => OpenAdvancedMode();
        footerGrid.Controls.Add(advanced, 2, 0);
        footer.Controls.Add(footerGrid);
        root.Controls.Add(footer, 0, 2);
    }

    private async Task RefreshStateAsync(bool forcePnp = false)
    {
        if (_refreshing || _working || IsDisposed || !Visible) return;
        _refreshing = true;
        try
        {
            var runtime = Runtime();
            var devices = (await AdbClient.DevicesAsync(runtime, _lifetime.Token))
                .Where(d => !d.Link.Equals("Emulator", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var ready = devices.Where(d => d.State == "device").ToList();
            if (ready.Count > 1)
            {
                ApplySnapshot(new SmartSnapshot(SmartStateKind.Multiple, Devices: ready));
                return;
            }
            if (ready.Count == 1)
            {
                var d = ready[0];
                ApplySnapshot(new SmartSnapshot(d.Link == "Wi-Fi" ? SmartStateKind.ReadyWifi : SmartStateKind.ReadyUsb, d));
                return;
            }

            var unauthorized = devices.FirstOrDefault(d => d.State == "unauthorized");
            if (unauthorized is not null)
            {
                ApplySnapshot(new SmartSnapshot(SmartStateKind.Unauthorized, unauthorized));
                return;
            }

            var offline = devices.FirstOrDefault(d => d.State is "offline" or "no permissions");
            if (offline is not null)
            {
                ApplySnapshot(new SmartSnapshot(SmartStateKind.Offline, offline));
                return;
            }

            if (forcePnp || DateTime.UtcNow - _lastPnpScanUtc > TimeSpan.FromSeconds(7))
            {
                _lastPnpPhones = await _driverBank.ScanAsync(_lifetime.Token);
                _lastPnpScanUtc = DateTime.UtcNow;
            }

            var driverProblem = _lastPnpPhones.FirstOrDefault(p => p.Health == DriverHealth.NeedsDriver);
            if (driverProblem is not null)
            {
                ApplySnapshot(new SmartSnapshot(SmartStateKind.DriverProblem, Usb: driverProblem));
                if (driverProblem.AutoInstall && driverProblem.DirectDownload is not null &&
                    _autoRepairAttempted.Add(driverProblem.InstanceId))
                    _ = AutoRepairKnownDriverAsync(driverProblem, silentFailure: true);
                return;
            }

            var usbDebug = _lastPnpPhones.FirstOrDefault(p => p.Health is DriverHealth.UsbDebuggingNeeded or DriverHealth.Ready);
            if (usbDebug is not null)
            {
                ApplySnapshot(new SmartSnapshot(SmartStateKind.UsbDebugging, Usb: usbDebug));
                return;
            }

            ApplySnapshot(new SmartSnapshot(SmartStateKind.NoPhone));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            ApplySnapshot(new SmartSnapshot(SmartStateKind.Error, Error: ex.Message));
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void ApplySnapshot(SmartSnapshot snapshot)
    {
        _snapshot = snapshot;
        _primaryAction = null;
        _primary.Visible = true;
        _primary.Enabled = true;
        _contextHelp.Visible = true;

        string device = "منتظر گوشی";
        string title;
        string message;
        string badge;
        Color accent;
        Color soft;
        string help;
        string? primary = null;

        switch (snapshot.Kind)
        {
            case SmartStateKind.Detecting:
                title = "دارم گوشی را بررسی می‌کنم…";
                message = "چند لحظه صبر کن؛ وضعیت اتصال به‌صورت خودکار بررسی می‌شود.";
                badge = "در حال بررسی";
                accent = Accent;
                soft = AccentSoft;
                help = "start";
                _primary.Visible = false;
                break;

            case SmartStateKind.NoPhone:
                title = "گوشی را به کامپیوتر وصل کن";
                message = "از یک کابل داده USB استفاده کن. وقتی گوشی پیدا شود، مرحله بعد را همین‌جا نشانت می‌دهم.";
                badge = "منتظر گوشی";
                accent = Accent;
                soft = AccentSoft;
                help = "usb";
                _primary.Visible = false;
                break;

            case SmartStateKind.ReadyUsb:
                device = CleanModel(snapshot.Device?.Model);
                title = "گوشی آماده است";
                message = "اتصال USB آماده است. برای نمایش و کنترل گوشی روی دکمه زیر بزن.";
                badge = "USB  •  آماده";
                accent = Success;
                soft = SuccessSoft;
                help = "display";
                primary = "نمایش گوشی";
                _primaryAction = () => MirrorDeviceAsync(snapshot.Device!);
                break;

            case SmartStateKind.ReadyWifi:
                device = CleanModel(snapshot.Device?.Model);
                title = "گوشی آماده اتصال بی‌سیم است";
                message = "گوشی روی Wi‑Fi پیدا شده و آماده نمایش است.";
                badge = "Wi‑Fi  •  آماده";
                accent = Success;
                soft = SuccessSoft;
                help = "wifi";
                primary = "نمایش گوشی";
                _primaryAction = () => MirrorDeviceAsync(snapshot.Device!);
                break;

            case SmartStateKind.Unauthorized:
                device = CleanModel(snapshot.Device?.Model);
                title = "گوشی منتظر اجازه شماست";
                message = "قفل گوشی را باز کن و پیام «Allow USB debugging» را تأیید کن. بعد دوباره بررسی می‌کنم.";
                badge = "نیاز به تأیید";
                accent = Warning;
                soft = WarningSoft;
                help = "authorization";
                primary = "دوباره بررسی کن";
                _primaryAction = () => RefreshStateAsync(forcePnp: true);
                break;

            case SmartStateKind.Offline:
                device = CleanModel(snapshot.Device?.Model);
                title = "ارتباط با گوشی نیاز به بازسازی دارد";
                message = "این مورد معمولاً با راه‌اندازی دوباره سرویس اتصال برطرف می‌شود.";
                badge = "نیاز به ترمیم";
                accent = Warning;
                soft = WarningSoft;
                help = "troubleshoot";
                primary = "رفع مشکل اتصال";
                _primaryAction = RepairAdbAsync;
                break;

            case SmartStateKind.DriverProblem:
                device = snapshot.Usb?.DisplayName ?? snapshot.Usb?.Vendor ?? "Android";
                title = "یک مشکل اتصال پیدا شد";
                message = snapshot.Usb?.AutoInstall == true
                    ? "Mobile Connector می‌تواند درایور تأییدشده این گوشی را خودش آماده و نصب کند."
                    : "برای این گوشی باید مسیر مناسب درایور بررسی شود؛ هیچ درایور ناشناخته‌ای نصب نمی‌شود.";
                badge = "نیاز به رفع مشکل";
                accent = Warning;
                soft = WarningSoft;
                help = "driver";
                primary = "رفع مشکل خودکار";
                _primaryAction = () => RepairDriverAsync(snapshot.Usb!);
                break;

            case SmartStateKind.UsbDebugging:
                device = snapshot.Usb?.DisplayName ?? snapshot.Usb?.Vendor ?? "Android";
                title = "یک تنظیم روی گوشی لازم است";
                message = "USB debugging را روشن کن و اگر پیام اجازه ظاهر شد، Allow را بزن.";
                badge = "نیاز به تنظیم گوشی";
                accent = Warning;
                soft = WarningSoft;
                help = "usb-debug";
                primary = "راهنمای مرحله‌به‌مرحله";
                _primaryAction = () => { ShowHelpCenter("usb-debug"); return Task.CompletedTask; };
                break;

            case SmartStateKind.Multiple:
                device = (snapshot.Devices?.Count ?? 0) + " گوشی";
                title = "چند گوشی آماده هستند";
                message = "گوشی موردنظرت را انتخاب کن؛ بقیه اتصال خودکار انجام می‌شود.";
                badge = "چند دستگاه";
                accent = Accent;
                soft = AccentSoft;
                help = "devices";
                primary = "انتخاب گوشی";
                _primaryAction = ChooseAndMirrorAsync;
                break;

            case SmartStateKind.Working:
                device = snapshot.Usb?.DisplayName ?? CleanModel(snapshot.Device?.Model);
                title = "دارم اتصال را آماده می‌کنم…";
                message = "این مرحله خودکار انجام می‌شود. گوشی را وصل نگه دار.";
                badge = "در حال انجام";
                accent = Accent;
                soft = AccentSoft;
                help = "troubleshoot";
                _primary.Visible = false;
                break;

            default:
                title = "نتونستم وضعیت اتصال را کامل بررسی کنم";
                message = string.IsNullOrWhiteSpace(snapshot.Error)
                    ? "دوباره تلاش کن. اگر مشکل ادامه داشت، راهنمای عیب‌یابی را باز کن."
                    : "دوباره تلاش کن؛ اگر مشکل ادامه داشت از بخش راهنما یا حالت پیشرفته استفاده کن.";
                badge = "نیاز به بررسی";
                accent = Danger;
                soft = DangerSoft;
                help = "troubleshoot";
                primary = "تلاش دوباره";
                _primaryAction = () => RefreshStateAsync(forcePnp: true);
                break;
        }

        _deviceName.Text = device;
        _stateTitle.Text = title;
        _stateMessage.Text = message;
        _badge.Text = badge;
        _badge.ForeColor = accent;
        _glyph.BackColor = soft;
        _glyph.Tag = accent;
        _glyph.Invalidate();
        _currentHelpTopic = help;
        _contextHelp.Text = help == "start" ? "راهنمای استفاده" : "راهنمای همین مرحله";
        _footerStatus.Text = snapshot.Kind is SmartStateKind.ReadyUsb or SmartStateKind.ReadyWifi
            ? "●  آماده اتصال"
            : snapshot.Kind == SmartStateKind.Working ? "●  در حال آماده‌سازی" : "●  Smart Connect";
        _footerStatus.ForeColor = accent;

        if (primary is not null)
        {
            _primary.Text = primary;
            _primary.BackColor = Accent;
            _primary.ForeColor = Color.White;
        }

        UpdateLastDeviceText();
    }

    private async Task RunPrimaryAsync()
    {
        var action = _primaryAction;
        if (action is null || _working) return;
        await RunFriendlyAsync(action);
    }

    private async Task RunFriendlyAsync(Func<Task> action)
    {
        if (_working) return;
        try
        {
            _working = true;
            _primary.Enabled = false;
            await action();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (HttpRequestException ex)
        {
            AppDialog.Show(this, "دانلود انجام نشد",
                "اتصال اینترنت را بررسی کن و دوباره تلاش کن.\n\n" + ex.Message,
                AppDialogKind.Warning);
        }
        catch (Exception ex)
        {
            AppDialog.Show(this, "اتصال کامل نشد", FriendlyError(ex.Message), AppDialogKind.Warning);
        }
        finally
        {
            _working = false;
            _primary.Enabled = true;
            await RefreshStateAsync(forcePnp: true);
        }
    }

    private async Task MirrorDeviceAsync(AndroidDevice device)
    {
        ApplySnapshot(new SmartSnapshot(SmartStateKind.Working, Device: device));
        var runtime = Runtime();
        SaveLastDevice(device);
        await AdbClient.MirrorAsync(runtime, device.Serial, _settings.Scrcpy, _lifetime.Token);
    }

    private async Task ChooseAndMirrorAsync()
    {
        var devices = _snapshot.Devices ?? Array.Empty<AndroidDevice>();
        if (devices.Count == 0)
        {
            await RefreshStateAsync();
            return;
        }
        AndroidDevice? selected = ShowDevicePicker(devices);
        if (selected is not null) await MirrorDeviceAsync(selected);
    }

    private AndroidDevice? ShowDevicePicker(IReadOnlyList<AndroidDevice> devices)
    {
        using var dialog = NewDialog("انتخاب گوشی", new Size(560, 250));
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(24), BackColor = Canvas };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(InfoLabel("گوشی‌ای که می‌خواهی نمایش داده شود را انتخاب کن.", true), 0, 0);
        var combo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            RightToLeft = RightToLeft.No,
            Font = new Font("Segoe UI", 10.5f),
            FlatStyle = FlatStyle.Flat
        };
        foreach (var d in devices) combo.Items.Add($"{CleanModel(d.Model)}  —  {d.Link}");
        combo.SelectedIndex = 0;
        root.Controls.Add(combo, 0, 1);
        var ok = MakeButton("ادامه", true); ok.DialogResult = DialogResult.OK;
        var cancel = MakeButton("انصراف", false); cancel.DialogResult = DialogResult.Cancel;
        root.Controls.Add(ButtonRow(ok, cancel), 0, 2);
        dialog.Controls.Add(root);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK ? devices[combo.SelectedIndex] : null;
    }

    private async Task RepairAdbAsync()
    {
        ApplySnapshot(new SmartSnapshot(SmartStateKind.Working, Device: _snapshot.Device));
        var runtime = Runtime();
        await AdbClient.CommandAsync(runtime, _lifetime.Token, "kill-server");
        await Task.Delay(450, _lifetime.Token);
        await AdbClient.CommandAsync(runtime, _lifetime.Token, "start-server");
        await Task.Delay(850, _lifetime.Token);
    }

    private async Task RepairDriverAsync(UsbPhone phone)
    {
        ApplySnapshot(new SmartSnapshot(SmartStateKind.Working, Usb: phone));
        if (phone.AutoInstall && phone.DirectDownload is not null)
        {
            await _driverBank.InstallOfficialDownloadAsync(phone, _lifetime.Token);
            await Task.Delay(1100, _lifetime.Token);
            return;
        }

        if (phone.OfflinePackage is not null)
        {
            await _driverBank.InstallOfflineAsync(phone, _lifetime.Token);
            await Task.Delay(1100, _lifetime.Token);
            return;
        }

        ShowHelpCenter("driver");
    }

    private async Task AutoRepairKnownDriverAsync(UsbPhone phone, bool silentFailure)
    {
        if (_working || IsDisposed) return;
        try
        {
            _working = true;
            ApplySnapshot(new SmartSnapshot(SmartStateKind.Working, Usb: phone));
            await _driverBank.InstallOfficialDownloadAsync(phone, _lifetime.Token);
            await Task.Delay(1200, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!silentFailure)
                AppDialog.Show(this, "رفع خودکار کامل نشد", FriendlyError(ex.Message), AppDialogKind.Warning);
        }
        finally
        {
            _working = false;
            await RefreshStateAsync(forcePnp: true);
        }
    }

    private async Task ConnectWifiAsync()
    {
        ApplySnapshot(new SmartSnapshot(SmartStateKind.Working));
        var runtime = Runtime();

        var ready = (await AdbClient.DevicesAsync(runtime, _lifetime.Token))
            .Where(d => d.State == "device" && d.Link == "Wi-Fi")
            .ToList();
        if (ready.Count > 0)
        {
            var selected = ready.Count == 1 ? ready[0] : ShowDevicePicker(ready);
            if (selected is not null) await MirrorDeviceAsync(selected);
            return;
        }

        var services = await AdbClient.MdnsServicesAsync(runtime, _lifetime.Token);
        var connectServices = services.Where(s => s.ServiceType == "connect").ToList();
        if (connectServices.Count > 0)
        {
            var service = connectServices[0];
            var result = await AdbClient.ConnectAsync(runtime, service.Endpoint, _lifetime.Token);
            if (!result.Ok || result.Output.Contains("failed", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("گوشی روی Wi‑Fi پیدا شد ولی اتصال کامل نشد. Wireless debugging را یک بار خاموش و روشن کن.");
            await Task.Delay(700, _lifetime.Token);
            var connected = (await AdbClient.DevicesAsync(runtime, _lifetime.Token))
                .FirstOrDefault(d => d.State == "device" && d.Link == "Wi-Fi");
            if (connected is not null)
            {
                await MirrorDeviceAsync(connected);
                return;
            }
        }

        var pairingServices = services.Where(s => s.ServiceType == "pairing").ToList();
        string initialIp = pairingServices.FirstOrDefault()?.Ip ?? string.Empty;
        string initialPort = pairingServices.FirstOrDefault()?.Port.ToString() ?? string.Empty;
        var pair = ShowWifiPairDialog(initialIp, initialPort);
        if (!pair.Accepted) return;

        string pairEndpoint = AdbClient.Endpoint(pair.Ip, pair.PairPort);
        var pairResult = await AdbClient.PairAsync(runtime, pairEndpoint, pair.Code, _lifetime.Token);
        if (!pairResult.Ok || !pairResult.Output.Contains("success", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("جفت‌سازی کامل نشد. کد شش‌رقمی را دوباره از صفحه Wireless debugging بگیر و امتحان کن.");

        string? connectEndpoint = await WaitForWifiConnectEndpointAsync(runtime, pair.Ip, TimeSpan.FromSeconds(9));
        if (connectEndpoint is null)
        {
            var manual = ShowWifiConnectDialog(pair.Ip);
            if (!manual.Accepted) return;
            connectEndpoint = AdbClient.Endpoint(manual.Ip, manual.Port);
        }

        var connectResult = await AdbClient.ConnectAsync(runtime, connectEndpoint, _lifetime.Token);
        if (!connectResult.Ok || connectResult.Output.Contains("failed", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("اتصال بی‌سیم کامل نشد. گوشی و کامپیوتر باید روی یک شبکه Wi‑Fi باشند.");

        await Task.Delay(700, _lifetime.Token);
        var wifiDevice = (await AdbClient.DevicesAsync(runtime, _lifetime.Token))
            .FirstOrDefault(d => d.State == "device" && d.Link == "Wi-Fi");
        if (wifiDevice is null)
            throw new InvalidOperationException("جفت‌سازی انجام شد ولی گوشی هنوز برای نمایش آماده نشده است. چند ثانیه بعد دوباره «اتصال بی‌سیم» را بزن.");

        await MirrorDeviceAsync(wifiDevice);
    }

    private async Task<string?> WaitForWifiConnectEndpointAsync(ToolRuntime runtime, string ip, TimeSpan timeout)
    {
        DateTime until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            var services = await AdbClient.MdnsServicesAsync(runtime, _lifetime.Token);
            var match = services.FirstOrDefault(s => s.ServiceType == "connect" && s.Ip.Equals(ip, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match.Endpoint;
            await Task.Delay(650, _lifetime.Token);
        }
        return null;
    }

    private (bool Accepted, string Ip, string PairPort, string Code) ShowWifiPairDialog(string initialIp, string initialPort)
    {
        using var dialog = NewDialog("اتصال بی‌سیم", new Size(680, 430));
        var ip = NewTextBox("192.168.1.20"); ip.Text = initialIp;
        var port = NewTextBox("37123"); port.Text = initialPort;
        var code = NewTextBox("000000"); code.MaxLength = 6; code.UseSystemPasswordChar = true;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, ColumnCount = 1, Padding = new Padding(26), BackColor = Canvas };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(InfoLabel("روی گوشی: Developer options → Wireless debugging → Pair device with pairing code", true), 0, 0);
        root.Controls.Add(InfoLabel("اگر IP و پورت خودکار پیدا شده باشند، فقط کد شش‌رقمی را وارد کن."), 0, 1);

        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, RightToLeft = RightToLeft.Yes };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        row.Controls.Add(Field("IP گوشی", ip), 0, 0);
        row.Controls.Add(Field("پورت Pairing", port), 1, 0);
        root.Controls.Add(row, 0, 2);
        root.Controls.Add(Field("کد شش‌رقمی", code), 0, 3);

        var show = new CheckBox { Text = "نمایش کد", AutoSize = true, RightToLeft = RightToLeft.Yes, ForeColor = Muted };
        show.CheckedChanged += (_, _) => code.UseSystemPasswordChar = !show.Checked;
        root.Controls.Add(show, 0, 4);

        bool accepted = false;
        var ok = MakeButton("جفت‌سازی", true);
        ok.Click += (_, _) =>
        {
            try
            {
                _ = AdbClient.Endpoint(ip.Text, port.Text);
                if (!System.Text.RegularExpressions.Regex.IsMatch(code.Text.Trim(), @"^\d{6}$"))
                    throw new ArgumentException("کد جفت‌سازی باید ۶ رقم باشد.");
                accepted = true;
                dialog.DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                AppDialog.Show(dialog, "اطلاعات اتصال درست نیست", ex.Message, AppDialogKind.Warning);
            }
        };
        var help = MakeButton("راهنما", false);
        help.Click += (_, _) => ShowHelpCenter("wifi");
        var cancel = MakeButton("انصراف", false); cancel.DialogResult = DialogResult.Cancel;
        root.Controls.Add(ButtonRow(ok, help, cancel), 0, 5);
        dialog.Controls.Add(root);
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK) accepted = false;
        string codeValue = code.Text.Trim();
        code.Clear();
        return (accepted, ip.Text.Trim(), port.Text.Trim(), codeValue);
    }

    private (bool Accepted, string Ip, string Port) ShowWifiConnectDialog(string initialIp)
    {
        using var dialog = NewDialog("پورت اتصال بی‌سیم", new Size(610, 320));
        var ip = NewTextBox("192.168.1.20"); ip.Text = initialIp;
        var port = NewTextBox("41341");
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1, Padding = new Padding(26), BackColor = Canvas };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(InfoLabel("پورت اتصال خودکار پیدا نشد. آن را از صفحه اصلی Wireless debugging روی گوشی وارد کن.", true), 0, 0);
        var fields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, RightToLeft = RightToLeft.Yes };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        fields.Controls.Add(Field("IP گوشی", ip), 0, 0);
        fields.Controls.Add(Field("پورت اتصال", port), 1, 0);
        root.Controls.Add(fields, 0, 1);
        var hint = InfoLabel("پورت اتصال با پورت Pairing فرق دارد.");
        hint.ForeColor = Warning;
        root.Controls.Add(hint, 0, 2);
        bool accepted = false;
        var ok = MakeButton("اتصال", true);
        ok.Click += (_, _) =>
        {
            try
            {
                _ = AdbClient.Endpoint(ip.Text, port.Text);
                accepted = true;
                dialog.DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                AppDialog.Show(dialog, "اطلاعات اتصال درست نیست", ex.Message, AppDialogKind.Warning);
            }
        };
        var cancel = MakeButton("انصراف", false); cancel.DialogResult = DialogResult.Cancel;
        root.Controls.Add(ButtonRow(ok, cancel), 0, 3);
        dialog.Controls.Add(root);
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK) accepted = false;
        return (accepted, ip.Text.Trim(), port.Text.Trim());
    }

    private void ShowSimpleSettings()
    {
        using var dialog = NewDialog("تنظیمات", new Size(720, 520));
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1, Padding = new Padding(26), BackColor = Canvas };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 126));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(InfoLabel("تنظیمات ساده؛ برای گزینه‌های فنی‌تر از «حالت پیشرفته» استفاده کن.", true), 0, 0);

        int selected = InferQualityPreset();
        var quality = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, RightToLeft = RightToLeft.Yes };
        for (int i = 0; i < 3; i++) quality.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        var qualityButtons = new List<Button>();
        string[] names = { "مصرف کمتر\n30 FPS", "متعادل\nپیشنهادی", "کیفیت بالا\n60 FPS" };
        void RefreshQuality()
        {
            for (int i = 0; i < qualityButtons.Count; i++)
            {
                bool on = i == selected;
                qualityButtons[i].BackColor = on ? AccentSoft : Surface;
                qualityButtons[i].ForeColor = on ? Accent : Ink;
                qualityButtons[i].FlatAppearance.BorderColor = on ? Accent : Border;
                qualityButtons[i].Text = (on ? "✓  " : string.Empty) + names[i];
            }
        }
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            var b = MakeButton(names[i], false);
            b.Dock = DockStyle.Fill;
            b.Margin = new Padding(6);
            b.Height = 94;
            b.FlatAppearance.BorderSize = 1;
            b.Click += (_, _) => { selected = index; RefreshQuality(); };
            qualityButtons.Add(b);
            quality.Controls.Add(b, i, 0);
        }
        RefreshQuality();
        root.Controls.Add(quality, 0, 1);

        var options = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            RightToLeft = RightToLeft.Yes,
            BackColor = Surface,
            Padding = new Padding(18, 12, 18, 8),
            Margin = new Padding(0, 5, 0, 5)
        };
        Round(options, 14);
        SoftBorder(options, 14);
        var autoReconnect = NewOption("اگر اتصال قطع شد، خودکار دوباره تلاش کن", _settings.AutoReconnect);
        var screenOff = NewOption("هنگام نمایش، صفحه خود گوشی خاموش شود", _settings.Scrcpy.TurnScreenOff);
        var audio = NewOption("صدای گوشی هم منتقل شود", !_settings.Scrcpy.NoAudio);
        options.Controls.Add(autoReconnect);
        options.Controls.Add(screenOff);
        options.Controls.Add(audio);
        root.Controls.Add(options, 0, 2);

        var advanced = MakeLinkButton("تنظیمات حرفه‌ای‌تر  ›");
        advanced.Dock = DockStyle.Fill;
        advanced.TextAlign = ContentAlignment.MiddleCenter;
        advanced.Click += (_, _) => { dialog.Hide(); OpenAdvancedMode(); dialog.Close(); };
        root.Controls.Add(advanced, 0, 3);

        var save = MakeButton("ذخیره", true);
        save.Click += (_, _) =>
        {
            ApplyQualityPreset(selected);
            _settings.AutoReconnect = autoReconnect.Checked;
            _settings.Scrcpy.TurnScreenOff = screenOff.Checked;
            _settings.Scrcpy.NoAudio = !audio.Checked;
            AppSettingsStore.Save(_settings);
            dialog.DialogResult = DialogResult.OK;
        };
        var cancel = MakeButton("انصراف", false); cancel.DialogResult = DialogResult.Cancel;
        root.Controls.Add(ButtonRow(save, cancel), 0, 4);
        dialog.Controls.Add(root);
        dialog.CancelButton = cancel;
        dialog.ShowDialog(this);
    }

    private int InferQualityPreset()
    {
        if (_settings.Scrcpy.MaxFps <= 30 || _settings.Scrcpy.VideoBitRateMbps <= 4) return 0;
        if (_settings.Scrcpy.VideoBitRateMbps >= 12) return 2;
        return 1;
    }

    private void ApplyQualityPreset(int preset)
    {
        switch (preset)
        {
            case 0:
                _settings.Scrcpy.MaxSize = 1280;
                _settings.Scrcpy.VideoBitRateMbps = 4;
                _settings.Scrcpy.MaxFps = 30;
                break;
            case 2:
                _settings.Scrcpy.MaxSize = 0;
                _settings.Scrcpy.VideoBitRateMbps = 16;
                _settings.Scrcpy.MaxFps = 60;
                break;
            default:
                _settings.Scrcpy.MaxSize = 0;
                _settings.Scrcpy.VideoBitRateMbps = 8;
                _settings.Scrcpy.MaxFps = 60;
                break;
        }
        _settings.Scrcpy.Normalize();
    }

    private void OpenAdvancedMode()
    {
        _pollTimer.Stop();
        try
        {
            using var advanced = new MainForm
            {
                Text = "Mobile Connector  •  حالت پیشرفته"
            };
            advanced.ShowDialog(this);
            _settings = AppSettingsStore.Load();
        }
        finally
        {
            if (!IsDisposed)
            {
                _pollTimer.Start();
                _ = RefreshStateAsync(forcePnp: true);
            }
        }
    }

    private void ShowHelpCenter(string topicId)
    {
        var topics = HelpTopics();
        var selected = topics.FirstOrDefault(t => t.Id == topicId) ?? topics[0];
        using var dialog = NewDialog("راهنمای Mobile Connector", new Size(900, 620));

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(18),
            Margin = Padding.Empty,
            BackColor = Canvas,
            RightToLeft = RightToLeft.Yes
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 235));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var search = NewTextBox("جستجو در راهنما…");
        search.RightToLeft = RightToLeft.Yes;
        var searchFrame = InputFrame(search);
        root.Controls.Add(searchFrame, 0, 0);
        root.SetColumnSpan(searchFrame, 2);

        var nav = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Surface,
            Padding = new Padding(8),
            Margin = new Padding(0, 6, 8, 0),
            RightToLeft = RightToLeft.Yes
        };
        Round(nav, 14);
        SoftBorder(nav, 14);

        var article = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Surface,
            Padding = new Padding(26, 22, 26, 22),
            Margin = new Padding(8, 6, 0, 0),
            RightToLeft = RightToLeft.Yes
        };
        Round(article, 14);
        SoftBorder(article, 14);
        root.Controls.Add(nav, 0, 1);
        root.Controls.Add(article, 1, 1);

        void Render(HelpTopic topic)
        {
            selected = topic;
            article.Controls.Clear();
            var stack = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 1,
                RowCount = 3,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                RightToLeft = RightToLeft.Yes,
                BackColor = Surface
            };
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stack.Controls.Add(new Label
            {
                Text = topic.Title,
                Dock = DockStyle.Fill,
                ForeColor = Ink,
                Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                RightToLeft = RightToLeft.Yes
            }, 0, 0);
            stack.Controls.Add(new Label
            {
                Text = topic.Summary,
                Dock = DockStyle.Fill,
                ForeColor = Accent,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                RightToLeft = RightToLeft.Yes
            }, 0, 1);
            stack.Controls.Add(new Label
            {
                Text = topic.Body,
                AutoSize = true,
                MaximumSize = new Size(560, 0),
                ForeColor = Color.FromArgb(65, 78, 97),
                Font = new Font("Segoe UI", 10f),
                TextAlign = ContentAlignment.TopLeft,
                RightToLeft = RightToLeft.Yes,
                Padding = new Padding(0, 4, 0, 16)
            }, 0, 2);
            article.Controls.Add(stack);
        }

        void RebuildNav()
        {
            nav.SuspendLayout();
            nav.Controls.Clear();
            string query = search.Text.Trim();
            foreach (var topic in topics.Where(t => string.IsNullOrWhiteSpace(query) ||
                         (t.Title + " " + t.Summary + " " + t.Body).Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                var b = MakeLinkButton(topic.Title);
                b.Width = 195;
                b.Height = 42;
                b.TextAlign = ContentAlignment.MiddleRight;
                b.BackColor = topic.Id == selected.Id ? AccentSoft : Surface;
                b.ForeColor = topic.Id == selected.Id ? Accent : Ink;
                b.Click += (_, _) => { Render(topic); RebuildNav(); };
                nav.Controls.Add(b);
            }
            nav.ResumeLayout();
        }

        search.TextChanged += (_, _) => RebuildNav();
        Render(selected);
        RebuildNav();
        dialog.Controls.Add(root);
        dialog.ShowDialog(this);
    }

    private static IReadOnlyList<HelpTopic> HelpTopics() => new[]
    {
        new HelpTopic(
            "start",
            "شروع سریع",
            "برای استفاده معمولی فقط گوشی را وصل کن و پیام صفحه اصلی را دنبال کن.",
            "۱. گوشی را با کابل داده USB به کامپیوتر وصل کن.\n\n" +
            "۲. اگر برنامه گفت یک تنظیم روی گوشی لازم است، راهنمای همان مرحله را باز کن.\n\n" +
            "۳. وقتی پیام «گوشی آماده است» را دیدی، «نمایش گوشی» را بزن.\n\n" +
            "Mobile Connector خودش وضعیت Driver، ADB و اجازه اتصال را بررسی می‌کند. لازم نیست این اصطلاحات را بلد باشی.\n\n" +
            "برای اتصال بدون کابل از «اتصال بی‌سیم» استفاده کن. گزینه‌های فنی‌تر هم داخل «حالت پیشرفته» هستند."),

        new HelpTopic(
            "usb",
            "اتصال با کابل USB",
            "کابل باید قابلیت انتقال داده داشته باشد؛ کابل شارژِ صرف کافی نیست.",
            "• گوشی را مستقیم به یکی از پورت‌های USB کامپیوتر وصل کن.\n\n" +
            "• اگر هیچ اتفاقی نیفتاد، یک کابل دیگر یا یک پورت USB دیگر امتحان کن.\n\n" +
            "• روی بعضی گوشی‌ها بعد از اتصال باید حالت USB را از «فقط شارژ» به «انتقال فایل / File transfer» تغییر بدهی.\n\n" +
            "• Mobile Connector بعد از پیدا کردن گوشی، خودش مشخص می‌کند مرحله بعد روشن‌کردن USB debugging، تأیید اجازه یا رفع مشکل Driver است."),

        new HelpTopic(
            "usb-debug",
            "فعال‌کردن USB debugging",
            "این گزینه یک‌بار روی گوشی فعال می‌شود و بعد اتصال‌های بعدی ساده‌تر خواهند بود.",
            "مسیر معمول:\n" +
            "۱. Settings گوشی را باز کن.\n" +
            "۲. وارد About phone / درباره تلفن شو.\n" +
            "۳. چند بار روی Build number / شماره ساخت بزن تا Developer options فعال شود.\n" +
            "۴. به Developer options / گزینه‌های توسعه‌دهنده برو.\n" +
            "۵. USB debugging را روشن کن.\n\n" +
            "در Samsung معمولاً Build number داخل Software information است. در Xiaomi/Redmi/POCO معمولاً باید چند بار روی MIUI/HyperOS version بزنی. اگر مسیر متفاوت بود، داخل Settings عبارت USB debugging را جستجو کن."),

        new HelpTopic(
            "authorization",
            "اجازه اتصال روی گوشی",
            "اگر برنامه می‌گوید گوشی منتظر اجازه است، فقط باید پیام روی خود گوشی را تأیید کنی.",
            "۱. قفل گوشی را باز کن.\n" +
            "۲. پیام Allow USB debugging / اجازه اشکال‌زدایی USB را پیدا کن.\n" +
            "۳. Allow / اجازه را بزن.\n" +
            "۴. اگر گزینه Always allow from this computer را دیدی و کامپیوتر شخصی خودت است، می‌توانی آن را فعال کنی.\n\n" +
            "اگر پیام ظاهر نشد، کابل را جدا و دوباره وصل کن یا USB debugging را یک بار خاموش و روشن کن."),

        new HelpTopic(
            "driver",
            "رفع مشکل Driver",
            "برای گوشی‌های شناخته‌شده، برنامه فقط بسته رسمی و از قبل تأییدشده را نصب می‌کند.",
            "وقتی Windows درایور مناسب گوشی را نداشته باشد، Mobile Connector مدل/سازنده را بررسی می‌کند.\n\n" +
            "برای بسته‌هایی که دانلود و نصب خودکارشان تأیید شده، فایل از منبع رسمی دریافت و قبل از نصب از نظر SHA-256 و امضای دیجیتال بررسی می‌شود. نصب توسط Driver Broker انجام می‌شود و هنگام استفاده از برنامه UAC اضافه نمایش داده نمی‌شود.\n\n" +
            "اگر برای یک سازنده مسیر خودکار امن و تأییدشده وجود نداشته باشد، برنامه درایور ناشناخته یا عمومی را به زور نصب نمی‌کند و راهنمای امن را نشان می‌دهد."),

        new HelpTopic(
            "wifi",
            "اتصال بی‌سیم",
            "برای Android 11 و جدیدتر، Wireless debugging راحت‌ترین مسیر اتصال بدون کابل است.",
            "۱. گوشی و کامپیوتر را روی یک شبکه Wi‑Fi قرار بده.\n" +
            "۲. Developer options را باز کن و Wireless debugging را روشن کن.\n" +
            "۳. در Mobile Connector «اتصال بی‌سیم» را بزن.\n" +
            "۴. اگر گوشی از قبل Pair شده باشد، برنامه تلاش می‌کند خودش آن را پیدا کند.\n" +
            "۵. اگر Pair جدید لازم باشد، روی گوشی Pair device with pairing code را باز کن و کد شش‌رقمی را وارد کن.\n\n" +
            "Pairing port با Connection port فرق دارد؛ برنامه تا حد ممکن هر دو را خودکار پیدا می‌کند."),

        new HelpTopic(
            "display",
            "نمایش و کنترل گوشی",
            "بعد از آماده‌شدن اتصال، «نمایش گوشی» scrcpy را با تنظیمات ذخیره‌شده اجرا می‌کند.",
            "• موس و کیبورد کامپیوتر برای کنترل گوشی استفاده می‌شوند.\n" +
            "• کیفیت تصویر از بخش «تنظیمات» قابل تغییر است.\n" +
            "• اگر کیفیت بالا روی شبکه ضعیف کند بود، حالت «مصرف کمتر» را انتخاب کن.\n" +
            "• تنظیمات دقیق‌تر مثل bitrate، FPS، نوع کنترل موس/کیبورد و کلید میانبر در حالت پیشرفته قرار دارند."),

        new HelpTopic(
            "devices",
            "چند گوشی متصل",
            "اگر چند گوشی آماده باشند، فقط گوشی موردنظر را انتخاب کن.",
            "Mobile Connector هیچ دستگاهی را به‌صورت حدسی انتخاب نمی‌کند. وقتی چند گوشی در وضعیت Ready باشند، فهرست ساده‌ای نشان داده می‌شود و بعد از انتخاب فقط همان دستگاه نمایش داده می‌شود."),

        new HelpTopic(
            "advanced",
            "حالت پیشرفته",
            "این بخش برای کاربرانی است که به کنترل فنی و گزارش کامل نیاز دارند.",
            "در پایین صفحه اصلی روی «حالت پیشرفته» بزن.\n\n" +
            "در این بخش می‌توانی روش اتصال را دستی انتخاب کنی، تنظیمات کامل scrcpy را تغییر بدهی، گزارش Diagnostics را ببینی، Log عملیات را باز کنی و اطلاعات فنی اتصال را بررسی کنی.\n\n" +
            "کاربر معمولی برای استفاده روزمره به این قسمت نیازی ندارد."),

        new HelpTopic(
            "troubleshoot",
            "حل مشکلات رایج",
            "بیشتر خطاهای اتصال با چند بررسی ساده حل می‌شوند.",
            "اگر گوشی پیدا نمی‌شود:\n• کابل داده و پورت USB دیگری امتحان کن.\n• حالت USB را روی File transfer قرار بده.\n\n" +
            "اگر گوشی منتظر اجازه است:\n• قفل گوشی را باز کن و پیام Allow USB debugging را تأیید کن.\n\n" +
            "اگر ارتباط Offline است:\n• «رفع مشکل اتصال» را بزن تا سرویس ADB دوباره راه‌اندازی شود.\n\n" +
            "اگر Driver مشکل دارد:\n• گوشی را وصل نگه دار تا Mobile Connector بسته امن مناسب را بررسی کند.\n\n" +
            "اگر مشکل ادامه داشت، از حالت پیشرفته گزارش Diagnostics بگیر.")
    };

    private ToolRuntime Runtime()
    {
        _runtime ??= ToolRuntime.GetOrAsk(this)
            ?? throw new InvalidOperationException("ابزار اتصال آماده نشد. برنامه را دوباره باز کن و دوباره تلاش کن.");
        return _runtime;
    }

    private void SaveLastDevice(AndroidDevice device)
    {
        _settings.LastDevice = new LastDeviceSettings
        {
            Serial = device.Serial,
            Model = CleanModel(device.Model),
            Link = device.Link,
            Endpoint = device.Link == "Wi-Fi" ? device.Serial : null,
            LastConnectedUtc = DateTimeOffset.UtcNow
        };
        AppSettingsStore.Save(_settings);
        UpdateLastDeviceText();
    }

    private void UpdateLastDeviceText()
    {
        var last = _settings.LastDevice;
        _lastDevice.Text = last is null || string.IsNullOrWhiteSpace(last.Serial)
            ? ""
            : $"آخرین اتصال: {CleanModel(last.Model)}  •  {(last.Link == "Wi-Fi" ? "Wi‑Fi" : last.Link)}";
    }

    private static string CleanModel(string? model)
    {
        if (string.IsNullOrWhiteSpace(model) || model == "—") return "Android";
        return model.Replace('_', ' ').Trim();
    }

    private static string FriendlyError(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "عملیات کامل نشد. دوباره تلاش کن.";
        if (value.Contains("unauthorized", StringComparison.OrdinalIgnoreCase))
            return "گوشی منتظر اجازه شماست. قفل گوشی را باز کن و Allow USB debugging را بزن.";
        if (value.Contains("offline", StringComparison.OrdinalIgnoreCase))
            return "ارتباط با گوشی موقتاً قطع شده است. «رفع مشکل اتصال» را بزن و دوباره امتحان کن.";
        return value;
    }

    private static void PaintPhoneGlyph(Graphics g, Rectangle rect)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color color = Accent;
        if (g.ClipBounds.Width > 0) { }
        int w = Math.Max(20, rect.Width / 3);
        int h = Math.Max(34, rect.Height / 2);
        int x = rect.Left + (rect.Width - w) / 2;
        int y = rect.Top + (rect.Height - h) / 2;
        using var pen = new Pen(color, 2.4f);
        using var path = RoundedPath(new Rectangle(x, y, w, h), 5);
        g.DrawPath(pen, path);
        g.DrawLine(pen, x + w / 3, y + 5, x + (w * 2) / 3, y + 5);
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, x + w / 2 - 1.7f, y + h - 6, 3.4f, 3.4f);
    }

    private static Button MakeButton(string text, bool primary)
    {
        var button = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            Height = 46,
            Width = 150,
            Margin = new Padding(6),
            Cursor = Cursors.Hand,
            BackColor = primary ? Accent : Surface,
            ForeColor = primary ? Color.White : Ink,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes
        };
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = Border;
        button.FlatAppearance.MouseOverBackColor = primary ? AccentHover : Color.FromArgb(248, 250, 253);
        button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(30, 64, 175) : Color.FromArgb(241, 245, 250);
        Round(button, 10);
        return button;
    }

    private static Button MakeLinkButton(string text)
    {
        var button = new Button
        {
            Text = text,
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.Transparent,
            ForeColor = Accent,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(4),
            RightToLeft = RightToLeft.Yes
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = AccentSoft;
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(225, 235, 254);
        return button;
    }

    private static TextBox NewTextBox(string placeholder) => new()
    {
        PlaceholderText = placeholder,
        BorderStyle = BorderStyle.None,
        Font = new Font("Segoe UI", 10.2f),
        RightToLeft = RightToLeft.No,
        TextAlign = HorizontalAlignment.Left,
        BackColor = Surface,
        ForeColor = Ink,
        Dock = DockStyle.Fill,
        Margin = Padding.Empty
    };

    private static CheckBox NewOption(string text, bool value) => new()
    {
        Text = text,
        Checked = value,
        AutoSize = true,
        RightToLeft = RightToLeft.Yes,
        ForeColor = Ink,
        Font = new Font("Segoe UI", 9.5f),
        Margin = new Padding(8, 7, 8, 7)
    };

    private static Control Field(string label, TextBox box)
    {
        var field = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = new Padding(5), RightToLeft = RightToLeft.Yes };
        field.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        field.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        field.Controls.Add(new Label
        {
            Text = label,
            Dock = DockStyle.Fill,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            RightToLeft = RightToLeft.Yes
        }, 0, 0);
        field.Controls.Add(InputFrame(box), 0, 1);
        return field;
    }

    private static Control InputFrame(TextBox box)
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Surface, Padding = new Padding(9, 8, 9, 5), Margin = new Padding(2) };
        SoftBorder(panel, 8);
        box.Dock = DockStyle.Fill;
        panel.Controls.Add(box);
        return panel;
    }

    private static Label InfoLabel(string text, bool title = false) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        ForeColor = title ? Ink : Muted,
        Font = title ? new Font("Segoe UI", 11.2f, FontStyle.Bold) : new Font("Segoe UI", 9.5f),
        TextAlign = ContentAlignment.MiddleLeft,
        RightToLeft = RightToLeft.Yes
    };

    private static FlowLayoutPanel ButtonRow(params Button[] buttons)
    {
        var row = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            RightToLeft = RightToLeft.No,
            Padding = new Padding(0, 8, 0, 0),
            Margin = Padding.Empty
        };
        row.Controls.AddRange(buttons);
        return row;
    }

    private static Form NewDialog(string title, Size size) => new()
    {
        Text = "Mobile Connector | " + title,
        StartPosition = FormStartPosition.CenterParent,
        FormBorderStyle = FormBorderStyle.FixedDialog,
        MaximizeBox = false,
        MinimizeBox = false,
        ShowInTaskbar = false,
        ClientSize = size,
        Font = new Font("Segoe UI", 10f),
        BackColor = Canvas,
        ForeColor = Ink,
        RightToLeft = RightToLeft.Yes,
        RightToLeftLayout = true
    };

    private static void Round(Control control, int radius)
    {
        void Apply()
        {
            if (control.Width <= 0 || control.Height <= 0) return;
            using var path = RoundedPath(new Rectangle(0, 0, control.Width, control.Height), radius);
            var old = control.Region;
            control.Region = new Region(path);
            old?.Dispose();
        }
        control.SizeChanged += (_, _) => Apply();
        Apply();
    }

    private static GraphicsPath RoundedPath(Rectangle bounds, int radius)
    {
        int d = Math.Max(2, radius * 2);
        int right = bounds.Right - 1;
        int bottom = bounds.Bottom - 1;
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(right - d, bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void SoftBorder(Control control, int radius)
    {
        control.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = RoundedPath(new Rectangle(0, 0, Math.Max(2, control.Width), Math.Max(2, control.Height)), radius);
            using var pen = new Pen(Border, 1f);
            e.Graphics.DrawPath(pen, path);
        };
    }
}
