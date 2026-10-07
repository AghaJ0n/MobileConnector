using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MRR.MobileConnector.Services;

namespace MRR.MobileConnector;

internal sealed class SmartConnectVisualForm : Form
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

    private enum ConnectionMode { None, Usb, Wifi }
    private enum SmartStateKind
    {
        ChooseMode, AwaitUser, Detecting, Ready, NeedsAuthorization, NeedsUsbDebugging,
        NeedsWifiPairing, NotFound, GuidedFix, Multiple, Working, Error
    }
    private enum GuideKind { None, Usb, Wifi, Troubleshoot }
    private enum GuideVisual
    {
        UsbCable, UnlockPhone, AboutPhone, BuildNumber, UsbDebugging,
        WifiNetwork, WirelessDebugging, PairingCode, Reconnect
    }

    private sealed record SmartSnapshot(
        SmartStateKind Kind,
        ConnectionMode Mode,
        AndroidDevice? Device = null,
        UsbPhone? Usb = null,
        IReadOnlyList<AndroidDevice>? Devices = null,
        AdbMdnsService? Service = null,
        string? Detail = null);

    private sealed record GuideStep(string Text, string Hint, GuideVisual Visual);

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

    public SmartConnectVisualForm()
    {
        Text = $"MobileConnector {DisplayVersion()} — Smart Connect";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(880, 640);
        Size = new Size(1020, 710);
        BackColor = Canvas;
        Font = new Font("Segoe UI", 10f);
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ShowIcon = true;
        ShowInTaskbar = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        BuildUi();
        ApplySnapshot(_snapshot);
        FormClosing += (_, _) => _lifetime.Cancel();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty,
            Padding = Padding.Empty, BackColor = Canvas, RightToLeft = RightToLeft.No
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        Controls.Add(root);

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(18, 37, 63), Padding = new Padding(28, 0, 28, 0) };
        var headerGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, RightToLeft = RightToLeft.No };
        headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        headerGrid.Controls.Add(new Label
        {
            Dock = DockStyle.Fill, Text = "MOBILE CONNECTOR", ForeColor = Color.White,
            Font = new Font("Segoe UI", 17.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        headerGrid.Controls.Add(new Label
        {
            Dock = DockStyle.Fill, Text = "روش اتصال را انتخاب کن؛ فقط همان مسیر را قدم‌به‌قدم جلو می‌بریم",
            ForeColor = Color.FromArgb(202, 214, 233), Font = new Font("Segoe UI", 9.7f),
            TextAlign = ContentAlignment.MiddleRight, RightToLeft = RightToLeft.Yes
        }, 1, 0);
        header.Controls.Add(headerGrid);
        root.Controls.Add(header, 0, 0);

        var stage = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3, BackColor = Canvas,
            Margin = Padding.Empty, Padding = new Padding(18, 14, 18, 12), RightToLeft = RightToLeft.No
        };
        stage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12));
        stage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 76));
        stage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12));
        stage.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        stage.RowStyles.Add(new RowStyle(SizeType.Absolute, 490));
        stage.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        root.Controls.Add(stage, 0, 1);

        var card = new Panel { Dock = DockStyle.Fill, BackColor = Surface, Padding = new Padding(38, 22, 38, 20), Margin = Padding.Empty };
        RoundControl(card, 20);
        card.Paint += (_, e) => DrawRoundedBorder(e.Graphics, card.ClientRectangle, 20, Border);
        stage.Controls.Add(card, 1, 1);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Margin = Padding.Empty,
            BackColor = Surface, RightToLeft = RightToLeft.Yes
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

        _badge = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 9f, FontStyle.Bold), RightToLeft = RightToLeft.Yes };
        content.Controls.Add(_badge, 0, 0);

        var glyphHost = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        glyphHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        glyphHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        glyphHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _glyph = new Panel { Dock = DockStyle.Fill, Margin = new Padding(4), BackColor = AccentSoft };
        RoundControl(_glyph, 32);
        _glyph.Paint += (_, e) => PaintConnectionGlyph(e.Graphics, _glyph.ClientRectangle);
        glyphHost.Controls.Add(_glyph, 1, 0);
        content.Controls.Add(glyphHost, 0, 1);

        _title = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Ink, Font = new Font("Segoe UI", 16.5f, FontStyle.Bold), RightToLeft = RightToLeft.Yes, AutoEllipsis = true };
        content.Controls.Add(_title, 0, 2);
        _message = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopCenter, ForeColor = Muted, Font = new Font("Segoe UI", 10f), RightToLeft = RightToLeft.Yes, Padding = new Padding(18, 4, 18, 0) };
        content.Controls.Add(_message, 0, 3);

        var modeHost = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty, Padding = new Padding(0, 4, 0, 4), RightToLeft = RightToLeft.No };
        modeHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        modeHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
        modeHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
        modeHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _usbMode = MakeModeButton("USB / کابل");
        _wifiMode = MakeModeButton("Wi‑Fi");
        _usbMode.Dock = _wifiMode.Dock = DockStyle.Fill;
        _usbMode.Margin = _wifiMode.Margin = new Padding(5, 0, 5, 0);
        _usbMode.Click += (_, _) => SelectMode(ConnectionMode.Usb);
        _wifiMode.Click += (_, _) => SelectMode(ConnectionMode.Wifi);
        modeHost.Controls.Add(_usbMode, 1, 0);
        modeHost.Controls.Add(_wifiMode, 2, 0);
        content.Controls.Add(modeHost, 0, 4);

        var primaryHost = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, Padding = new Padding(0, 7, 0, 7) };
        primaryHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        primaryHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 310));
        primaryHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _primary = MakePrimaryButton("ادامه");
        _primary.Dock = DockStyle.Fill;
        _primary.Click += async (_, _) => await RunPrimaryAsync();
        primaryHost.Controls.Add(_primary, 1, 0);
        content.Controls.Add(primaryHost, 0, 5);

        _help = new LinkLabel
        {
            Dock = DockStyle.Fill, Text = "راهنمای این مرحله", TextAlign = ContentAlignment.MiddleCenter,
            LinkColor = Accent, ActiveLinkColor = AccentHover, VisitedLinkColor = Accent,
            LinkBehavior = LinkBehavior.NeverUnderline, Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes, Cursor = Cursors.Hand
        };
        _help.LinkClicked += (_, _) => { if (_currentGuide != GuideKind.None) ShowGuide(_currentGuide); };
        content.Controls.Add(_help, 0, 6);

        _detail = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.FromArgb(137, 149, 166), Font = new Font("Segoe UI", 8.7f), RightToLeft = RightToLeft.Yes, AutoEllipsis = true, Padding = new Padding(14, 0, 14, 0) };
        content.Controls.Add(_detail, 0, 7);

        var footer = new Panel { Dock = DockStyle.Fill, BackColor = Surface, Padding = new Padding(22, 0, 22, 0) };
        var footerGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, RightToLeft = RightToLeft.No };
        footerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        footerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        footerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        footerGrid.Controls.Add(new Label { Dock = DockStyle.Fill, Text = $"MobileConnector  •  v{DisplayVersion()}", ForeColor = Color.FromArgb(145, 155, 170), Font = new Font("Segoe UI", 8.6f), TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        _footerStatus = new Label { Dock = DockStyle.Fill, Text = "●  Smart Connect", ForeColor = Accent, Font = new Font("Segoe UI", 8.8f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter, RightToLeft = RightToLeft.Yes };
        footerGrid.Controls.Add(_footerStatus, 1, 0);
        var advanced = new LinkLabel { Dock = DockStyle.Fill, Text = "حالت پیشرفته  ›", TextAlign = ContentAlignment.MiddleRight, LinkColor = Accent, ActiveLinkColor = AccentHover, VisitedLinkColor = Accent, LinkBehavior = LinkBehavior.NeverUnderline, Font = new Font("Segoe UI", 8.8f, FontStyle.Bold), RightToLeft = RightToLeft.Yes, Cursor = Cursors.Hand };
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
        if (_mode == ConnectionMode.Usb) await CheckUsbAsync(true); else await CheckWifiAsync();
    }

    private async Task CheckUsbAsync(bool allowAdbRepair)
    {
        var runtime = Runtime();
        var devices = (await AdbClient.DevicesAsync(runtime, _lifetime.Token))
            .Where(d => !d.Link.Equals("Emulator", StringComparison.OrdinalIgnoreCase) && d.Link.Equals("USB", StringComparison.OrdinalIgnoreCase)).ToList();

        var ready = devices.Where(d => d.State == "device").ToList();
        if (ready.Count > 1) { ApplySnapshot(new SmartSnapshot(SmartStateKind.Multiple, ConnectionMode.Usb, Devices: ready)); return; }
        if (ready.Count == 1) { ApplySnapshot(new SmartSnapshot(SmartStateKind.Ready, ConnectionMode.Usb, Device: ready[0])); return; }

        var unauthorized = devices.FirstOrDefault(d => d.State == "unauthorized");
        if (unauthorized is not null) { ApplySnapshot(new SmartSnapshot(SmartStateKind.NeedsAuthorization, ConnectionMode.Usb, Device: unauthorized)); return; }

        var offline = devices.FirstOrDefault(d => d.State is "offline" or "no permissions");
        if (offline is not null && allowAdbRepair && !_adbRepairAttempted)
        {
            _adbRepairAttempted = true;
            ApplySnapshot(new SmartSnapshot(SmartStateKind.Working, ConnectionMode.Usb, Device: offline, Detail: "دارم سرویس اتصال Android را خودکار بازسازی می‌کنم…"));
            await AdbClient.CommandAsync(runtime, _lifetime.Token, "kill-server");
            await Task.Delay(450, _lifetime.Token);
            await AdbClient.CommandAsync(runtime, _lifetime.Token, "start-server");
            await Task.Delay(850, _lifetime.Token);
            await CheckUsbAsync(false);
            return;
        }
        if (offline is not null) { ApplySnapshot(new SmartSnapshot(SmartStateKind.GuidedFix, ConnectionMode.Usb, Device: offline, Detail: "گوشی با USB دیده می‌شود، اما ارتباط ADB هنوز پایدار نیست.")); return; }

        var phones = await _driverBank.ScanAsync(_lifetime.Token);
        var driverProblem = phones.FirstOrDefault(p => p.Health == DriverHealth.NeedsDriver);
        if (driverProblem is not null)
        {
            if (driverProblem.AutoInstall && driverProblem.DirectDownload is not null && _autoRepairAttempted.Add(driverProblem.InstanceId))
            {
                ApplySnapshot(new SmartSnapshot(SmartStateKind.Working, ConnectionMode.Usb, Usb: driverProblem, Detail: "گوشی با USB شناسایی شد؛ دارم درایور اتصال را خودکار آماده می‌کنم…"));
                try
                {
                    await _driverBank.InstallOfficialDownloadAsync(driverProblem, _lifetime.Token);
                    await Task.Delay(1200, _lifetime.Token);
                    await CheckUsbAsync(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    ApplySnapshot(new SmartSnapshot(SmartStateKind.GuidedFix, ConnectionMode.Usb, Usb: driverProblem, Detail: FriendlyError(ex.Message)));
                }
                return;
            }
            ApplySnapshot(new SmartSnapshot(SmartStateKind.GuidedFix, ConnectionMode.Usb, Usb: driverProblem, Detail: "ویندوز گوشی را می‌بیند، اما اتصال Android هنوز کامل نشده است."));
            return;
        }

        var usbDebug = phones.FirstOrDefault(p => p.Health is DriverHealth.UsbDebuggingNeeded or DriverHealth.Ready);
        if (usbDebug is not null) { ApplySnapshot(new SmartSnapshot(SmartStateKind.NeedsUsbDebugging, ConnectionMode.Usb, Usb: usbDebug)); return; }
        var anyPhone = phones.FirstOrDefault();
        if (anyPhone is not null) { ApplySnapshot(new SmartSnapshot(SmartStateKind.GuidedFix, ConnectionMode.Usb, Usb: anyPhone, Detail: "گوشی با USB شناسایی شد، اما اتصال Android هنوز آماده نیست.")); return; }
        ApplySnapshot(new SmartSnapshot(SmartStateKind.NotFound, ConnectionMode.Usb));
    }

    private async Task CheckWifiAsync()
    {
        var runtime = Runtime();
        var devices = (await AdbClient.DevicesAsync(runtime, _lifetime.Token))
            .Where(d => !d.Link.Equals("Emulator", StringComparison.OrdinalIgnoreCase) && d.Link.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase)).ToList();
        var ready = devices.Where(d => d.State == "device").ToList();
        if (ready.Count > 1) { ApplySnapshot(new SmartSnapshot(SmartStateKind.Multiple, ConnectionMode.Wifi, Devices: ready)); return; }
        if (ready.Count == 1) { ApplySnapshot(new SmartSnapshot(SmartStateKind.Ready, ConnectionMode.Wifi, Device: ready[0])); return; }

        var services = await AdbClient.MdnsServicesAsync(runtime, _lifetime.Token);
        var connect = services.FirstOrDefault(s => s.ServiceType == "connect");
        if (connect is not null)
        {
            ApplySnapshot(new SmartSnapshot(SmartStateKind.Working, ConnectionMode.Wifi, Service: connect, Detail: "گوشی روی Wi‑Fi پیدا شد؛ دارم اتصال را کامل می‌کنم…"));
            var result = await AdbClient.ConnectAsync(runtime, connect.Endpoint, _lifetime.Token);
            if (!result.Ok || result.Output.Contains("failed", StringComparison.OrdinalIgnoreCase)) { ApplySnapshot(new SmartSnapshot(SmartStateKind.GuidedFix, ConnectionMode.Wifi, Service: connect, Detail: "گوشی روی Wi‑Fi پیدا شد، اما اتصال کامل نشد.")); return; }
            await Task.Delay(700, _lifetime.Token);
            var connected = (await AdbClient.DevicesAsync(runtime, _lifetime.Token)).Where(d => d.Link.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase) && d.State == "device").ToList();
            if (connected.Count == 1) { ApplySnapshot(new SmartSnapshot(SmartStateKind.Ready, ConnectionMode.Wifi, Device: connected[0])); return; }
            if (connected.Count > 1) { ApplySnapshot(new SmartSnapshot(SmartStateKind.Multiple, ConnectionMode.Wifi, Devices: connected)); return; }
            ApplySnapshot(new SmartSnapshot(SmartStateKind.GuidedFix, ConnectionMode.Wifi, Service: connect, Detail: "گوشی روی Wi‑Fi دیده شد، اما هنوز برای نمایش آماده نشده است."));
            return;
        }

        var pairing = services.FirstOrDefault(s => s.ServiceType == "pairing");
        if (pairing is not null) { ApplySnapshot(new SmartSnapshot(SmartStateKind.NeedsWifiPairing, ConnectionMode.Wifi, Service: pairing)); return; }
        ApplySnapshot(new SmartSnapshot(SmartStateKind.NotFound, ConnectionMode.Wifi));
    }

    private async Task PairWifiAsync(AdbMdnsService service)
    {
        string? code = ShowPairCodeDialog(service);
        if (code is null) return;
        var runtime = Runtime();
        ApplySnapshot(new SmartSnapshot(SmartStateKind.Working, ConnectionMode.Wifi, Service: service, Detail: "دارم گوشی را با Wi‑Fi جفت می‌کنم…"));
        var pairResult = await AdbClient.PairAsync(runtime, service.Endpoint, code, _lifetime.Token);
        if (!pairResult.Ok || !pairResult.Output.Contains("success", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Pairing کامل نشد. یک کد جدید از Wireless debugging بگیر و دوباره امتحان کن.");
        string? endpoint = await WaitForWifiConnectEndpointAsync(runtime, service.Ip, TimeSpan.FromSeconds(10));
        if (endpoint is null) { ApplySnapshot(new SmartSnapshot(SmartStateKind.GuidedFix, ConnectionMode.Wifi, Detail: "Pairing انجام شد، اما پورت اتصال Wi‑Fi هنوز پیدا نشده است.")); return; }
        var connectResult = await AdbClient.ConnectAsync(runtime, endpoint, _lifetime.Token);
        if (!connectResult.Ok || connectResult.Output.Contains("failed", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Pairing انجام شد، اما اتصال Wi‑Fi کامل نشد.");
        await Task.Delay(700, _lifetime.Token);
        await CheckWifiAsync();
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

    private void ApplySnapshot(SmartSnapshot snapshot)
    {
        _snapshot = snapshot;
        if (snapshot.Mode != ConnectionMode.None) _mode = snapshot.Mode;
        _primaryAction = null;
        _currentGuide = GuideKind.None;
        string title, message, badge, primary = string.Empty, detail = snapshot.Detail ?? string.Empty;
        Color accent = Accent, soft = AccentSoft;
        bool showPrimary = true, primaryEnabled = true, showHelp = false;
        string helpText = "راهنمای این مرحله";

        switch (snapshot.Kind)
        {
            case SmartStateKind.ChooseMode:
                title = "چطور می‌خواهی گوشی را وصل کنی؟"; message = "یکی از دو مسیر را انتخاب کن تا فقط راهنمای همان روش را ببینی."; badge = "انتخاب روش اتصال"; showPrimary = false; detail = "USB / کابل یا Wi‑Fi"; break;
            case SmartStateKind.AwaitUser when snapshot.Mode == ConnectionMode.Usb:
                title = "اتصال با کابل"; message = "گوشی را با کابل دیتا وصل کن. اگر آماده‌ای، دکمه زیر را بزن."; badge = "مسیر USB"; primary = "گوشی را وصل کردم"; _primaryAction = CheckSelectedModeAsync; showHelp = true; helpText = "راهنمای تصویری اتصال با کابل"; _currentGuide = GuideKind.Usb; break;
            case SmartStateKind.AwaitUser:
                title = "اتصال با Wi‑Fi"; message = "برای اتصال بی‌سیم، Wireless debugging باید روی گوشی روشن باشد."; badge = "مسیر Wi‑Fi"; primary = "Wireless debugging روشن است"; _primaryAction = CheckSelectedModeAsync; showHelp = true; helpText = "راهنمای تصویری اتصال Wi‑Fi"; _currentGuide = GuideKind.Wifi; break;
            case SmartStateKind.Detecting:
                title = snapshot.Mode == ConnectionMode.Usb ? "در حال بررسی USB…" : "در حال بررسی Wi‑Fi…"; message = "چند لحظه صبر کن؛ فقط مسیر انتخاب‌شده را بررسی می‌کنم."; badge = "در حال بررسی"; primary = "در حال بررسی…"; primaryEnabled = false; break;
            case SmartStateKind.Ready:
                title = $"{CleanModel(snapshot.Device?.Model)} آماده است"; message = snapshot.Mode == ConnectionMode.Usb ? "اتصال USB آماده است." : "اتصال Wi‑Fi آماده است."; badge = snapshot.Mode == ConnectionMode.Usb ? "USB • آماده" : "Wi‑Fi • آماده"; primary = snapshot.Mode == ConnectionMode.Usb ? "نمایش گوشی با کابل" : "نمایش گوشی با Wi‑Fi"; accent = Success; soft = SuccessSoft; _primaryAction = () => MirrorDeviceAsync(snapshot.Device!); break;
            case SmartStateKind.NeedsAuthorization:
                title = "یک تأیید روی گوشی لازم است"; message = "قفل گوشی را باز کن و پیام Allow USB debugging را تأیید کن."; badge = "منتظر تأیید"; primary = "بررسی مجدد"; accent = Warning; soft = WarningSoft; _primaryAction = CheckSelectedModeAsync; showHelp = true; helpText = "راهنمای تصویری USB debugging"; _currentGuide = GuideKind.Usb; break;
            case SmartStateKind.NeedsUsbDebugging:
                title = "گوشی با USB شناسایی شد"; message = "برای ادامه، USB debugging را روی گوشی روشن کن."; badge = "USB شناسایی شد"; primary = "بررسی مجدد"; accent = Warning; soft = WarningSoft; _primaryAction = CheckSelectedModeAsync; showHelp = true; helpText = "راهنمای تصویری روشن کردن USB debugging"; _currentGuide = GuideKind.Usb; detail = DeviceDetail(snapshot.Usb); break;
            case SmartStateKind.NeedsWifiPairing:
                title = "گوشی روی Wi‑Fi پیدا شد"; message = "برای اولین اتصال، کد Pairing شش‌رقمی را وارد کن."; badge = "Wi‑Fi شناسایی شد"; primary = "وارد کردن کد Pairing"; accent = Warning; soft = WarningSoft; _primaryAction = () => PairWifiAsync(snapshot.Service!); showHelp = true; helpText = "راهنمای تصویری Pairing"; _currentGuide = GuideKind.Wifi; break;
            case SmartStateKind.NotFound when snapshot.Mode == ConnectionMode.Usb:
                title = "گوشی از مسیر USB پیدا نشد"; message = "کابل را بررسی کن؛ راهنمای تصویری تمام مراحل USB را نشان می‌دهد."; badge = "USB پیدا نشد"; primary = "بررسی مجدد"; accent = Warning; soft = WarningSoft; _primaryAction = CheckSelectedModeAsync; showHelp = true; helpText = "راهنمای تصویری اتصال با کابل"; _currentGuide = GuideKind.Usb; break;
            case SmartStateKind.NotFound:
                title = "هنوز گوشی از طریق Wi‑Fi پیدا نشد"; message = "Wireless debugging و شبکه را بررسی کن؛ راهنمای تصویری قدم‌به‌قدم آماده است."; badge = "Wi‑Fi پیدا نشد"; primary = "بررسی مجدد"; accent = Warning; soft = WarningSoft; _primaryAction = CheckSelectedModeAsync; showHelp = true; helpText = "راهنمای تصویری اتصال Wi‑Fi"; _currentGuide = GuideKind.Wifi; break;
            case SmartStateKind.GuidedFix:
                title = snapshot.Mode == ConnectionMode.Usb ? "گوشی با USB شناسایی شد" : "گوشی روی Wi‑Fi شناسایی شد"; message = "اتصال شناسایی شده، اما یک مرحله هنوز کامل نشده است."; badge = "نیاز به تکمیل اتصال"; primary = "بررسی مجدد"; accent = Warning; soft = WarningSoft; _primaryAction = CheckSelectedModeAsync; showHelp = true; helpText = "راهنمای تصویری رفع مشکل"; _currentGuide = GuideKind.Troubleshoot; break;
            case SmartStateKind.Multiple:
                title = "چند گوشی آماده هستند"; message = "گوشی موردنظرت را انتخاب کن."; badge = "چند دستگاه"; primary = "انتخاب گوشی"; _primaryAction = ChooseAndMirrorAsync; break;
            case SmartStateKind.Working:
                title = snapshot.Detail ?? "دارم اتصال را آماده می‌کنم…"; message = "این مرحله خودکار انجام می‌شود؛ گوشی را وصل نگه دار."; badge = "در حال انجام"; primary = "در حال آماده‌سازی…"; primaryEnabled = false; break;
            default:
                title = "بررسی اتصال کامل نشد"; message = "دوباره تلاش کن؛ راهنمای تصویری همین مسیر هم در دسترس است."; badge = "نیاز به تلاش دوباره"; primary = "دوباره تلاش کن"; accent = Danger; soft = DangerSoft; _primaryAction = CheckSelectedModeAsync; showHelp = true; _currentGuide = _mode == ConnectionMode.Wifi ? GuideKind.Wifi : GuideKind.Usb; break;
        }

        _badge.Text = badge; _badge.ForeColor = accent; _title.Text = title; _message.Text = message; _detail.Text = detail;
        _glyph.BackColor = soft; _glyph.Tag = accent; _glyph.Invalidate();
        _primary.Visible = showPrimary; _primary.Text = primary; _primary.BackColor = primaryEnabled ? Accent : Color.FromArgb(184, 198, 222); _primary.ForeColor = Color.White; _primary.Enabled = showPrimary && primaryEnabled && !_busy;
        _help.Visible = showHelp; _help.Text = helpText; _usbMode.Enabled = _wifiMode.Enabled = !_busy; UpdateModeButtons();
        _footerStatus.Text = snapshot.Kind == SmartStateKind.Ready ? (snapshot.Mode == ConnectionMode.Usb ? "●  USB آماده" : "●  Wi‑Fi آماده") : _mode == ConnectionMode.Usb ? "●  مسیر USB" : _mode == ConnectionMode.Wifi ? "●  مسیر Wi‑Fi" : "●  Smart Connect";
        _footerStatus.ForeColor = accent;
    }

    private async Task RunPrimaryAsync()
    {
        var action = _primaryAction;
        if (action is null || _busy) return;
        try
        {
            _busy = true; _primary.Enabled = false; _usbMode.Enabled = _wifiMode.Enabled = false;
            await action();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex) { ApplySnapshot(new SmartSnapshot(SmartStateKind.Error, _mode, Detail: FriendlyError(ex.Message))); }
        finally
        {
            _busy = false;
            if (!IsDisposed) { _usbMode.Enabled = _wifiMode.Enabled = true; _primary.Enabled = _primary.Visible && _primaryAction is not null && _snapshot.Kind is not (SmartStateKind.Working or SmartStateKind.Detecting); }
        }
    }

    private async Task MirrorDeviceAsync(AndroidDevice device)
    {
        ApplySnapshot(new SmartSnapshot(SmartStateKind.Working, _mode, Device: device, Detail: "در حال باز کردن تصویر گوشی…"));
        var runtime = Runtime(); SaveLastDevice(device);
        await AdbClient.MirrorAsync(runtime, device.Serial, _settings.Scrcpy, _lifetime.Token);
        await CheckSelectedModeAsync();
    }

    private async Task ChooseAndMirrorAsync()
    {
        var devices = _snapshot.Devices ?? Array.Empty<AndroidDevice>();
        if (devices.Count == 0) { await CheckSelectedModeAsync(); return; }
        AndroidDevice? selected = ShowDevicePicker(devices);
        if (selected is not null) await MirrorDeviceAsync(selected);
    }

    private AndroidDevice? ShowDevicePicker(IReadOnlyList<AndroidDevice> devices)
    {
        using var dialog = NewDialog("انتخاب گوشی", new Size(560, 230));
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(24), BackColor = Canvas, RightToLeft = RightToLeft.Yes };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "کدام گوشی را می‌خواهی نمایش بدهم؟", ForeColor = Ink, Font = new Font("Segoe UI", 12f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight }, 0, 0);
        var combo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, RightToLeft = RightToLeft.No, Font = new Font("Segoe UI", 10.5f), FlatStyle = FlatStyle.Flat };
        foreach (var device in devices) combo.Items.Add($"{CleanModel(device.Model)} — {device.Link}"); combo.SelectedIndex = 0; root.Controls.Add(combo, 0, 1);
        var ok = MakePrimaryButton("نمایش این گوشی"); ok.DialogResult = DialogResult.OK; root.Controls.Add(CenterButton(ok, 250), 0, 2); dialog.Controls.Add(root); dialog.AcceptButton = ok;
        return dialog.ShowDialog(this) == DialogResult.OK ? devices[combo.SelectedIndex] : null;
    }

    private string? ShowPairCodeDialog(AdbMdnsService service)
    {
        using var dialog = NewDialog("Pairing با گوشی", new Size(620, 350));
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1, Padding = new Padding(26), BackColor = Canvas, RightToLeft = RightToLeft.Yes };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "کد Pairing را وارد کن", ForeColor = Ink, Font = new Font("Segoe UI", 16f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight }, 0, 0);
        root.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "روی گوشی: Wireless debugging → Pair device with pairing code", ForeColor = Muted, TextAlign = ContentAlignment.MiddleRight, RightToLeft = RightToLeft.Yes }, 0, 1);
        var code = new TextBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 18f, FontStyle.Bold), TextAlign = HorizontalAlignment.Center, MaxLength = 6, RightToLeft = RightToLeft.No, Margin = new Padding(70, 8, 70, 8) };
        root.Controls.Add(code, 0, 2);
        var error = new Label { Dock = DockStyle.Fill, ForeColor = Danger, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 8.8f), RightToLeft = RightToLeft.Yes }; root.Controls.Add(error, 0, 3);
        var ok = MakePrimaryButton("جفت‌سازی"); ok.Click += (_, _) => { if (!Regex.IsMatch(code.Text.Trim(), @"^\d{6}$")) { error.Text = "کد Pairing باید دقیقاً ۶ رقم باشد."; return; } dialog.DialogResult = DialogResult.OK; };
        root.Controls.Add(CenterButton(ok, 250), 0, 4); dialog.Controls.Add(root); dialog.AcceptButton = ok;
        string? value = dialog.ShowDialog(this) == DialogResult.OK ? code.Text.Trim() : null; code.Clear(); return value;
    }

    private void ShowGuide(GuideKind kind)
    {
        bool wifi = kind == GuideKind.Wifi || (kind == GuideKind.Troubleshoot && _mode == ConnectionMode.Wifi);
        string title = wifi ? "اتصال با Wi‑Fi" : "اتصال با کابل (USB)";
        string summary = wifi
            ? "برای اینکه برنامه گوشی را روی شبکه پیدا کند، این مراحل را به‌ترتیب انجام بده."
            : "برای اتصال گوشی با کابل، این مراحل را به‌ترتیب انجام بده.";

        GuideStep[] steps = wifi
            ? new[]
            {
                new GuideStep("گوشی و کامپیوتر را به یک شبکه Wi‑Fi وصل کن.", "هر دو دستگاه باید روی یک شبکه محلی باشند.", GuideVisual.WifiNetwork),
                new GuideStep("در تنظیمات گوشی، About phone یا «درباره تلفن» را باز کن.", "معمولاً در بخش پایینی Settings قرار دارد.", GuideVisual.AboutPhone),
                new GuideStep("روی Build number حدود ۷ بار پشت‌سرهم بزن.", "تا پیام فعال شدن Developer options نمایش داده شود.", GuideVisual.BuildNumber),
                new GuideStep("به Developer options برو و Wireless debugging را روشن کن.", "اگر تأیید خواست، اجازه را بده.", GuideVisual.WirelessDebugging),
                new GuideStep("برای اولین اتصال، Pair device with pairing code را باز کن و کد را در MobileConnector وارد کن.", "کد Pairing معمولاً شش‌رقمی است.", GuideVisual.PairingCode)
            }
            : new[]
            {
                new GuideStep("گوشی را با یک کابل دیتا به کامپیوتر وصل کن.", "اگر فقط شارژ می‌شود، کابل یا پورت USB دیگری امتحان کن.", GuideVisual.UsbCable),
                new GuideStep("قفل گوشی را باز نگه دار.", "صفحه گوشی باید روشن و قابل استفاده باشد.", GuideVisual.UnlockPhone),
                new GuideStep("در تنظیمات گوشی، About phone یا «درباره تلفن» را باز کن.", "معمولاً در بخش پایینی Settings قرار دارد.", GuideVisual.AboutPhone),
                new GuideStep("روی Build number حدود ۷ بار پشت‌سرهم بزن.", "تا پیام فعال شدن Developer options نمایش داده شود.", GuideVisual.BuildNumber),
                new GuideStep("به Developer options برو و USB debugging را روشن کن.", "اگر پیام Allow USB debugging آمد، روی Allow بزن.", GuideVisual.UsbDebugging)
            };

        using var dialog = NewDialog(title, new Size(940, 735));
        dialog.MinimumSize = new Size(900, 690);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(28, 22, 28, 20), Margin = Padding.Empty, BackColor = Canvas, RightToLeft = RightToLeft.Yes };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        root.Controls.Add(new Label { Dock = DockStyle.Fill, Text = title, ForeColor = Ink, Font = new Font("Segoe UI", 18f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight, RightToLeft = RightToLeft.Yes }, 0, 0);
        root.Controls.Add(new Label { Dock = DockStyle.Fill, Text = summary, ForeColor = Muted, Font = new Font("Segoe UI", 10f), TextAlign = ContentAlignment.TopRight, RightToLeft = RightToLeft.Yes }, 0, 1);

        var stepStack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = steps.Length, Margin = Padding.Empty, Padding = new Padding(0, 3, 0, 3), BackColor = Canvas, RightToLeft = RightToLeft.No };
        for (int i = 0; i < steps.Length; i++) stepStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / steps.Length));
        for (int i = 0; i < steps.Length; i++) stepStack.Controls.Add(BuildIllustratedStepCard(i + 1, steps[i]), 0, i);
        root.Controls.Add(stepStack, 0, 2);

        var close = MakePrimaryButton("متوجه شدم"); close.DialogResult = DialogResult.OK;
        root.Controls.Add(CenterButton(close, 300), 0, 3); dialog.Controls.Add(root); dialog.AcceptButton = close; dialog.ShowDialog(this);
    }

    private Control BuildIllustratedStepCard(int number, GuideStep step)
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Surface, Margin = new Padding(0, 5, 0, 5), Padding = new Padding(14, 8, 14, 8) };
        RoundControl(panel, 14); panel.Paint += (_, e) => DrawRoundedBorder(e.Graphics, panel.ClientRectangle, 14, Border);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = Surface, RightToLeft = RightToLeft.No };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));

        var visual = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(250, 252, 255), Margin = new Padding(2, 0, 12, 0), Tag = step.Visual };
        RoundControl(visual, 10); visual.Paint += PaintGuideVisual; grid.Controls.Add(visual, 0, 0);

        var textStack = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = Padding.Empty, Padding = new Padding(10, 4, 8, 2), BackColor = Surface, RightToLeft = RightToLeft.Yes };
        textStack.RowStyles.Add(new RowStyle(SizeType.Percent, 58)); textStack.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
        textStack.Controls.Add(new Label { Dock = DockStyle.Fill, Text = step.Text, ForeColor = Ink, Font = new Font("Segoe UI", 10.2f, FontStyle.Bold), TextAlign = ContentAlignment.BottomRight, RightToLeft = RightToLeft.Yes, AutoEllipsis = true }, 0, 0);
        textStack.Controls.Add(new Label { Dock = DockStyle.Fill, Text = step.Hint, ForeColor = Muted, Font = new Font("Segoe UI", 8.8f), TextAlign = ContentAlignment.TopRight, RightToLeft = RightToLeft.Yes, AutoEllipsis = true }, 0, 1);
        grid.Controls.Add(textStack, 1, 0);

        var numberLabel = new Label { Dock = DockStyle.Fill, Text = number.ToString(), ForeColor = Accent, BackColor = AccentSoft, Font = new Font("Segoe UI", 12f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter, Margin = new Padding(6) };
        RoundControl(numberLabel, 18); grid.Controls.Add(numberLabel, 2, 0);
        panel.Controls.Add(grid); return panel;
    }

    private void PaintGuideVisual(object? sender, PaintEventArgs e)
    {
        if (sender is not Panel panel || panel.Tag is not GuideVisual kind) return;
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = Rectangle.Inflate(panel.ClientRectangle, -8, -7);
        using var border = new Pen(Border, 1f);
        using var accentPen = new Pen(Accent, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var inkPen = new Pen(Color.FromArgb(64, 79, 99), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var accentBrush = new SolidBrush(Accent);
        using var softBrush = new SolidBrush(AccentSoft);
        using var inkBrush = new SolidBrush(Ink);
        using var mutedBrush = new SolidBrush(Muted);

        void Screen(Rectangle box, string heading)
        {
            using var path = RoundedPath(box, 9); g.FillPath(Brushes.White, path); g.DrawPath(border, path);
            using var font = new Font("Segoe UI", 8.5f, FontStyle.Bold); g.DrawString(heading, font, inkBrush, box.Left + 10, box.Top + 8);
        }
        void Toggle(int x, int y, bool on = true)
        {
            var box = new Rectangle(x, y, 38, 20); using var path = RoundedPath(box, 10); g.FillPath(on ? accentBrush : Brushes.LightGray, path);
            g.FillEllipse(Brushes.White, on ? x + 20 : x + 2, y + 2, 16, 16);
        }

        switch (kind)
        {
            case GuideVisual.UsbCable:
                g.FillRoundedRectangle(softBrush, new Rectangle(r.Left + 26, r.Top + 6, 72, 54), 12);
                g.DrawRoundedRectangle(inkPen, new Rectangle(r.Left + 42, r.Top + 3, 40, 64), 8);
                g.DrawLine(accentPen, r.Left + 62, r.Top + 67, r.Left + 62, r.Bottom - 4);
                g.DrawLine(accentPen, r.Left + 55, r.Bottom - 4, r.Left + 69, r.Bottom - 4);
                using (var f = new Font("Segoe UI", 8f, FontStyle.Bold)) g.DrawString("USB", f, accentBrush, r.Right - 54, r.Top + 28);
                break;
            case GuideVisual.UnlockPhone:
                g.DrawRoundedRectangle(inkPen, new Rectangle(r.Left + 66, r.Top + 3, 52, r.Height - 6), 9);
                g.FillRoundedRectangle(softBrush, new Rectangle(r.Left + 72, r.Top + 10, 40, r.Height - 20), 7);
                using (var f = new Font("Segoe UI", 12f, FontStyle.Bold)) g.DrawString("10:24", f, inkBrush, r.Left + 73, r.Top + 26);
                g.DrawArc(accentPen, r.Left + 87, r.Top + 11, 15, 14, 200, 140); g.DrawRectangle(accentPen, r.Left + 89, r.Top + 18, 12, 10);
                break;
            case GuideVisual.AboutPhone:
                Screen(new Rectangle(r.Left + 8, r.Top + 2, r.Width - 16, r.Height - 4), "Settings");
                using (var f = new Font("Segoe UI", 7.8f)) { g.DrawString("System", f, mutedBrush, r.Left + 24, r.Top + 28); g.DrawString("About phone", f, inkBrush, r.Left + 24, r.Top + 48); }
                using (var p = new Pen(Color.FromArgb(239, 68, 68), 1.5f)) g.DrawRoundedRectangle(p, new Rectangle(r.Left + 16, r.Top + 43, r.Width - 32, 20), 5);
                break;
            case GuideVisual.BuildNumber:
                Screen(new Rectangle(r.Left + 8, r.Top + 2, r.Width - 16, r.Height - 4), "About phone");
                using (var f = new Font("Segoe UI", 8f, FontStyle.Bold)) g.DrawString("Build number", f, inkBrush, r.Left + 20, r.Top + 38);
                g.FillEllipse(softBrush, r.Right - 52, r.Top + 30, 34, 34); g.DrawEllipse(accentPen, r.Right - 44, r.Top + 38, 18, 18); g.FillEllipse(accentBrush, r.Right - 39, r.Top + 43, 8, 8);
                break;
            case GuideVisual.UsbDebugging:
                Screen(new Rectangle(r.Left + 8, r.Top + 2, r.Width - 16, r.Height - 4), "Developer options");
                using (var f = new Font("Segoe UI", 7.8f, FontStyle.Bold)) g.DrawString("USB debugging", f, inkBrush, r.Left + 20, r.Top + 42);
                Toggle(r.Right - 58, r.Top + 36);
                break;
            case GuideVisual.WifiNetwork:
                g.DrawRoundedRectangle(inkPen, new Rectangle(r.Left + 10, r.Top + 18, 70, 42), 5); g.DrawLine(inkPen, r.Left + 24, r.Top + 64, r.Left + 66, r.Top + 64);
                g.DrawRoundedRectangle(inkPen, new Rectangle(r.Right - 50, r.Top + 10, 34, 62), 7);
                int cx = r.Left + r.Width / 2 + 10, cy = r.Top + 40; g.DrawArc(accentPen, cx - 18, cy - 18, 36, 36, 210, 120); g.DrawArc(accentPen, cx - 11, cy - 11, 22, 22, 210, 120); g.FillEllipse(accentBrush, cx - 2, cy + 5, 4, 4);
                break;
            case GuideVisual.WirelessDebugging:
                Screen(new Rectangle(r.Left + 8, r.Top + 2, r.Width - 16, r.Height - 4), "Developer options");
                using (var f = new Font("Segoe UI", 7.4f, FontStyle.Bold)) g.DrawString("Wireless debugging", f, inkBrush, r.Left + 18, r.Top + 42);
                Toggle(r.Right - 58, r.Top + 36);
                break;
            case GuideVisual.PairingCode:
                Screen(new Rectangle(r.Left + 8, r.Top + 2, r.Width - 16, r.Height - 4), "Pair device with pairing code");
                using (var f = new Font("Segoe UI", 15f, FontStyle.Bold)) g.DrawString("123 456", f, accentBrush, r.Left + 20, r.Top + 34);
                using (var f2 = new Font("Segoe UI", 7f)) g.DrawString("IP address & Port", f2, mutedBrush, r.Left + 22, r.Top + 60);
                break;
            default:
                g.DrawArc(accentPen, r.Left + 55, r.Top + 15, 55, 55, 35, 290); g.DrawLine(accentPen, r.Left + 55, r.Top + 16, r.Left + 55, r.Top + 34); g.DrawLine(accentPen, r.Left + 55, r.Top + 16, r.Left + 72, r.Top + 16);
                break;
        }
    }

    private void OpenAdvancedMode()
    {
        using var advanced = new MainForm { Text = "MobileConnector — حالت پیشرفته" };
        advanced.ShowDialog(this); _settings = AppSettingsStore.Load();
    }

    private ToolRuntime Runtime()
    {
        if (_runtime is not null) return _runtime;
        _runtime = ToolRuntime.GetOrAsk(this) ?? throw new InvalidOperationException("ابزار اتصال آماده نشد.");
        return _runtime;
    }

    private void SaveLastDevice(AndroidDevice device)
    {
        try
        {
            _settings.LastDevice = new LastDeviceSettings { Serial = device.Serial, Model = CleanModel(device.Model), Link = device.Link, Endpoint = device.Link.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase) ? device.Serial : null, LastConnectedUtc = DateTimeOffset.UtcNow };
            AppSettingsStore.Save(_settings);
        }
        catch { }
    }

    private void UpdateModeButtons() { StyleModeButton(_usbMode, _mode == ConnectionMode.Usb); StyleModeButton(_wifiMode, _mode == ConnectionMode.Wifi); }
    private static void StyleModeButton(Button button, bool selected) { button.BackColor = selected ? AccentSoft : Surface; button.ForeColor = selected ? Accent : Ink; button.FlatAppearance.BorderColor = selected ? Accent : Border; button.FlatAppearance.BorderSize = selected ? 2 : 1; }
    private static Button MakeModeButton(string text)
    {
        var b = new Button { Text = text, Height = 48, BackColor = Surface, ForeColor = Ink, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 10f, FontStyle.Bold), Cursor = Cursors.Hand, UseVisualStyleBackColor = false, RightToLeft = RightToLeft.Yes };
        b.FlatAppearance.BorderColor = Border; b.FlatAppearance.BorderSize = 1; b.FlatAppearance.MouseOverBackColor = AccentSoft; RoundControl(b, 12); return b;
    }
    private static Button MakePrimaryButton(string text)
    {
        var b = new Button { Text = text, Height = 52, BackColor = Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Cursor = Cursors.Hand, UseVisualStyleBackColor = false, RightToLeft = RightToLeft.Yes, Margin = Padding.Empty };
        b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = AccentHover; b.FlatAppearance.MouseDownBackColor = AccentHover; RoundControl(b, 12); return b;
    }
    private static Control CenterButton(Button button, int width)
    {
        var host = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, Padding = new Padding(0, 7, 0, 7) };
        host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); host.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width)); host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); button.Dock = DockStyle.Fill; host.Controls.Add(button, 1, 0); return host;
    }
    private Form NewDialog(string title, Size size)
    {
        var d = new Form { Text = title, StartPosition = FormStartPosition.CenterParent, ClientSize = size, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, BackColor = Canvas, Font = new Font("Segoe UI", 10f), RightToLeft = RightToLeft.Yes, RightToLeftLayout = false };
        try { d.Icon = Icon; } catch { } return d;
    }

    private void PaintConnectionGlyph(Graphics g, Rectangle rect)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias; Color color = _glyph.Tag is Color c ? c : Accent;
        using var pen = new Pen(color, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float w = 23, h = 39, x = rect.Left + (rect.Width - w) / 2f, y = rect.Top + 11;
        using var phone = RoundedPath(new RectangleF(x, y, w, h), 5); g.DrawPath(pen, phone); g.DrawLine(pen, x + 7, y + 6, x + 16, y + 6);
        if (_mode == ConnectionMode.Wifi) { float cx = rect.Right - 16, cy = rect.Bottom - 15; g.DrawArc(pen, cx - 15, cy - 15, 30, 30, 215, 110); g.DrawArc(pen, cx - 9, cy - 9, 18, 18, 215, 110); using var brush = new SolidBrush(color); g.FillEllipse(brush, cx - 2, cy - 2, 4, 4); }
        else if (_mode == ConnectionMode.Usb) { float cx = x + w / 2f, bottom = y + h; g.DrawLine(pen, cx, bottom, cx, bottom + 9); g.DrawLine(pen, cx - 5, bottom + 9, cx + 5, bottom + 9); }
    }

    private static string DeviceDetail(UsbPhone? phone) { if (phone is null) return string.Empty; string name = !string.IsNullOrWhiteSpace(phone.DisplayName) ? phone.DisplayName : phone.Vendor ?? "Android"; return string.IsNullOrWhiteSpace(phone.Vendor) ? name : $"{name} • {phone.Vendor}"; }
    private static string CleanModel(string? model) { string value = (model ?? string.Empty).Trim().Replace('_', ' '); return string.IsNullOrWhiteSpace(value) || value == "—" ? "گوشی" : value; }
    private static string FriendlyError(string? text) { if (string.IsNullOrWhiteSpace(text)) return "اتصال کامل نشد."; string value = text.Replace("\r", " ").Replace("\n", " ").Trim(); return value.Length > 170 ? value[..170] + "…" : value; }
    private static string DisplayVersion() { Version? v = Assembly.GetExecutingAssembly().GetName().Version; return v is null ? "4.8.4" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}"; }

    private static void RoundControl(Control control, int radius)
    {
        void Apply() { if (control.Width <= 0 || control.Height <= 0) return; using var path = RoundedPath(new RectangleF(0, 0, control.Width, control.Height), radius); control.Region?.Dispose(); control.Region = new Region(path); }
        control.SizeChanged += (_, _) => Apply(); control.HandleCreated += (_, _) => Apply(); Apply();
    }
    private static GraphicsPath RoundedPath(RectangleF rect, float radius)
    {
        float diameter = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height)); var path = new GraphicsPath();
        path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90); path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90); path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90); path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90); path.CloseFigure(); return path;
    }
    private static void DrawRoundedBorder(Graphics g, Rectangle rect, int radius, Color color)
    {
        if (rect.Width < 2 || rect.Height < 2) return; g.SmoothingMode = SmoothingMode.AntiAlias; using var pen = new Pen(color, 1f); using var path = RoundedPath(new RectangleF(0.5f, 0.5f, rect.Width - 1f, rect.Height - 1f), radius); g.DrawPath(pen, path);
    }
}

internal static class GraphicsRoundedExtensions
{
    public static void DrawRoundedRectangle(this Graphics g, Pen pen, Rectangle rect, int radius)
    {
        using var path = Rounded(rect, radius); g.DrawPath(pen, path);
    }
    public static void FillRoundedRectangle(this Graphics g, Brush brush, Rectangle rect, int radius)
    {
        using var path = Rounded(rect, radius); g.FillPath(brush, path);
    }
    private static GraphicsPath Rounded(Rectangle rect, int radius)
    {
        int d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height)); var p = new GraphicsPath();
        p.AddArc(rect.Left, rect.Top, d, d, 180, 90); p.AddArc(rect.Right - d, rect.Top, d, d, 270, 90); p.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90); p.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
}
