using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MRR.MobileConnector.Services;

namespace MRR.MobileConnector;

internal sealed class SmartConnectForm : Form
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

    private enum ConnectionMode
    {
        None,
        Usb,
        Wifi
    }

    private enum SmartStateKind
    {
        ChooseMode,
        AwaitUser,
        Detecting,
        Ready,
        NeedsAuthorization,
        NeedsUsbDebugging,
        NeedsWifiPairing,
        NotFound,
        GuidedFix,
        Multiple,
        Working,
        Error
    }

    private enum GuideKind
    {
        None,
        UsbConnect,
        UsbDebugging,
        WifiDebugging,
        Troubleshoot
    }

    private sealed record SmartSnapshot(
        SmartStateKind Kind,
        ConnectionMode Mode,
        AndroidDevice? Device = null,
        UsbPhone? Usb = null,
        IReadOnlyList<AndroidDevice>? Devices = null,
        AdbMdnsService? Service = null,
        string? Detail = null);

    private readonly CancellationTokenSource _lifetime = new();
    private readonly DriverBankService _driverBank = new();
    private readonly HashSet<string> _autoRepairAttempted = new(StringComparer.OrdinalIgnoreCase);

    private AppSettings _settings = AppSettingsStore.Load();
    private ToolRuntime? _runtime;
    private SmartSnapshot _snapshot = new(SmartStateKind.ChooseMode, ConnectionMode.None);
    private ConnectionMode _mode;
    private GuideKind _currentGuide;
    private bool _busy;
    private bool _adbRepairAttempted;

    private Label _badge = null!;
    private Label _title = null!;
    private Label _message = null!;
    private Label _detail = null!;
    private Label _footerStatus = null!;
    private Panel _glyph = null!;
    private Button _usbMode = null!;
    private Button _wifiMode = null!;
    private Button _primary = null!;
    private LinkLabel _help = null!;
    private Func<Task>? _primaryAction;

    public SmartConnectForm()
    {
        Text = $"MobileConnector {DisplayVersion()} — Smart Connect";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(840, 620);
        Size = new Size(1000, 690);
        BackColor = Canvas;
        Font = new Font("Segoe UI", 10f);
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ShowIcon = true;
        ShowInTaskbar = true;

        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        BuildUi();
        ApplySnapshot(new SmartSnapshot(SmartStateKind.ChooseMode, ConnectionMode.None));

        FormClosing += (_, _) => _lifetime.Cancel();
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
            Text = "روش اتصال را انتخاب کن؛ فقط همان مسیر را قدم‌به‌قدم جلو می‌بریم",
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
        stage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12));
        stage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 76));
        stage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12));
        stage.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        stage.RowStyles.Add(new RowStyle(SizeType.Absolute, 482));
        stage.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        root.Controls.Add(stage, 0, 1);

        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Surface,
            Padding = new Padding(38, 22, 38, 20),
            Margin = Padding.Empty
        };
        RoundControl(card, 20);
        card.Paint += (_, e) => DrawRoundedBorder(e.Graphics, card.ClientRectangle, 20, Border);
        stage.Controls.Add(card, 1, 1);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 8,
            Margin = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.Yes
        };
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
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
        glyphHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        glyphHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _glyph = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(4),
            BackColor = AccentSoft
        };
        RoundControl(_glyph, 32);
        _glyph.Paint += (_, e) => PaintConnectionGlyph(e.Graphics, _glyph.ClientRectangle);
        glyphHost.Controls.Add(_glyph, 1, 0);
        content.Controls.Add(glyphHost, 0, 1);

        _title = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 16.5f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes,
            AutoEllipsis = true
        };
        content.Controls.Add(_title, 0, 2);

        _message = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.TopCenter,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 10f),
            RightToLeft = RightToLeft.Yes,
            Padding = new Padding(18, 4, 18, 0)
        };
        content.Controls.Add(_message, 0, 3);

        var modeHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(0, 4, 0, 4),
            RightToLeft = RightToLeft.No
        };
        modeHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        modeHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
        modeHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
        modeHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        _usbMode = MakeModeButton("USB / کابل");
        _wifiMode = MakeModeButton("Wi‑Fi");
        _usbMode.Dock = DockStyle.Fill;
        _wifiMode.Dock = DockStyle.Fill;
        _usbMode.Margin = new Padding(5, 0, 5, 0);
        _wifiMode.Margin = new Padding(5, 0, 5, 0);
        _usbMode.Click += (_, _) => SelectMode(ConnectionMode.Usb);
        _wifiMode.Click += (_, _) => SelectMode(ConnectionMode.Wifi);
        modeHost.Controls.Add(_usbMode, 1, 0);
        modeHost.Controls.Add(_wifiMode, 2, 0);
        content.Controls.Add(modeHost, 0, 4);

        var primaryHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(0, 7, 0, 7)
        };
        primaryHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        primaryHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 310));
        primaryHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _primary = MakePrimaryButton("ادامه");
        _primary.Dock = DockStyle.Fill;
        _primary.Margin = new Padding(4, 0, 4, 0);
        _primary.Click += async (_, _) => await RunPrimaryAsync();
        primaryHost.Controls.Add(_primary, 1, 0);
        content.Controls.Add(primaryHost, 0, 5);

        _help = new LinkLabel
        {
            Dock = DockStyle.Fill,
            Text = "راهنمای این مرحله",
            TextAlign = ContentAlignment.MiddleCenter,
            LinkColor = Accent,
            ActiveLinkColor = AccentHover,
            VisitedLinkColor = Accent,
            LinkBehavior = LinkBehavior.NeverUnderline,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes,
            Cursor = Cursors.Hand
        };
        _help.LinkClicked += (_, _) =>
        {
            if (_currentGuide != GuideKind.None)
                ShowGuide(_currentGuide);
        };
        content.Controls.Add(_help, 0, 6);

        _detail = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(137, 149, 166),
            Font = new Font("Segoe UI", 8.7f),
            RightToLeft = RightToLeft.Yes,
            AutoEllipsis = true,
            Padding = new Padding(14, 0, 14, 0)
        };
        content.Controls.Add(_detail, 0, 7);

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
            Text = $"MobileConnector  •  v{DisplayVersion()}",
            ForeColor = Color.FromArgb(145, 155, 170),
            Font = new Font("Segoe UI", 8.6f),
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        _footerStatus = new Label
        {
            Dock = DockStyle.Fill,
            Text = "●  Smart Connect",
            ForeColor = Accent,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            RightToLeft = RightToLeft.Yes
        };
        footerGrid.Controls.Add(_footerStatus, 1, 0);

        var advanced = new LinkLabel
        {
            Dock = DockStyle.Fill,
            Text = "حالت پیشرفته  ›",
            TextAlign = ContentAlignment.MiddleRight,
            LinkColor = Accent,
            ActiveLinkColor = AccentHover,
            VisitedLinkColor = Accent,
            LinkBehavior = LinkBehavior.NeverUnderline,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes,
            Cursor = Cursors.Hand
        };
        advanced.LinkClicked += (_, _) => OpenAdvancedMode();
        footerGrid.Controls.Add(advanced, 2, 0);
        footer.Controls.Add(footerGrid);
        root.Controls.Add(footer, 0, 2);
    }

    private void SelectMode(ConnectionMode mode)
    {
        if (_busy) return;
        _mode = mode;
        _autoRepairAttempted.Clear();
        _adbRepairAttempted = false;
        ApplySnapshot(new SmartSnapshot(SmartStateKind.AwaitUser, mode));
    }

    private async Task CheckSelectedModeAsync()
    {
        if (_mode == ConnectionMode.None) return;
        _autoRepairAttempted.Clear();
        _adbRepairAttempted = false;
        ApplySnapshot(new SmartSnapshot(SmartStateKind.Detecting, _mode));

        if (_mode == ConnectionMode.Usb)
            await CheckUsbAsync(allowAdbRepair: true);
        else
            await CheckWifiAsync();
    }

    private async Task CheckUsbAsync(bool allowAdbRepair)
    {
        var runtime = Runtime();
        var devices = (await AdbClient.DevicesAsync(runtime, _lifetime.Token))
            .Where(d => !d.Link.Equals("Emulator", StringComparison.OrdinalIgnoreCase) &&
                        d.Link.Equals("USB", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var ready = devices.Where(d => d.State == "device").ToList();
        if (ready.Count > 1)
        {
            ApplySnapshot(new SmartSnapshot(SmartStateKind.Multiple, ConnectionMode.Usb, Devices: ready));
            return;
        }
        if (ready.Count == 1)
        {
            ApplySnapshot(new SmartSnapshot(SmartStateKind.Ready, ConnectionMode.Usb, Device: ready[0]));
            return;
        }

        var unauthorized = devices.FirstOrDefault(d => d.State == "unauthorized");
        if (unauthorized is not null)
        {
            ApplySnapshot(new SmartSnapshot(SmartStateKind.NeedsAuthorization, ConnectionMode.Usb, Device: unauthorized));
            return;
        }

        var offline = devices.FirstOrDefault(d => d.State is "offline" or "no permissions");
        if (offline is not null && allowAdbRepair && !_adbRepairAttempted)
        {
            _adbRepairAttempted = true;
            ApplySnapshot(new SmartSnapshot(
                SmartStateKind.Working,
                ConnectionMode.Usb,
                Device: offline,
                Detail: "دارم سرویس اتصال Android را خودکار بازسازی می‌کنم…"));
            await AdbClient.CommandAsync(runtime, _lifetime.Token, "kill-server");
            await Task.Delay(450, _lifetime.Token);
            await AdbClient.CommandAsync(runtime, _lifetime.Token, "start-server");
            await Task.Delay(850, _lifetime.Token);
            await CheckUsbAsync(allowAdbRepair: false);
            return;
        }
        if (offline is not null)
        {
            ApplySnapshot(new SmartSnapshot(
                SmartStateKind.GuidedFix,
                ConnectionMode.Usb,
                Device: offline,
                Detail: "گوشی با USB دیده می‌شود، اما ارتباط ADB هنوز پایدار نیست."));
            return;
        }

        var phones = await _driverBank.ScanAsync(_lifetime.Token);
        var driverProblem = phones.FirstOrDefault(p => p.Health == DriverHealth.NeedsDriver);
        if (driverProblem is not null)
        {
            if (driverProblem.AutoInstall && driverProblem.DirectDownload is not null &&
                _autoRepairAttempted.Add(driverProblem.InstanceId))
            {
                ApplySnapshot(new SmartSnapshot(
                    SmartStateKind.Working,
                    ConnectionMode.Usb,
                    Usb: driverProblem,
                    Detail: "گوشی با USB شناسایی شد؛ دارم درایور اتصال را خودکار آماده می‌کنم…"));
                try
                {
                    await _driverBank.InstallOfficialDownloadAsync(driverProblem, _lifetime.Token);
                    await Task.Delay(1200, _lifetime.Token);
                    await CheckUsbAsync(allowAdbRepair: false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    ApplySnapshot(new SmartSnapshot(
                        SmartStateKind.GuidedFix,
                        ConnectionMode.Usb,
                        Usb: driverProblem,
                        Detail: FriendlyError(ex.Message)));
                }
                return;
            }

            ApplySnapshot(new SmartSnapshot(
                SmartStateKind.GuidedFix,
                ConnectionMode.Usb,
                Usb: driverProblem,
                Detail: "ویندوز گوشی را می‌بیند، اما اتصال Android هنوز کامل نشده است."));
            return;
        }

        var usbDebug = phones.FirstOrDefault(p =>
            p.Health is DriverHealth.UsbDebuggingNeeded or DriverHealth.Ready);
        if (usbDebug is not null)
        {
            ApplySnapshot(new SmartSnapshot(SmartStateKind.NeedsUsbDebugging, ConnectionMode.Usb, Usb: usbDebug));
            return;
        }

        var anyPhone = phones.FirstOrDefault();
        if (anyPhone is not null)
        {
            ApplySnapshot(new SmartSnapshot(
                SmartStateKind.GuidedFix,
                ConnectionMode.Usb,
                Usb: anyPhone,
                Detail: "گوشی با USB شناسایی شد، اما اتصال Android هنوز آماده نیست."));
            return;
        }

        ApplySnapshot(new SmartSnapshot(SmartStateKind.NotFound, ConnectionMode.Usb));
    }

    private async Task CheckWifiAsync()
    {
        var runtime = Runtime();
        var devices = (await AdbClient.DevicesAsync(runtime, _lifetime.Token))
            .Where(d => !d.Link.Equals("Emulator", StringComparison.OrdinalIgnoreCase) &&
                        d.Link.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var ready = devices.Where(d => d.State == "device").ToList();
        if (ready.Count > 1)
        {
            ApplySnapshot(new SmartSnapshot(SmartStateKind.Multiple, ConnectionMode.Wifi, Devices: ready));
            return;
        }
        if (ready.Count == 1)
        {
            ApplySnapshot(new SmartSnapshot(SmartStateKind.Ready, ConnectionMode.Wifi, Device: ready[0]));
            return;
        }

        var unauthorized = devices.FirstOrDefault(d => d.State == "unauthorized");
        if (unauthorized is not null)
        {
            ApplySnapshot(new SmartSnapshot(SmartStateKind.NeedsAuthorization, ConnectionMode.Wifi, Device: unauthorized));
            return;
        }

        var services = await AdbClient.MdnsServicesAsync(runtime, _lifetime.Token);
        var connect = services.FirstOrDefault(s => s.ServiceType == "connect");
        if (connect is not null)
        {
            ApplySnapshot(new SmartSnapshot(
                SmartStateKind.Working,
                ConnectionMode.Wifi,
                Service: connect,
                Detail: "گوشی روی Wi‑Fi پیدا شد؛ دارم اتصال را کامل می‌کنم…"));

            var result = await AdbClient.ConnectAsync(runtime, connect.Endpoint, _lifetime.Token);
            if (!result.Ok || result.Output.Contains("failed", StringComparison.OrdinalIgnoreCase))
            {
                ApplySnapshot(new SmartSnapshot(
                    SmartStateKind.GuidedFix,
                    ConnectionMode.Wifi,
                    Service: connect,
                    Detail: "گوشی روی Wi‑Fi پیدا شد، اما اتصال کامل نشد."));
                return;
            }

            await Task.Delay(700, _lifetime.Token);
            var connected = (await AdbClient.DevicesAsync(runtime, _lifetime.Token))
                .Where(d => d.Link.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase) && d.State == "device")
                .ToList();
            if (connected.Count == 1)
            {
                ApplySnapshot(new SmartSnapshot(SmartStateKind.Ready, ConnectionMode.Wifi, Device: connected[0]));
                return;
            }
            if (connected.Count > 1)
            {
                ApplySnapshot(new SmartSnapshot(SmartStateKind.Multiple, ConnectionMode.Wifi, Devices: connected));
                return;
            }

            ApplySnapshot(new SmartSnapshot(
                SmartStateKind.GuidedFix,
                ConnectionMode.Wifi,
                Service: connect,
                Detail: "گوشی روی Wi‑Fi دیده شد، اما هنوز برای نمایش آماده نشده است."));
            return;
        }

        var pairing = services.FirstOrDefault(s => s.ServiceType == "pairing");
        if (pairing is not null)
        {
            ApplySnapshot(new SmartSnapshot(
                SmartStateKind.NeedsWifiPairing,
                ConnectionMode.Wifi,
                Service: pairing));
            return;
        }

        ApplySnapshot(new SmartSnapshot(SmartStateKind.NotFound, ConnectionMode.Wifi));
    }

    private async Task PairWifiAsync(AdbMdnsService service)
    {
        string? code = ShowPairCodeDialog(service);
        if (code is null)
        {
            ApplySnapshot(new SmartSnapshot(SmartStateKind.NeedsWifiPairing, ConnectionMode.Wifi, Service: service));
            return;
        }

        var runtime = Runtime();
        ApplySnapshot(new SmartSnapshot(
            SmartStateKind.Working,
            ConnectionMode.Wifi,
            Service: service,
            Detail: "دارم گوشی را با Wi‑Fi جفت می‌کنم…"));

        var pairResult = await AdbClient.PairAsync(runtime, service.Endpoint, code, _lifetime.Token);
        if (!pairResult.Ok || !pairResult.Output.Contains("success", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Pairing کامل نشد. یک کد جدید از Wireless debugging بگیر و دوباره امتحان کن.");

        string? endpoint = await WaitForWifiConnectEndpointAsync(runtime, service.Ip, TimeSpan.FromSeconds(10));
        if (endpoint is null)
        {
            ApplySnapshot(new SmartSnapshot(
                SmartStateKind.GuidedFix,
                ConnectionMode.Wifi,
                Detail: "Pairing انجام شد، اما پورت اتصال Wi‑Fi هنوز پیدا نشده است."));
            return;
        }

        var connectResult = await AdbClient.ConnectAsync(runtime, endpoint, _lifetime.Token);
        if (!connectResult.Ok || connectResult.Output.Contains("failed", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Pairing انجام شد، اما اتصال Wi‑Fi کامل نشد.");

        await Task.Delay(700, _lifetime.Token);
        await CheckWifiAsync();
    }

    private async Task<string?> WaitForWifiConnectEndpointAsync(ToolRuntime runtime, string ip, TimeSpan timeout)
    {
        DateTime until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            var services = await AdbClient.MdnsServicesAsync(runtime, _lifetime.Token);
            var match = services.FirstOrDefault(s =>
                s.ServiceType == "connect" && s.Ip.Equals(ip, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match.Endpoint;
            await Task.Delay(650, _lifetime.Token);
        }
        return null;
    }

    private void ApplySnapshot(SmartSnapshot snapshot)
    {
        _snapshot = snapshot;
        _mode = snapshot.Mode == ConnectionMode.None ? _mode : snapshot.Mode;
        _primaryAction = null;
        _currentGuide = GuideKind.None;

        string title;
        string message;
        string badge;
        string primary = string.Empty;
        string detail = snapshot.Detail ?? string.Empty;
        Color accent = Accent;
        Color soft = AccentSoft;
        bool showPrimary = true;
        bool primaryEnabled = true;
        bool showHelp = false;
        string helpText = "راهنمای این مرحله";

        switch (snapshot.Kind)
        {
            case SmartStateKind.ChooseMode:
                title = "چطور می‌خواهی گوشی را وصل کنی؟";
                message = "یکی از دو مسیر را انتخاب کن تا فقط راهنمای همان روش را ببینی.";
                badge = "انتخاب روش اتصال";
                showPrimary = false;
                detail = "USB / کابل یا Wi‑Fi";
                break;

            case SmartStateKind.AwaitUser when snapshot.Mode == ConnectionMode.Usb:
                title = "اتصال با کابل";
                message = "گوشی را با کابل داده به کامپیوتر وصل کن. وقتی وصل شد، دکمه زیر را بزن.";
                badge = "مسیر USB";
                primary = "گوشی را وصل کردم";
                _primaryAction = CheckSelectedModeAsync;
                detail = "بررسی اتصال فقط بعد از زدن این دکمه شروع می‌شود.";
                break;

            case SmartStateKind.AwaitUser:
                title = "اتصال با Wi‑Fi";
                message = "گوشی و کامپیوتر روی یک Wi‑Fi باشند و Wireless debugging را روی گوشی روشن کن.";
                badge = "مسیر Wi‑Fi";
                primary = "Wireless debugging روشن است";
                _primaryAction = CheckSelectedModeAsync;
                showHelp = true;
                helpText = "راهنمای روشن کردن Wireless debugging";
                _currentGuide = GuideKind.WifiDebugging;
                detail = "برنامه بعد از این مرحله mDNS و ADB Wi‑Fi را بررسی می‌کند.";
                break;

            case SmartStateKind.Detecting:
                title = snapshot.Mode == ConnectionMode.Usb
                    ? "در حال بررسی اتصال USB…"
                    : "در حال بررسی اتصال Wi‑Fi…";
                message = "چند لحظه صبر کن؛ فقط مسیر انتخاب‌شده را بررسی می‌کنم.";
                badge = "در حال بررسی";
                primary = "در حال بررسی…";
                primaryEnabled = false;
                detail = snapshot.Mode == ConnectionMode.Usb ? "USB" : "Wi‑Fi";
                break;

            case SmartStateKind.Ready:
                string model = CleanModel(snapshot.Device?.Model);
                title = model == "Android" ? "گوشی آماده است" : $"{model} آماده است";
                message = snapshot.Mode == ConnectionMode.Usb
                    ? "اتصال USB برقرار است. برای نمایش و کنترل گوشی ادامه بده."
                    : "اتصال Wi‑Fi برقرار است. برای نمایش و کنترل گوشی ادامه بده.";
                badge = snapshot.Mode == ConnectionMode.Usb ? "USB  •  آماده" : "Wi‑Fi  •  آماده";
                primary = "نمایش گوشی";
                accent = Success;
                soft = SuccessSoft;
                _primaryAction = () => MirrorDeviceAsync(snapshot.Device!);
                detail = snapshot.Mode == ConnectionMode.Usb
                    ? "گوشی از طریق USB شناسایی شد."
                    : "گوشی از طریق Wi‑Fi شناسایی شد.";
                break;

            case SmartStateKind.NeedsAuthorization:
                title = snapshot.Mode == ConnectionMode.Usb
                    ? "گوشی با USB شناسایی شد"
                    : "گوشی روی Wi‑Fi شناسایی شد";
                message = snapshot.Mode == ConnectionMode.Usb
                    ? "روی گوشی پیام «Allow USB debugging» را تأیید کن."
                    : "اجازه اتصال را روی گوشی تأیید کن و Wireless debugging را روشن نگه دار.";
                badge = "منتظر تأیید گوشی";
                primary = "بررسی مجدد";
                accent = Warning;
                soft = WarningSoft;
                _primaryAction = CheckSelectedModeAsync;
                showHelp = true;
                _currentGuide = snapshot.Mode == ConnectionMode.Usb ? GuideKind.UsbDebugging : GuideKind.WifiDebugging;
                helpText = snapshot.Mode == ConnectionMode.Usb
                    ? "راهنمای USB debugging"
                    : "راهنمای Wireless debugging";
                break;

            case SmartStateKind.NeedsUsbDebugging:
                title = "گوشی با USB شناسایی شد";
                message = "برای ادامه، USB debugging را روی گوشی روشن کن.";
                badge = "USB شناسایی شد";
                primary = "بررسی مجدد";
                accent = Warning;
                soft = WarningSoft;
                _primaryAction = CheckSelectedModeAsync;
                showHelp = true;
                helpText = "راهنمای روشن کردن USB debugging";
                _currentGuide = GuideKind.UsbDebugging;
                detail = DeviceDetail(snapshot.Usb);
                break;

            case SmartStateKind.NeedsWifiPairing:
                title = "گوشی روی Wi‑Fi پیدا شد";
                message = "برای اولین اتصال، کد Pairing شش‌رقمی را از صفحه Wireless debugging وارد کن.";
                badge = "Wi‑Fi شناسایی شد";
                primary = "وارد کردن کد Pairing";
                accent = Warning;
                soft = WarningSoft;
                _primaryAction = () => PairWifiAsync(snapshot.Service!);
                showHelp = true;
                helpText = "کد Pairing را از کجا پیدا کنم؟";
                _currentGuide = GuideKind.WifiDebugging;
                detail = snapshot.Service is null ? string.Empty : $"{snapshot.Service.Ip}:{snapshot.Service.Port}";
                break;

            case SmartStateKind.NotFound when snapshot.Mode == ConnectionMode.Usb:
                title = "گوشی از مسیر USB پیدا نشد";
                message = "اتصال کابل را بررسی کن. اگر گوشی فقط شارژ می‌شود، یک کابل داده یا پورت دیگر امتحان کن.";
                badge = "USB پیدا نشد";
                primary = "بررسی مجدد";
                accent = Warning;
                soft = WarningSoft;
                _primaryAction = CheckSelectedModeAsync;
                showHelp = true;
                helpText = "راهنمای اتصال با کابل";
                _currentGuide = GuideKind.UsbConnect;
                break;

            case SmartStateKind.NotFound:
                title = "هنوز گوشی از طریق Wi‑Fi پیدا نشد";
                message = "Wireless debugging را روشن نگه دار و مطمئن شو گوشی و کامپیوتر روی یک شبکه Wi‑Fi هستند.";
                badge = "Wi‑Fi پیدا نشد";
                primary = "بررسی مجدد";
                accent = Warning;
                soft = WarningSoft;
                _primaryAction = CheckSelectedModeAsync;
                showHelp = true;
                helpText = "راهنمای اتصال Wi‑Fi";
                _currentGuide = GuideKind.WifiDebugging;
                break;

            case SmartStateKind.GuidedFix:
                title = snapshot.Mode == ConnectionMode.Usb
                    ? "گوشی با USB شناسایی شد"
                    : "گوشی روی Wi‑Fi شناسایی شد";
                message = snapshot.Mode == ConnectionMode.Usb
                    ? "اتصال شناسایی شده، اما یک مرحله هنوز کامل نشده است. راهنمای کوتاه را ببین و دوباره بررسی کن."
                    : "گوشی در مسیر Wi‑Fi دیده شده، اما اتصال کامل نشده است. راهنمای همان مسیر را ببین و دوباره بررسی کن.";
                badge = "نیاز به تکمیل اتصال";
                primary = "بررسی مجدد";
                accent = Warning;
                soft = WarningSoft;
                _primaryAction = CheckSelectedModeAsync;
                showHelp = true;
                helpText = "راهنمای رفع مشکل";
                _currentGuide = GuideKind.Troubleshoot;
                break;

            case SmartStateKind.Multiple:
                title = "چند گوشی آماده هستند";
                message = "گوشی موردنظرت را انتخاب کن؛ فقط دستگاه‌های همین مسیر نمایش داده می‌شوند.";
                badge = snapshot.Mode == ConnectionMode.Usb ? "چند دستگاه USB" : "چند دستگاه Wi‑Fi";
                primary = "انتخاب گوشی";
                _primaryAction = ChooseAndMirrorAsync;
                detail = $"{snapshot.Devices?.Count ?? 0} دستگاه آماده";
                break;

            case SmartStateKind.Working:
                title = string.IsNullOrWhiteSpace(snapshot.Detail)
                    ? "دارم اتصال را آماده می‌کنم…"
                    : snapshot.Detail!;
                message = "این مرحله خودکار انجام می‌شود؛ گوشی را وصل نگه دار.";
                badge = "در حال انجام";
                primary = "در حال آماده‌سازی…";
                primaryEnabled = false;
                accent = Accent;
                soft = AccentSoft;
                detail = snapshot.Usb is null ? string.Empty : DeviceDetail(snapshot.Usb);
                break;

            default:
                title = "بررسی اتصال کامل نشد";
                message = "دوباره تلاش کن. اگر مشکل ادامه داشت، راهنمای همین مسیر را باز کن.";
                badge = "نیاز به تلاش دوباره";
                primary = "دوباره تلاش کن";
                accent = Danger;
                soft = DangerSoft;
                _primaryAction = CheckSelectedModeAsync;
                showHelp = true;
                helpText = "راهنمای رفع مشکل";
                _currentGuide = GuideKind.Troubleshoot;
                break;
        }

        _badge.Text = badge;
        _badge.ForeColor = accent;
        _title.Text = title;
        _message.Text = message;
        _detail.Text = detail;
        _glyph.BackColor = soft;
        _glyph.Tag = accent;
        _glyph.Invalidate();

        _primary.Visible = showPrimary;
        _primary.Text = primary;
        _primary.BackColor = primaryEnabled ? Accent : Color.FromArgb(184, 198, 222);
        _primary.ForeColor = Color.White;
        _primary.Enabled = showPrimary && primaryEnabled && !_busy;

        _help.Visible = showHelp;
        _help.Text = helpText;
        _usbMode.Enabled = !_busy;
        _wifiMode.Enabled = !_busy;
        UpdateModeButtons();

        _footerStatus.Text = snapshot.Kind switch
        {
            SmartStateKind.Ready when snapshot.Mode == ConnectionMode.Usb => "●  USB آماده",
            SmartStateKind.Ready => "●  Wi‑Fi آماده",
            SmartStateKind.Working or SmartStateKind.Detecting => "●  در حال آماده‌سازی",
            _ => _mode == ConnectionMode.Usb ? "●  مسیر USB" : _mode == ConnectionMode.Wifi ? "●  مسیر Wi‑Fi" : "●  Smart Connect"
        };
        _footerStatus.ForeColor = accent;
    }

    private async Task RunPrimaryAsync()
    {
        var action = _primaryAction;
        if (action is null || _busy) return;

        try
        {
            _busy = true;
            _primary.Enabled = false;
            _usbMode.Enabled = false;
            _wifiMode.Enabled = false;
            await action();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            ApplySnapshot(new SmartSnapshot(
                SmartStateKind.Error,
                _mode,
                Detail: FriendlyError(ex.Message)));
        }
        finally
        {
            _busy = false;
            if (!IsDisposed)
            {
                _usbMode.Enabled = true;
                _wifiMode.Enabled = true;
                _primary.Enabled = _primary.Visible && _primaryAction is not null &&
                    _snapshot.Kind is not (SmartStateKind.Working or SmartStateKind.Detecting);
            }
        }
    }

    private async Task MirrorDeviceAsync(AndroidDevice device)
    {
        ApplySnapshot(new SmartSnapshot(
            SmartStateKind.Working,
            _mode,
            Device: device,
            Detail: "در حال باز کردن تصویر گوشی…"));
        var runtime = Runtime();
        SaveLastDevice(device);
        await AdbClient.MirrorAsync(runtime, device.Serial, _settings.Scrcpy, _lifetime.Token);
        await CheckSelectedModeAsync();
    }

    private async Task ChooseAndMirrorAsync()
    {
        var devices = _snapshot.Devices ?? Array.Empty<AndroidDevice>();
        if (devices.Count == 0)
        {
            await CheckSelectedModeAsync();
            return;
        }

        AndroidDevice? selected = ShowDevicePicker(devices);
        if (selected is not null)
            await MirrorDeviceAsync(selected);
    }

    private AndroidDevice? ShowDevicePicker(IReadOnlyList<AndroidDevice> devices)
    {
        using var dialog = NewDialog("انتخاب گوشی", new Size(560, 230));
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 3,
            ColumnCount = 1,
            Padding = new Padding(24),
            BackColor = Canvas,
            RightToLeft = RightToLeft.Yes
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "کدام گوشی را می‌خواهی نمایش بدهم؟",
            ForeColor = Ink,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight
        }, 0, 0);

        var combo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            RightToLeft = RightToLeft.No,
            Font = new Font("Segoe UI", 10.5f),
            FlatStyle = FlatStyle.Flat
        };
        foreach (var device in devices)
            combo.Items.Add($"{CleanModel(device.Model)}  —  {device.Link}");
        combo.SelectedIndex = 0;
        root.Controls.Add(combo, 0, 1);

        var ok = MakePrimaryButton("نمایش این گوشی");
        ok.DialogResult = DialogResult.OK;
        var host = CenterButton(ok, 250);
        root.Controls.Add(host, 0, 2);
        dialog.Controls.Add(root);
        dialog.AcceptButton = ok;

        return dialog.ShowDialog(this) == DialogResult.OK ? devices[combo.SelectedIndex] : null;
    }

    private string? ShowPairCodeDialog(AdbMdnsService service)
    {
        using var dialog = NewDialog("Pairing با گوشی", new Size(620, 330));
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 5,
            ColumnCount = 1,
            Padding = new Padding(26),
            BackColor = Canvas,
            RightToLeft = RightToLeft.Yes
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        root.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "کد Pairing را وارد کن",
            ForeColor = Ink,
            Font = new Font("Segoe UI", 16f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight
        }, 0, 0);
        root.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "روی گوشی: Wireless debugging → Pair device with pairing code",
            ForeColor = Muted,
            TextAlign = ContentAlignment.MiddleRight,
            RightToLeft = RightToLeft.Yes
        }, 0, 1);

        var code = new TextBox
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 18f, FontStyle.Bold),
            TextAlign = HorizontalAlignment.Center,
            MaxLength = 6,
            RightToLeft = RightToLeft.No,
            Margin = new Padding(70, 8, 70, 8)
        };
        root.Controls.Add(code, 0, 2);

        var error = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Danger,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 8.8f),
            RightToLeft = RightToLeft.Yes
        };
        root.Controls.Add(error, 0, 3);

        var ok = MakePrimaryButton("جفت‌سازی");
        ok.Click += (_, _) =>
        {
            if (!Regex.IsMatch(code.Text.Trim(), @"^\d{6}$"))
            {
                error.Text = "کد Pairing باید دقیقاً ۶ رقم باشد.";
                return;
            }
            dialog.DialogResult = DialogResult.OK;
        };
        root.Controls.Add(CenterButton(ok, 250), 0, 4);
        dialog.Controls.Add(root);
        dialog.AcceptButton = ok;

        string? value = dialog.ShowDialog(this) == DialogResult.OK ? code.Text.Trim() : null;
        code.Clear();
        return value;
    }

    private void ShowGuide(GuideKind kind)
    {
        string title;
        string summary;
        string[] steps;

        switch (kind)
        {
            case GuideKind.UsbDebugging:
                title = "روشن کردن USB debugging";
                summary = "این تنظیم فقط یک بار روی گوشی لازم است.";
                steps = new[]
                {
                    "Settings گوشی را باز کن و وارد Developer options شو.",
                    "اگر Developer options را نمی‌بینی، در About phone چند بار روی Build number بزن تا فعال شود.",
                    "USB debugging را روشن کن و پیام تأیید را قبول کن."
                };
                break;

            case GuideKind.WifiDebugging:
                title = "اتصال با Wi‑Fi";
                summary = "Wireless debugging باید روشن باشد تا برنامه بتواند گوشی را روی شبکه پیدا کند.";
                steps = new[]
                {
                    "گوشی و کامپیوتر را به یک شبکه Wi‑Fi وصل کن.",
                    "در Developer options گوشی، Wireless debugging را روشن کن.",
                    "برای اولین اتصال، Pair device with pairing code را باز نگه دار تا MobileConnector گوشی را پیدا کند."
                };
                break;

            case GuideKind.Troubleshoot:
                if (_mode == ConnectionMode.Wifi)
                {
                    title = "رفع مشکل Wi‑Fi";
                    summary = "فقط موارد مربوط به اتصال بی‌سیم را بررسی کن.";
                    steps = new[]
                    {
                        "Wireless debugging را خاموش و دوباره روشن کن.",
                        "مطمئن شو گوشی و کامپیوتر روی یک شبکه Wi‑Fi هستند و VPN مسیر شبکه را عوض نکرده است.",
                        "اگر قبلاً Pairing انجام نشده، Pair device with pairing code را باز کن و دوباره بررسی کن."
                    };
                }
                else
                {
                    title = "رفع مشکل USB";
                    summary = "گوشی دیده شده، اما اتصال Android هنوز کامل نشده است.";
                    steps = new[]
                    {
                        "قفل گوشی را باز نگه دار و پیام Allow USB debugging را تأیید کن.",
                        "کابل را یک بار جدا و دوباره وصل کن؛ اگر لازم شد یک کابل داده یا پورت دیگر امتحان کن.",
                        "USB debugging را روشن نگه دار. اگر درایور پشتیبانی‌شده باشد، MobileConnector خودش تعمیرش می‌کند."
                    };
                }
                break;

            default:
                title = "اتصال با کابل";
                summary = "برای اینکه ویندوز گوشی را ببیند، کابل باید انتقال داده را پشتیبانی کند.";
                steps = new[]
                {
                    "گوشی را روشن و قفل آن را باز نگه دار.",
                    "از کابل داده استفاده کن؛ بعضی کابل‌ها فقط برای شارژ هستند.",
                    "اگر گوشی پیدا نشد، یک پورت USB یا کابل دیگر امتحان کن."
                };
                break;
        }

        using var dialog = NewDialog(title, new Size(720, 500));
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(28, 24, 28, 24),
            Margin = Padding.Empty,
            BackColor = Canvas,
            RightToLeft = RightToLeft.Yes
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));

        root.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = title,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 17f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight
        }, 0, 0);
        root.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = summary,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 10f),
            TextAlign = ContentAlignment.TopRight
        }, 0, 1);

        var stepStack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = new Padding(0, 4, 0, 4),
            BackColor = Canvas
        };
        for (int i = 0; i < 3; i++)
            stepStack.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333f));
        for (int i = 0; i < steps.Length; i++)
            stepStack.Controls.Add(BuildStepCard(i + 1, steps[i]), 0, i);
        root.Controls.Add(stepStack, 0, 2);

        var close = MakePrimaryButton("متوجه شدم");
        close.DialogResult = DialogResult.OK;
        root.Controls.Add(CenterButton(close, 250), 0, 3);
        dialog.Controls.Add(root);
        dialog.AcceptButton = close;
        dialog.ShowDialog(this);
    }

    private Control BuildStepCard(int number, string text)
    {
        var panel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Surface,
            Margin = new Padding(0, 5, 0, 5),
            Padding = new Padding(16, 10, 16, 10)
        };
        RoundControl(panel, 14);
        panel.Paint += (_, e) => DrawRoundedBorder(e.Graphics, panel.ClientRectangle, 14, Border);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.Yes
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var numberLabel = new Label
        {
            Dock = DockStyle.Fill,
            Text = number.ToString(),
            ForeColor = Accent,
            BackColor = AccentSoft,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Margin = new Padding(6)
        };
        RoundControl(numberLabel, 18);
        grid.Controls.Add(numberLabel, 0, 0);
        grid.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = text,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 10f),
            TextAlign = ContentAlignment.MiddleRight,
            RightToLeft = RightToLeft.Yes,
            AutoEllipsis = true,
            Padding = new Padding(8, 0, 8, 0)
        }, 1, 0);
        panel.Controls.Add(grid);
        return panel;
    }

    private void OpenAdvancedMode()
    {
        using var advanced = new MainForm
        {
            Text = "MobileConnector — حالت پیشرفته"
        };
        advanced.ShowDialog(this);
        _settings = AppSettingsStore.Load();
    }

    private ToolRuntime Runtime()
    {
        if (_runtime is not null) return _runtime;
        _runtime = ToolRuntime.GetOrAsk(this)
            ?? throw new InvalidOperationException("ابزار اتصال آماده نشد.");
        return _runtime;
    }

    private void SaveLastDevice(AndroidDevice device)
    {
        try
        {
            _settings.LastDevice = new LastDeviceSettings
            {
                Serial = device.Serial,
                Model = CleanModel(device.Model),
                Link = device.Link,
                Endpoint = device.Link.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase) ? device.Serial : null,
                LastConnectedUtc = DateTimeOffset.UtcNow
            };
            AppSettingsStore.Save(_settings);
        }
        catch { }
    }

    private void UpdateModeButtons()
    {
        StyleModeButton(_usbMode, _mode == ConnectionMode.Usb);
        StyleModeButton(_wifiMode, _mode == ConnectionMode.Wifi);
    }

    private static void StyleModeButton(Button button, bool selected)
    {
        button.BackColor = selected ? AccentSoft : Surface;
        button.ForeColor = selected ? Accent : Ink;
        button.FlatAppearance.BorderColor = selected ? Accent : Border;
        button.FlatAppearance.BorderSize = selected ? 2 : 1;
    }

    private static Button MakeModeButton(string text)
    {
        var button = new Button
        {
            Text = text,
            Height = 48,
            BackColor = Surface,
            ForeColor = Ink,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            RightToLeft = RightToLeft.Yes
        };
        button.FlatAppearance.BorderColor = Border;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.MouseOverBackColor = AccentSoft;
        RoundControl(button, 12);
        return button;
    }

    private static Button MakePrimaryButton(string text)
    {
        var button = new Button
        {
            Text = text,
            Height = 52,
            BackColor = Accent,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            RightToLeft = RightToLeft.Yes,
            Margin = Padding.Empty
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = AccentHover;
        button.FlatAppearance.MouseDownBackColor = AccentHover;
        RoundControl(button, 12);
        return button;
    }

    private static Control CenterButton(Button button, int width)
    {
        var host = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(0, 7, 0, 7)
        };
        host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        host.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
        host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        button.Dock = DockStyle.Fill;
        host.Controls.Add(button, 1, 0);
        return host;
    }

    private Form NewDialog(string title, Size size)
    {
        var dialog = new Form
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = size,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            BackColor = Canvas,
            Font = new Font("Segoe UI", 10f),
            RightToLeft = RightToLeft.Yes,
            RightToLeftLayout = false
        };
        try { dialog.Icon = Icon; } catch { }
        return dialog;
    }

    private void PaintConnectionGlyph(Graphics g, Rectangle rect)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color color = _glyph.Tag is Color c ? c : Accent;
        using var pen = new Pen(color, 2.4f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        float w = 23;
        float h = 39;
        float x = rect.Left + (rect.Width - w) / 2f;
        float y = rect.Top + 11;
        using var phone = RoundedPath(new RectangleF(x, y, w, h), 5);
        g.DrawPath(pen, phone);
        g.DrawLine(pen, x + 7, y + 6, x + 16, y + 6);

        if (_mode == ConnectionMode.Wifi)
        {
            float cx = rect.Right - 16;
            float cy = rect.Bottom - 15;
            g.DrawArc(pen, cx - 15, cy - 15, 30, 30, 215, 110);
            g.DrawArc(pen, cx - 9, cy - 9, 18, 18, 215, 110);
            using var brush = new SolidBrush(color);
            g.FillEllipse(brush, cx - 2, cy - 2, 4, 4);
        }
        else if (_mode == ConnectionMode.Usb)
        {
            float cx = x + w / 2f;
            float bottom = y + h;
            g.DrawLine(pen, cx, bottom, cx, bottom + 9);
            g.DrawLine(pen, cx - 5, bottom + 9, cx + 5, bottom + 9);
        }
    }

    private static string DeviceDetail(UsbPhone? phone)
    {
        if (phone is null) return string.Empty;
        string name = !string.IsNullOrWhiteSpace(phone.DisplayName) ? phone.DisplayName : phone.Vendor ?? "Android";
        return string.IsNullOrWhiteSpace(phone.Vendor) ? name : $"{name}  •  {phone.Vendor}";
    }

    private static string CleanModel(string? model)
    {
        string value = (model ?? string.Empty).Trim().Replace('_', ' ');
        return string.IsNullOrWhiteSpace(value) || value == "—" ? "Android" : value;
    }

    private static string FriendlyError(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "اتصال کامل نشد.";
        string value = text.Replace("\r", " ").Replace("\n", " ").Trim();
        if (value.Length > 170) value = value[..170] + "…";
        return value;
    }

    private static string DisplayVersion()
    {
        Version? version = Assembly.GetExecutingAssembly().GetName().Version;
        if (version is null) return "4.8.4";
        return $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
    }

    private static void RoundControl(Control control, int radius)
    {
        void Apply()
        {
            if (control.Width <= 0 || control.Height <= 0) return;
            using var path = RoundedPath(new RectangleF(0, 0, control.Width, control.Height), radius);
            control.Region?.Dispose();
            control.Region = new Region(path);
        }
        control.SizeChanged += (_, _) => Apply();
        control.HandleCreated += (_, _) => Apply();
        Apply();
    }

    private static GraphicsPath RoundedPath(RectangleF rect, float radius)
    {
        float diameter = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        var path = new GraphicsPath();
        path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void DrawRoundedBorder(Graphics g, Rectangle rect, int radius, Color color)
    {
        if (rect.Width < 2 || rect.Height < 2) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 1f);
        using var path = RoundedPath(new RectangleF(0.5f, 0.5f, rect.Width - 1f, rect.Height - 1f), radius);
        g.DrawPath(pen, path);
    }
}