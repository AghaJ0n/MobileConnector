using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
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

    private enum SmartStateKind
    {
        Waiting,
        Detecting,
        ReadyUsb,
        ReadyWifi,
        Unauthorized,
        UsbDebugging,
        NoPhone,
        Troubleshoot,
        Multiple,
        Working,
        Error
    }

    private enum GuideKind
    {
        Connection,
        UsbDebugging,
        Troubleshoot
    }

    private sealed record SmartSnapshot(
        SmartStateKind Kind,
        AndroidDevice? Device = null,
        UsbPhone? Usb = null,
        IReadOnlyList<AndroidDevice>? Devices = null,
        string? Detail = null);

    private readonly CancellationTokenSource _lifetime = new();
    private readonly DriverBankService _driverBank = new();
    private readonly System.Windows.Forms.Timer _pollTimer = new() { Interval = 3000 };
    private readonly HashSet<string> _autoRepairAttempted = new(StringComparer.OrdinalIgnoreCase);

    private AppSettings _settings = AppSettingsStore.Load();
    private ToolRuntime? _runtime;
    private SmartSnapshot _snapshot = new(SmartStateKind.Waiting);
    private IReadOnlyList<UsbPhone> _lastPnpPhones = Array.Empty<UsbPhone>();
    private DateTime _lastPnpScanUtc = DateTime.MinValue;
    private bool _started;
    private bool _refreshing;
    private bool _actionRunning;
    private bool _backgroundWorking;
    private bool _adbRepairAttempted;
    private string? _lastRepairError;

    private Label _badge = null!;
    private Label _title = null!;
    private Label _message = null!;
    private Label _detail = null!;
    private Label _footerStatus = null!;
    private Panel _glyph = null!;
    private Button _primary = null!;
    private Func<Task>? _primaryAction;

    public SmartConnectForm()
    {
        Text = $"MobileConnector {DisplayVersion()} — Smart Connect";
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
        ApplySnapshot(new SmartSnapshot(SmartStateKind.Waiting));

        _pollTimer.Tick += async (_, _) =>
        {
            if (_started && !_actionRunning && !_backgroundWorking)
                await RefreshStateAsync(showProgress: false);
        };
        Shown += (_, _) => _pollTimer.Start();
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
        stage.RowStyles.Add(new RowStyle(SizeType.Absolute, 430));
        stage.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        root.Controls.Add(stage, 0, 1);

        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Surface,
            Padding = new Padding(38, 24, 38, 22),
            Margin = Padding.Empty
        };
        RoundControl(card, 20);
        card.Paint += (_, e) => DrawRoundedBorder(e.Graphics, card.ClientRectangle, 20, Border);
        stage.Controls.Add(card, 1, 1);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Margin = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.Yes
        };
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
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
        glyphHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
        glyphHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _glyph = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(5),
            BackColor = AccentSoft
        };
        RoundControl(_glyph, 36);
        _glyph.Paint += (_, e) => PaintConnectionGlyph(e.Graphics, _glyph.ClientRectangle);
        glyphHost.Controls.Add(_glyph, 1, 0);
        content.Controls.Add(glyphHost, 0, 1);

        _title = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 17f, FontStyle.Bold),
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
            Padding = new Padding(18, 6, 18, 0)
        };
        content.Controls.Add(_message, 0, 3);

        var primaryHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(0, 8, 0, 8)
        };
        primaryHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        primaryHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        primaryHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _primary = MakePrimaryButton("گوشی را وصل کردم");
        _primary.Dock = DockStyle.Fill;
        _primary.Margin = new Padding(4, 0, 4, 0);
        _primary.Click += async (_, _) => await RunPrimaryAsync();
        primaryHost.Controls.Add(_primary, 1, 0);
        content.Controls.Add(primaryHost, 0, 4);

        _detail = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(137, 149, 166),
            Font = new Font("Segoe UI", 8.8f),
            RightToLeft = RightToLeft.Yes,
            AutoEllipsis = true
        };
        content.Controls.Add(_detail, 0, 5);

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

    private async Task BeginSmartConnectAsync()
    {
        _started = true;
        ResetRepairGuards();
        await RefreshStateAsync(showProgress: true, forcePnp: true);
    }

    private async Task RefreshStateAsync(bool showProgress = false, bool forcePnp = false)
    {
        if (!_started || _refreshing || _backgroundWorking || IsDisposed || !Visible) return;

        _refreshing = true;
        try
        {
            if (showProgress)
                ApplySnapshot(new SmartSnapshot(SmartStateKind.Detecting));

            var runtime = Runtime();
            var devices = (await AdbClient.DevicesAsync(runtime, _lifetime.Token))
                .Where(d => !d.Link.Equals("Emulator", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var ready = devices.Where(d => d.State == "device").ToList();
            if (ready.Count > 1)
            {
                _adbRepairAttempted = false;
                ApplySnapshot(new SmartSnapshot(SmartStateKind.Multiple, Devices: ready));
                return;
            }
            if (ready.Count == 1)
            {
                _adbRepairAttempted = false;
                _lastRepairError = null;
                var device = ready[0];
                ApplySnapshot(new SmartSnapshot(
                    device.Link.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase)
                        ? SmartStateKind.ReadyWifi
                        : SmartStateKind.ReadyUsb,
                    Device: device));
                return;
            }

            var unauthorized = devices.FirstOrDefault(d => d.State == "unauthorized");
            if (unauthorized is not null)
            {
                ApplySnapshot(new SmartSnapshot(SmartStateKind.Unauthorized, Device: unauthorized));
                return;
            }

            var offline = devices.FirstOrDefault(d => d.State is "offline" or "no permissions");
            if (offline is not null)
            {
                if (!_adbRepairAttempted)
                {
                    _adbRepairAttempted = true;
                    _ = AutoRepairAdbAsync(offline);
                }
                else
                {
                    ApplySnapshot(new SmartSnapshot(
                        SmartStateKind.Troubleshoot,
                        Device: offline,
                        Detail: _lastRepairError));
                }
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
                if (driverProblem.AutoInstall && driverProblem.DirectDownload is not null)
                {
                    if (_autoRepairAttempted.Add(driverProblem.InstanceId))
                        _ = AutoRepairKnownDriverAsync(driverProblem);
                    else
                        ApplySnapshot(new SmartSnapshot(
                            SmartStateKind.Troubleshoot,
                            Usb: driverProblem,
                            Detail: _lastRepairError));
                }
                else
                {
                    ApplySnapshot(new SmartSnapshot(
                        SmartStateKind.Troubleshoot,
                        Usb: driverProblem,
                        Detail: "ویندوز گوشی را می‌بیند، اما این اتصال هنوز آماده نشده است."));
                }
                return;
            }

            var usbDebug = _lastPnpPhones.FirstOrDefault(p =>
                p.Health is DriverHealth.UsbDebuggingNeeded or DriverHealth.Ready);
            if (usbDebug is not null)
            {
                ApplySnapshot(new SmartSnapshot(SmartStateKind.UsbDebugging, Usb: usbDebug));
                return;
            }

            var unknownPhone = _lastPnpPhones.FirstOrDefault();
            if (unknownPhone is not null)
            {
                ApplySnapshot(new SmartSnapshot(
                    SmartStateKind.Troubleshoot,
                    Usb: unknownPhone,
                    Detail: "گوشی در ویندوز دیده می‌شود، اما اتصال Android هنوز کامل نیست."));
                return;
            }

            ApplySnapshot(new SmartSnapshot(SmartStateKind.NoPhone));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            ApplySnapshot(new SmartSnapshot(SmartStateKind.Error, Detail: FriendlyError(ex.Message)));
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
        _primary.Enabled = !_actionRunning;

        string title;
        string message;
        string badge;
        string detail = string.Empty;
        string primary;
        Color accent;
        Color soft;
        bool primaryEnabled = true;

        switch (snapshot.Kind)
        {
            case SmartStateKind.Waiting:
                title = "گوشی را به کامپیوتر وصل کن";
                message = "با کابل یا اتصال بی‌سیمِ آماده. وقتی گوشی را وصل کردی، فقط دکمه زیر را بزن.";
                badge = "آماده شروع";
                primary = "گوشی را وصل کردم";
                accent = Accent;
                soft = AccentSoft;
                _primaryAction = BeginSmartConnectAsync;
                detail = "تا وقتی این دکمه را نزنی، برنامه بررسی اتصال را شروع نمی‌کند.";
                break;

            case SmartStateKind.Detecting:
                title = "در حال بررسی اتصال…";
                message = "گوشی را وصل نگه دار؛ نوع اتصال و مراحل لازم را خودکار بررسی می‌کنم.";
                badge = "در حال بررسی";
                primary = "در حال بررسی…";
                accent = Accent;
                soft = AccentSoft;
                primaryEnabled = false;
                break;

            case SmartStateKind.ReadyUsb:
                title = ReadyTitle(snapshot.Device);
                message = "اتصال کابلی آماده است. مرحله بعد فقط نمایش گوشی است.";
                badge = "USB  •  آماده";
                primary = "نمایش گوشی با کابل";
                accent = Success;
                soft = SuccessSoft;
                _primaryAction = () => MirrorDeviceAsync(snapshot.Device!);
                detail = "Smart Connect اتصال USB را تشخیص داد.";
                break;

            case SmartStateKind.ReadyWifi:
                title = ReadyTitle(snapshot.Device);
                message = "اتصال بی‌سیم آماده است. مرحله بعد فقط نمایش گوشی است.";
                badge = "Wi‑Fi  •  آماده";
                primary = "نمایش گوشی با Wi‑Fi";
                accent = Success;
                soft = SuccessSoft;
                _primaryAction = () => MirrorDeviceAsync(snapshot.Device!);
                detail = "Smart Connect اتصال Wi‑Fi را تشخیص داد.";
                break;

            case SmartStateKind.Unauthorized:
                title = "یک تأیید روی گوشی لازم است";
                message = "قفل گوشی را باز کن و پیام «Allow USB debugging» را تأیید کن.";
                badge = "منتظر تأیید گوشی";
                primary = "بررسی مجدد";
                accent = Warning;
                soft = WarningSoft;
                _primaryAction = RecheckAsync;
                detail = "بعد از تأیید، همین دکمه را بزن.";
                break;

            case SmartStateKind.UsbDebugging:
                title = "USB debugging باید روشن شود";
                message = "راهنما را باز کن؛ مراحل فعال‌سازی را تمیز و مرحله‌به‌مرحله نشانت می‌دهم.";
                badge = "یک تنظیم روی گوشی";
                primary = "راهنمای فعال‌سازی";
                accent = Warning;
                soft = WarningSoft;
                _primaryAction = () => ShowGuideAndRecheckAsync(GuideKind.UsbDebugging);
                detail = DeviceDetail(snapshot.Usb);
                break;

            case SmartStateKind.NoPhone:
                title = "هنوز گوشی را پیدا نکردم";
                message = "چند مورد ساده را با هم بررسی می‌کنیم و بعد دوباره اتصال را تست می‌کنم.";
                badge = "نیاز به بررسی";
                primary = "راهنمای اتصال";
                accent = Warning;
                soft = WarningSoft;
                _primaryAction = () => ShowGuideAndRecheckAsync(GuideKind.Connection);
                detail = "کابل و Wi‑Fi هر دو در راهنما پوشش داده شده‌اند.";
                break;

            case SmartStateKind.Troubleshoot:
                title = "اتصال هنوز کامل نشده";
                message = "راهنمای کوتاه را باز کن؛ بعد از انجام مراحل، همان‌جا دوباره بررسی می‌کنم.";
                badge = "نیاز به راهنمایی";
                primary = "راهنمای رفع مشکل";
                accent = Warning;
                soft = WarningSoft;
                _primaryAction = () => ShowGuideAndRecheckAsync(GuideKind.Troubleshoot);
                detail = string.IsNullOrWhiteSpace(snapshot.Detail)
                    ? DeviceDetail(snapshot.Usb)
                    : snapshot.Detail!;
                break;

            case SmartStateKind.Multiple:
                title = "چند گوشی آماده هستند";
                message = "گوشی موردنظرت را انتخاب کن؛ ادامه کار خودکار انجام می‌شود.";
                badge = "چند دستگاه";
                primary = "انتخاب گوشی";
                accent = Accent;
                soft = AccentSoft;
                _primaryAction = ChooseAndMirrorAsync;
                detail = $"{snapshot.Devices?.Count ?? 0} دستگاه آماده پیدا شد.";
                break;

            case SmartStateKind.Working:
                title = string.IsNullOrWhiteSpace(snapshot.Detail)
                    ? "دارم اتصال را آماده می‌کنم…"
                    : snapshot.Detail!;
                message = "این مرحله خودکار انجام می‌شود؛ گوشی را وصل نگه دار.";
                badge = "در حال انجام";
                primary = "در حال آماده‌سازی…";
                accent = Accent;
                soft = AccentSoft;
                primaryEnabled = false;
                detail = DeviceDetail(snapshot.Usb);
                break;

            default:
                title = "بررسی اتصال کامل نشد";
                message = "یک بار دیگر امتحان می‌کنم؛ اگر مشکل ادامه داشت، راهنمای مرحله بعد را نشان می‌دهم.";
                badge = "نیاز به تلاش دوباره";
                primary = "دوباره تلاش کن";
                accent = Danger;
                soft = DangerSoft;
                _primaryAction = RecheckAsync;
                detail = snapshot.Detail ?? string.Empty;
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
        _primary.Text = primary;
        _primary.BackColor = primaryEnabled ? Accent : Color.FromArgb(184, 198, 222);
        _primary.ForeColor = Color.White;
        _primary.Enabled = primaryEnabled && !_actionRunning;

        _footerStatus.Text = snapshot.Kind switch
        {
            SmartStateKind.ReadyUsb => "●  USB آماده",
            SmartStateKind.ReadyWifi => "●  Wi‑Fi آماده",
            SmartStateKind.Working or SmartStateKind.Detecting => "●  در حال آماده‌سازی",
            SmartStateKind.Waiting => "●  Smart Connect",
            _ => "●  Smart Connect فعال"
        };
        _footerStatus.ForeColor = accent;
    }

    private async Task RunPrimaryAsync()
    {
        var action = _primaryAction;
        if (action is null || _actionRunning || _backgroundWorking) return;

        try
        {
            _actionRunning = true;
            _primary.Enabled = false;
            await action();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            ApplySnapshot(new SmartSnapshot(SmartStateKind.Error, Detail: FriendlyError(ex.Message)));
        }
        finally
        {
            _actionRunning = false;
            if (!IsDisposed && _snapshot.Kind is not (SmartStateKind.Working or SmartStateKind.Detecting))
                _primary.Enabled = true;
        }
    }

    private async Task RecheckAsync()
    {
        ResetRepairGuards();
        await RefreshStateAsync(showProgress: true, forcePnp: true);
    }

    private async Task ShowGuideAndRecheckAsync(GuideKind kind)
    {
        if (!ShowGuide(kind)) return;
        ResetRepairGuards();
        await RefreshStateAsync(showProgress: true, forcePnp: true);
    }

    private bool ShowGuide(GuideKind kind)
    {
        string title;
        string summary;
        string action;
        string[] steps;

        switch (kind)
        {
            case GuideKind.UsbDebugging:
                title = "فعال‌سازی USB debugging";
                summary = "فقط این سه مرحله را روی گوشی انجام بده.";
                action = "روشن کردم؛ بررسی مجدد";
                steps = new[]
                {
                    "Settings گوشی را باز کن.",
                    "Developer options را باز کن. اگر دیده نمی‌شود، در About phone چند بار روی Build number بزن تا فعال شود.",
                    "USB debugging را روشن کن و اگر پیام تأیید نمایش داده شد، آن را قبول کن."
                };
                break;

            case GuideKind.Troubleshoot:
                title = "رفع مشکل اتصال";
                summary = "این چند مورد ساده معمولاً اتصال را کامل می‌کنند.";
                action = "انجام دادم؛ بررسی مجدد";
                steps = new[]
                {
                    "قفل گوشی را باز نگه دار و هر پیام اجازه اتصال یا USB debugging را تأیید کن.",
                    "اگر با کابل وصل هستی، اتصال را یک بار جدا و دوباره وصل کن و در صورت امکان یک پورت یا کابل داده دیگر امتحان کن.",
                    "اگر با Wi‑Fi وصل می‌شوی، مطمئن شو اتصال بی‌سیم Android از قبل آماده است و گوشی و کامپیوتر روی شبکه مناسب هستند."
                };
                break;

            default:
                title = "راهنمای اتصال گوشی";
                summary = "کابل یا Wi‑Fi؛ مسیری که استفاده می‌کنی را بررسی کن.";
                action = "آماده است؛ بررسی مجدد";
                steps = new[]
                {
                    "گوشی را روشن و قفل آن را باز نگه دار.",
                    "برای کابل، از کابل داده استفاده کن و اتصال را یک بار جدا و دوباره وصل کن. برای Wi‑Fi، اتصال بی‌سیم باید از قبل روی Android آماده باشد.",
                    "اگر گوشی پیام اجازه اتصال یا USB debugging نشان داد، آن را تأیید کن."
                };
                break;
        }

        using var dialog = new Form
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(720, 500),
            MinimumSize = new Size(680, 470),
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
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));

        root.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = title,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 17f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight,
            RightToLeft = RightToLeft.Yes
        }, 0, 0);
        root.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = summary,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 10f),
            TextAlign = ContentAlignment.TopRight,
            RightToLeft = RightToLeft.Yes
        }, 0, 1);

        var stepStack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = new Padding(0, 4, 0, 4),
            BackColor = Canvas,
            RightToLeft = RightToLeft.Yes
        };
        for (int i = 0; i < 3; i++)
            stepStack.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333f));
        for (int i = 0; i < steps.Length; i++)
            stepStack.Controls.Add(BuildStepCard(i + 1, steps[i]), 0, i);
        root.Controls.Add(stepStack, 0, 2);

        var buttonHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(0, 9, 0, 4)
        };
        buttonHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        buttonHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        buttonHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var ok = MakePrimaryButton(action);
        ok.Dock = DockStyle.Fill;
        ok.DialogResult = DialogResult.OK;
        buttonHost.Controls.Add(ok, 1, 0);
        root.Controls.Add(buttonHost, 0, 3);

        dialog.Controls.Add(root);
        dialog.AcceptButton = ok;
        return dialog.ShowDialog(this) == DialogResult.OK;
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

    private async Task MirrorDeviceAsync(AndroidDevice device)
    {
        ApplySnapshot(new SmartSnapshot(SmartStateKind.Working, Device: device, Detail: "در حال باز کردن تصویر گوشی…"));
        var runtime = Runtime();
        SaveLastDevice(device);
        await AdbClient.MirrorAsync(runtime, device.Serial, _settings.Scrcpy, _lifetime.Token);
        await RefreshStateAsync(showProgress: false, forcePnp: true);
    }

    private async Task ChooseAndMirrorAsync()
    {
        var devices = _snapshot.Devices ?? Array.Empty<AndroidDevice>();
        if (devices.Count == 0)
        {
            await RecheckAsync();
            return;
        }

        AndroidDevice? selected = ShowDevicePicker(devices);
        if (selected is not null)
            await MirrorDeviceAsync(selected);
    }

    private AndroidDevice? ShowDevicePicker(IReadOnlyList<AndroidDevice> devices)
    {
        using var dialog = new Form
        {
            Text = "انتخاب گوشی",
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(560, 230),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            BackColor = Canvas,
            Font = new Font("Segoe UI", 10f),
            RightToLeft = RightToLeft.Yes
        };
        try { dialog.Icon = Icon; } catch { }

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

        var buttonHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(0, 8, 0, 0)
        };
        buttonHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        buttonHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250));
        buttonHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var ok = MakePrimaryButton("نمایش این گوشی");
        ok.Dock = DockStyle.Fill;
        ok.DialogResult = DialogResult.OK;
        buttonHost.Controls.Add(ok, 1, 0);
        root.Controls.Add(buttonHost, 0, 2);
        dialog.Controls.Add(root);
        dialog.AcceptButton = ok;

        return dialog.ShowDialog(this) == DialogResult.OK ? devices[combo.SelectedIndex] : null;
    }

    private async Task AutoRepairKnownDriverAsync(UsbPhone phone)
    {
        if (_backgroundWorking || IsDisposed) return;
        try
        {
            _backgroundWorking = true;
            _lastRepairError = null;
            ApplySnapshot(new SmartSnapshot(
                SmartStateKind.Working,
                Usb: phone,
                Detail: "دارم درایور اتصال را خودکار آماده می‌کنم…"));
            await _driverBank.InstallOfficialDownloadAsync(phone, _lifetime.Token);
            await Task.Delay(1200, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _lastRepairError = FriendlyError(ex.Message);
        }
        finally
        {
            _backgroundWorking = false;
            if (!IsDisposed && !_lifetime.IsCancellationRequested)
                await RefreshStateAsync(showProgress: false, forcePnp: true);
        }
    }

    private async Task AutoRepairAdbAsync(AndroidDevice device)
    {
        if (_backgroundWorking || IsDisposed) return;
        try
        {
            _backgroundWorking = true;
            _lastRepairError = null;
            ApplySnapshot(new SmartSnapshot(
                SmartStateKind.Working,
                Device: device,
                Detail: "دارم سرویس اتصال را خودکار بازسازی می‌کنم…"));
            var runtime = Runtime();
            await AdbClient.CommandAsync(runtime, _lifetime.Token, "kill-server");
            await Task.Delay(450, _lifetime.Token);
            await AdbClient.CommandAsync(runtime, _lifetime.Token, "start-server");
            await Task.Delay(900, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _lastRepairError = FriendlyError(ex.Message);
        }
        finally
        {
            _backgroundWorking = false;
            if (!IsDisposed && !_lifetime.IsCancellationRequested)
                await RefreshStateAsync(showProgress: false, forcePnp: true);
        }
    }

    private void OpenAdvancedMode()
    {
        _pollTimer.Stop();
        try
        {
            using var advanced = new MainForm
            {
                Text = "MobileConnector — حالت پیشرفته"
            };
            advanced.ShowDialog(this);
            _settings = AppSettingsStore.Load();
        }
        finally
        {
            if (!IsDisposed)
            {
                _pollTimer.Start();
                if (_started)
                    _ = RefreshStateAsync(showProgress: false, forcePnp: true);
            }
        }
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

    private void ResetRepairGuards()
    {
        _autoRepairAttempted.Clear();
        _adbRepairAttempted = false;
        _lastRepairError = null;
        _lastPnpScanUtc = DateTime.MinValue;
    }

    private static string ReadyTitle(AndroidDevice? device)
    {
        string model = CleanModel(device?.Model);
        return string.IsNullOrWhiteSpace(model) || model == "Android"
            ? "گوشی آماده است"
            : $"{model} آماده است";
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
        if (string.IsNullOrWhiteSpace(value) || value == "—") return "Android";
        return value;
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

    private void PaintConnectionGlyph(Graphics g, Rectangle rect)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color color = _glyph.Tag is Color c ? c : Accent;
        using var pen = new Pen(color, 2.4f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        float w = 24;
        float h = 42;
        float x = rect.Left + (rect.Width - w) / 2f;
        float y = rect.Top + 15;
        using var phone = RoundedPath(new RectangleF(x, y, w, h), 5);
        g.DrawPath(pen, phone);
        g.DrawLine(pen, x + 8, y + 6, x + 16, y + 6);

        if (_snapshot.Kind == SmartStateKind.ReadyWifi)
        {
            float cx = rect.Right - 20;
            float cy = rect.Bottom - 20;
            g.DrawArc(pen, cx - 18, cy - 18, 36, 36, 215, 110);
            g.DrawArc(pen, cx - 11, cy - 11, 22, 22, 215, 110);
            using var brush = new SolidBrush(color);
            g.FillEllipse(brush, cx - 2, cy - 2, 4, 4);
        }
        else if (_snapshot.Kind == SmartStateKind.ReadyUsb)
        {
            float cx = x + w / 2f;
            float bottom = y + h;
            g.DrawLine(pen, cx, bottom, cx, bottom + 11);
            g.DrawLine(pen, cx - 5, bottom + 11, cx + 5, bottom + 11);
        }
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
