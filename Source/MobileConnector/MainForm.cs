using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MRR.MobileConnector.Services;

namespace MRR.MobileConnector;

public sealed class MainForm : Form
{
    private static readonly Color Ink = Color.FromArgb(19, 35, 58);
    private static readonly Color Navy = Color.FromArgb(16, 36, 62);
    private static readonly Color Accent = Color.FromArgb(37, 99, 235);
    private static readonly Color AccentHover = Color.FromArgb(29, 78, 216);
    private static readonly Color AccentSoft = Color.FromArgb(235, 241, 255);
    private static readonly Color Canvas = Color.FromArgb(246, 248, 252);
    private static readonly Color Surface = Color.White;
    private static readonly Color Border = Color.FromArgb(223, 229, 239);
    private static readonly Color Muted = Color.FromArgb(96, 111, 132);
    private static readonly Color Success = Color.FromArgb(15, 145, 104);
    private static readonly Font Normal = new("Segoe UI", 10f);
    private static readonly Font Small = new("Segoe UI", 9f);
    private static readonly Font Heading = new("Segoe UI", 15f, FontStyle.Bold);
    private static readonly Font Hero = new("Segoe UI", 22f, FontStyle.Bold);

    private readonly Dictionary<string, Control> _pages = new();
    private readonly Panel _pageHost = new() { Dock = DockStyle.Fill, BackColor = Canvas };
    private readonly TextBox _log = new()
    {
        Multiline = true,
        Dock = DockStyle.Fill,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Font = new Font("Consolas", 8.8f),
        BackColor = Color.FromArgb(250, 251, 253),
        ForeColor = Color.FromArgb(68, 82, 102),
        BorderStyle = BorderStyle.None,
        RightToLeft = RightToLeft.No
    };
    private readonly Label _status = new()
    {
        Text = "●  آماده",
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleRight,
        ForeColor = Success,
        Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
    };

    private ToolRuntime? _runtime;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ScrcpyFullscreenEscapeController _fullscreenEscape = new();
    private AppSettings _settings = AppSettingsStore.Load();
    private Button? _reconnectButton;
    private Label? _lastDeviceLabel;
    private bool _working;
    private bool _autoReconnectInProgress;
    private bool _closing;

    private static Icon? LoadApplicationIcon()
    {
        try
        {
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("MRR.MobileConnector.AppIcon.ico");
            if (stream is not null)
            {
                using var embedded = new Icon(stream);
                return (Icon)embedded.Clone();
            }

            return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch
        {
            return null;
        }
    }

    public MainForm()
    {
        Text = "Mobile Connector  •  v" + Application.ProductVersion;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(900, 620);
        Size = new Size(1080, 700);
        BackColor = Canvas;
        Font = Normal;
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = false;
        ShowIcon = true;
        ShowInTaskbar = true;
        var applicationIcon = LoadApplicationIcon();
        if (applicationIcon is not null)
            Icon = applicationIcon;
        AutoScaleMode = AutoScaleMode.Dpi;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

        BuildShell();
        BuildWifi();
        UpdateLastDeviceUi();
        Switch("wifi");
        Shown += (_, _) =>
        {
            Log("برنامه آماده است. برای شروع روی «اتصال گوشی» بزن.");
            if (_fullscreenEscape.IsAvailable)
                Log("راهنما: وقتی scrcpy تمام‌صفحه است، Esc به نمای پنجره‌ای برمی‌گرداند.");
        };
        FormClosing += (_, _) =>
        {
            _closing = true;
            _lifetime.Cancel();
        };
        FormClosed += (_, _) => _fullscreenEscape.Dispose();
    }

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

    private static void PaintSoftBorder(Control control, int radius = 16)
    {
        control.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = RoundedPath(new Rectangle(0, 0, control.Width, control.Height), radius);
            using var pen = new Pen(Border, 1f);
            e.Graphics.DrawPath(pen, path);
        };
    }

    // Network addresses, ports and pairing codes are deliberately LTR even in an RTL form.
    // The TextBox itself is borderless and is vertically centered inside InputFrame().
    // This avoids the native WinForms behaviour that can make text look stuck to the top
    // when a single-line TextBox is stretched by TableLayoutPanel / Windows DPI scaling.
    private static TextBox FieldInput(string placeholder) => new()
    {
        Dock = DockStyle.None,
        Anchor = AnchorStyles.Left | AnchorStyles.Right,
        RightToLeft = RightToLeft.No,
        TextAlign = HorizontalAlignment.Left,
        Font = new Font("Segoe UI", 10.5f),
        PlaceholderText = placeholder,
        Margin = Padding.Empty,
        BorderStyle = BorderStyle.None,
        BackColor = Surface,
        ForeColor = Ink,
        AutoSize = true
    };

    private static Control InputFrame(TextBox box)
    {
        var frame = new Panel
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Height = 38,
            Margin = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.No,
            Cursor = Cursors.IBeam
        };

        box.Dock = DockStyle.None;
        box.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        box.BorderStyle = BorderStyle.None;
        box.Margin = Padding.Empty;
        box.AutoSize = true;

        void PositionTextBox()
        {
            const int horizontalInset = 9;
            int preferredHeight = Math.Max(20, box.PreferredHeight);
            int top = Math.Max(1, (frame.ClientSize.Height - preferredHeight) / 2);
            int width = Math.Max(10, frame.ClientSize.Width - (horizontalInset * 2));
            box.SetBounds(horizontalInset, top, width, preferredHeight);
        }

        frame.Controls.Add(box);
        frame.Resize += (_, _) => PositionTextBox();
        frame.Click += (_, _) => box.Focus();
        frame.Paint += (_, e) =>
        {
            using var pen = new Pen(Border, 1f);
            var rect = new Rectangle(0, 0, Math.Max(0, frame.Width - 1), Math.Max(0, frame.Height - 1));
            e.Graphics.DrawRectangle(pen, rect);
        };

        PositionTextBox();
        return frame;
    }

    private static Label TextLabel(string text, bool title = false) => new()
    {
        Text = text,
        AutoSize = false,
        Dock = DockStyle.Fill,
        RightToLeft = RightToLeft.Yes,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = title ? Ink : Muted,
        Font = title ? Heading : Normal
    };

    private static Button Action(string text, bool primary = false)
    {
        var baseColor = primary ? Accent : AccentSoft;
        var hoverColor = primary ? AccentHover : Color.FromArgb(224, 233, 252);
        var button = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            AutoSize = false,
            Height = primary ? 48 : 42,
            Width = 178,
            Margin = new Padding(0, 0, 10, 4),
            Cursor = Cursors.Hand,
            BackColor = baseColor,
            ForeColor = primary ? Color.White : Accent,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            TabStop = true
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(30, 64, 175) : Color.FromArgb(214, 226, 250);
        button.MouseEnter += (_, _) => button.BackColor = hoverColor;
        button.MouseLeave += (_, _) => button.BackColor = baseColor;
        Round(button, 10);
        return button;
    }

    private static Button ChoiceButton(string title, string subtitle, bool primary)
    {
        var button = Action(title + Environment.NewLine + subtitle, primary);
        button.Height = 92;
        button.Width = 270;
        button.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        button.TextAlign = ContentAlignment.MiddleCenter;
        Round(button, 14);
        return button;
    }

    private void BuildShell()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 3,
            ColumnCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No,
            BackColor = Canvas
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        Controls.Add(root);

        var header = new Panel
        {
            BackColor = Navy,
            Dock = DockStyle.Fill,
            Padding = new Padding(30, 0, 30, 0)
        };
        var headerGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            RightToLeft = RightToLeft.No,
            Margin = Padding.Empty
        };
        headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));

        var brand = new Label
        {
            Dock = DockStyle.Fill,
            Text = "MOBILE CONNECTOR",
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 17.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        };
        var subtitle = new Label
        {
            Dock = DockStyle.Fill,
            Text = "اتصال گوشی اندروید با کابل یا Wi‑Fi",
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = Color.FromArgb(202, 214, 233),
            Font = new Font("Segoe UI", 9.8f, FontStyle.Regular)
        };
        headerGrid.Controls.Add(brand, 0, 0);
        headerGrid.Controls.Add(subtitle, 1, 0);
        header.Controls.Add(headerGrid);
        root.Controls.Add(header, 0, 0);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 2,
            ColumnCount = 1,
            Margin = Padding.Empty,
            BackColor = Canvas
        };
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.Controls.Add(content, 0, 1);
        content.Controls.Add(_pageHost, 0, 0);

        var logOuter = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Canvas,
            Padding = new Padding(24, 4, 24, 8)
        };
        var logBox = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(250, 251, 253),
            Padding = new Padding(14, 5, 14, 8)
        };
        Round(logBox, 11);
        PaintSoftBorder(logBox, 11);

        var logToggle = new Button
        {
            Text = "جزئیات عملیات  ▾",
            Dock = DockStyle.Top,
            Height = 32,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(250, 251, 253),
            ForeColor = Muted,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight,
            RightToLeft = RightToLeft.Yes,
            Cursor = Cursors.Hand,
            TabStop = false
        };
        logToggle.FlatAppearance.BorderSize = 0;
        logToggle.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 252);
        logToggle.FlatAppearance.MouseDownBackColor = Color.FromArgb(239, 244, 250);

        bool logExpanded = false;
        _log.Visible = false;
        logToggle.Click += (_, _) =>
        {
            logExpanded = !logExpanded;
            _log.Visible = logExpanded;
            content.RowStyles[1].Height = logExpanded ? 138 : 48;
            logToggle.Text = logExpanded ? "جزئیات عملیات  ▴" : "جزئیات عملیات  ▾";
        };

        logBox.Controls.Add(_log);
        logBox.Controls.Add(logToggle);
        logOuter.Controls.Add(logBox);
        content.Controls.Add(logOuter, 0, 1);

        var footer = new Panel
        {
            BackColor = Surface,
            Dock = DockStyle.Fill,
            Padding = new Padding(22, 0, 22, 0)
        };
        var footerGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            RightToLeft = RightToLeft.No,
            Margin = Padding.Empty
        };
        footerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        footerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        footerGrid.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "Mobile Connector  •  v" + Application.ProductVersion,
            ForeColor = Color.FromArgb(145, 155, 170),
            Font = Small,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        footerGrid.Controls.Add(_status, 1, 0);
        footer.Controls.Add(footerGrid);
        root.Controls.Add(footer, 0, 2);
    }

    private void Switch(string key)
    {
        _pageHost.Controls.Clear();
        _pageHost.Controls.Add(_pages[key]);
    }

    private static Control Field(string label, TextBox box)
    {
        var field = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 2,
            ColumnCount = 1,
            Margin = new Padding(7, 0, 7, 0),
            RightToLeft = RightToLeft.Yes
        };
        field.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        field.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        field.Controls.Add(new Label
        {
            Text = label,
            Dock = DockStyle.Fill,
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        }, 0, 0);
        field.Controls.Add(InputFrame(box), 0, 1);
        return field;
    }

    private static Control ChoiceField(string label, ComboBox input)
    {
        var field = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 2,
            ColumnCount = 1,
            Margin = new Padding(7, 0, 7, 0),
            RightToLeft = RightToLeft.Yes
        };
        field.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        field.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        field.Controls.Add(new Label
        {
            Text = label,
            Dock = DockStyle.Fill,
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        }, 0, 0);

        var frame = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(6, 4, 6, 4),
            BackColor = Surface,
            Margin = Padding.Empty
        };
        frame.Paint += (_, e) =>
        {
            using var pen = new Pen(Border, 1f);
            e.Graphics.DrawRectangle(pen, new Rectangle(0, 0, Math.Max(0, frame.Width - 1), Math.Max(0, frame.Height - 1)));
        };
        input.Dock = DockStyle.Fill;
        frame.Controls.Add(input);
        field.Controls.Add(frame, 0, 1);
        return field;
    }

    private static Control NumericField(string label, NumericUpDown input)
    {
        var field = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 2,
            ColumnCount = 1,
            Margin = new Padding(7, 0, 7, 0),
            RightToLeft = RightToLeft.Yes
        };
        field.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        field.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        field.Controls.Add(new Label
        {
            Text = label,
            Dock = DockStyle.Fill,
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        }, 0, 0);

        var frame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 3, 6, 3), BackColor = Surface, Margin = Padding.Empty };
        frame.Paint += (_, e) =>
        {
            using var pen = new Pen(Border, 1f);
            e.Graphics.DrawRectangle(pen, new Rectangle(0, 0, Math.Max(0, frame.Width - 1), Math.Max(0, frame.Height - 1)));
        };
        input.Dock = DockStyle.Fill;
        input.BorderStyle = BorderStyle.None;
        frame.Controls.Add(input);
        field.Controls.Add(frame, 0, 1);
        return field;
    }

    private static FlowLayoutPanel Actions(params Control[] buttons)
    {
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            RightToLeft = RightToLeft.No,
            Margin = Padding.Empty,
            AutoScroll = true,
            Padding = new Padding(0, 4, 0, 0)
        };
        panel.Controls.AddRange(buttons);
        return panel;
    }

    private static Form ModernDialog(string title, Size size)
    {
        return new Form
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            ClientSize = size,
            Font = Normal,
            BackColor = Canvas,
            ForeColor = Ink,
            RightToLeft = RightToLeft.Yes,
            RightToLeftLayout = true
        };
    }

    private static Panel CardPanel(Padding? padding = null, int radius = 16, Color? backColor = null)
    {
        var panel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = backColor ?? Surface,
            Padding = padding ?? new Padding(18),
            Margin = new Padding(0),
            RightToLeft = RightToLeft.Yes
        };
        Round(panel, radius);
        PaintSoftBorder(panel, radius);
        return panel;
    }

    private static Label CardHeading(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        RightToLeft = RightToLeft.Yes,
        ForeColor = Ink,
        Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
        AutoSize = false
    };

    private static Label CardHint(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        RightToLeft = RightToLeft.Yes,
        ForeColor = Muted,
        Font = new Font("Segoe UI", 9.3f),
        AutoSize = false
    };

    private void BuildWifi()
    {
        var host = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 3,
            RightToLeft = RightToLeft.No,
            Margin = Padding.Empty,
            BackColor = Canvas,
            Padding = new Padding(24, 18, 24, 14)
        };
        host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 14));
        host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72));
        host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 14));
        host.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 456));
        host.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        _pages["wifi"] = host;

        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Surface,
            Margin = Padding.Empty,
            Padding = new Padding(42, 24, 42, 24),
            RightToLeft = RightToLeft.Yes
        };
        Round(card, 18);
        PaintSoftBorder(card, 18);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 7,
            RightToLeft = RightToLeft.Yes,
            Margin = Padding.Empty,
            BackColor = Surface
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        layout.Controls.Add(new Label
        {
            Text = "گوشی‌ات را وصل کن",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 19.5f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes
        }, 0, 0);
        layout.Controls.Add(new Label
        {
            Text = "اتصال، کنترل موس و کیبورد، کیفیت تصویر و عیب‌یابی از همین صفحه در دسترس است.",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 9.7f),
            RightToLeft = RightToLeft.Yes
        }, 0, 1);
        layout.Controls.Add(new Label
        {
            Text = "●  آماده برای اتصال",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Success,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes
        }, 0, 2);

        _lastDeviceLabel = new Label
        {
            Text = "آخرین گوشی: ثبت نشده",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(108, 123, 145),
            Font = new Font("Segoe UI", 9.1f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes
        };
        layout.Controls.Add(_lastDeviceLabel, 0, 3);

        var connect = Action("اتصال گوشی", true);
        connect.Width = 260;
        connect.Height = 52;
        connect.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
        connect.Click += async (_, _) => await Safe(ChooseConnectionAndMirror);

        var buttonHost = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(0, 6, 0, 6)
        };
        buttonHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        buttonHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 270));
        buttonHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        connect.Dock = DockStyle.Fill;
        connect.Margin = new Padding(5, 0, 5, 0);
        buttonHost.Controls.Add(connect, 1, 0);
        layout.Controls.Add(buttonHost, 0, 4);

        _reconnectButton = Action("اتصال مجدد");
        _reconnectButton.Dock = DockStyle.Fill;
        _reconnectButton.Margin = new Padding(6, 3, 6, 3);
        _reconnectButton.Click += async (_, _) => await Safe(ReconnectLastDeviceAsync);

        var settings = Action("تنظیمات");
        settings.Dock = DockStyle.Fill;
        settings.Margin = new Padding(6, 3, 6, 3);
        settings.Click += (_, _) => SafeSync(ShowScrcpySettingsDialog);

        var diagnostics = Action("عیب‌یابی");
        diagnostics.Dock = DockStyle.Fill;
        diagnostics.Margin = new Padding(6, 3, 6, 3);
        diagnostics.Click += async (_, _) => await Safe(ShowDiagnosticsAsync, "●  در حال بررسی ...");

        var tools = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes
        };
        tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.334f));
        tools.Controls.Add(_reconnectButton, 0, 0);
        tools.Controls.Add(settings, 1, 0);
        tools.Controls.Add(diagnostics, 2, 0);
        layout.Controls.Add(tools, 0, 5);

        layout.Controls.Add(new Label
        {
            Text = "آخرین گوشی و تنظیمات در پروفایل ویندوز ذخیره می‌شوند؛ کد Pairing ذخیره نمی‌شود.",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(132, 145, 164),
            Font = new Font("Segoe UI", 8.8f),
            RightToLeft = RightToLeft.Yes
        }, 0, 6);

        card.Controls.Add(layout);
        host.Controls.Add(card, 1, 1);

    }

    private void UpdateLastDeviceUi()
    {
        if (_lastDeviceLabel is null || _reconnectButton is null) return;
        var last = _settings.LastDevice;
        if (last is null || string.IsNullOrWhiteSpace(last.Serial))
        {
            _lastDeviceLabel.Text = "آخرین گوشی: ثبت نشده";
            _reconnectButton.Enabled = false;
            return;
        }

        string model = string.IsNullOrWhiteSpace(last.Model) || last.Model == "—" ? "Android" : last.Model;
        string link = last.Link == "Wi-Fi" ? "Wi‑Fi" : last.Link;
        _lastDeviceLabel.Text = $"آخرین گوشی: {model}  •  {link}";
        _reconnectButton.Enabled = true;
    }

    private void ShowScrcpySettingsDialog()
    {
        using var dialog = ModernDialog("Mobile Connector | تنظیمات", new Size(920, 610));
        var pref = _settings.Scrcpy;

        var maxSize = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 4096,
            Increment = 160,
            Value = Math.Clamp(pref.MaxSize, 0, 4096),
            Dock = DockStyle.Fill,
            ThousandsSeparator = true,
            TextAlign = HorizontalAlignment.Left,
            RightToLeft = RightToLeft.No,
            Font = new Font("Segoe UI", 10.2f)
        };
        var bitrate = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 50,
            Value = Math.Clamp(pref.VideoBitRateMbps, 1, 50),
            Dock = DockStyle.Fill,
            TextAlign = HorizontalAlignment.Left,
            RightToLeft = RightToLeft.No,
            Font = new Font("Segoe UI", 10.2f)
        };
        var fps = new NumericUpDown
        {
            Minimum = 15,
            Maximum = 120,
            Increment = 5,
            Value = Math.Clamp(pref.MaxFps, 15, 120),
            Dock = DockStyle.Fill,
            TextAlign = HorizontalAlignment.Left,
            RightToLeft = RightToLeft.No,
            Font = new Font("Segoe UI", 10.2f)
        };

        CheckBox Option(string textValue, bool value) => new()
        {
            Text = textValue,
            Checked = value,
            AutoSize = true,
            Font = new Font("Segoe UI", 9.5f),
            ForeColor = Ink,
            RightToLeft = RightToLeft.Yes,
            Margin = new Padding(6, 5, 6, 5)
        };

        var fullscreen = Option("شروع تمام‌صفحه", pref.Fullscreen);
        var turnOff = Option("صفحه گوشی هنگام شروع اتصال خاموش شود", pref.TurnScreenOff);
        var stayAwake = Option("گوشی هنگام اتصال بیدار بماند", pref.StayAwake);
        var noAudio = Option("صدا منتقل نشود", pref.NoAudio);
        var autoReconnect = Option("اتصال مجدد خودکار", _settings.AutoReconnect);

        string[] modifierValues = { "rctrl", "lctrl", "ralt", "lalt", "rsuper", "lsuper" };
        string[] modifierLabels =
        {
            "Right Ctrl",
            "Left Ctrl",
            "Right Alt",
            "Left Alt",
            "Right Windows",
            "Left Windows"
        };
        var shortcutModifier = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Surface,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 10f),
            RightToLeft = RightToLeft.No
        };
        shortcutModifier.Items.AddRange(modifierLabels.Cast<object>().ToArray());
        int modifierIndex = Array.FindIndex(modifierValues, value => value.Equals(pref.ShortcutModifier, StringComparison.OrdinalIgnoreCase));
        shortcutModifier.SelectedIndex = modifierIndex >= 0 ? modifierIndex : 0;

        int selectedProfile = pref.ControlProfile switch
        {
            "Normal" => 0,
            "Desktop" => 2,
            _ => 1
        };

        var profileDescription = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 9.2f),
            Padding = new Padding(10, 0, 10, 0)
        };

        var profileButtons = new List<Button>();
        string[] profileTitles = { "معمولی", "پیشنهادی", "دسکتاپ" };
        string[] profileSubtitles =
        {
            "سازگاری بیشتر با گوشی‌های قدیمی",
            "کیبورد دقیق‌تر + موس راحت",
            "موس و کیبورد مثل سخت‌افزار واقعی"
        };

        Button MakeProfileButton(int index)
        {
            var button = new Button
            {
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                Height = 68,
                Cursor = Cursors.Hand,
                Font = new Font("Segoe UI", 9.7f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleRight,
                Padding = new Padding(12, 0, 12, 0),
                RightToLeft = RightToLeft.Yes,
                Margin = new Padding(0, 0, 0, 8),
                TabStop = true
            };
            button.Click += (_, _) =>
            {
                selectedProfile = index;
                RefreshProfiles();
            };
            Round(button, 12);
            profileButtons.Add(button);
            return button;
        }

        void RefreshProfiles()
        {
            for (int i = 0; i < profileButtons.Count; i++)
            {
                bool selected = i == selectedProfile;
                var button = profileButtons[i];
                button.Text = (selected ? "✓  " : string.Empty) + profileTitles[i] + Environment.NewLine + profileSubtitles[i];
                button.BackColor = selected ? AccentSoft : Surface;
                button.ForeColor = selected ? Accent : Ink;
                button.FlatAppearance.BorderSize = 1;
                button.FlatAppearance.BorderColor = selected ? Accent : Border;
                button.FlatAppearance.MouseOverBackColor = selected ? Color.FromArgb(226, 236, 255) : Color.FromArgb(248, 250, 253);
                button.FlatAppearance.MouseDownBackColor = selected ? Color.FromArgb(218, 231, 255) : Color.FromArgb(242, 246, 251);
            }

            profileDescription.Text = selectedProfile switch
            {
                0 => "موس و کیبورد با روش استاندارد Android کنترل می‌شوند. اگر UHID روی گوشی خاصی مشکل داشت، این حالت را انتخاب کن.",
                2 => "کیبورد و موس هر دو مثل سخت‌افزار فیزیکی Android عمل می‌کنند. موس داخل پنجره گوشی Capture می‌شود و برای آزادکردنش از کلید میانبر استفاده می‌کنی.",
                _ => "برای استفاده روزمره بهترین انتخاب است: کیبورد با UHID برای تایپ بهتر، ولی موس عادی می‌ماند تا کلیک و جابه‌جایی روی ویندوز راحت باشد."
            };
        }

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(22, 18, 22, 18),
            BackColor = Canvas,
            RightToLeft = RightToLeft.Yes,
            Margin = Padding.Empty
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            BackColor = Canvas
        };
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        header.Controls.Add(TextLabel("تنظیمات", true), 0, 0);
        header.Controls.Add(TextLabel("کنترل گوشی، کیفیت تصویر و رفتار اتصال را بدون شلوغی تنظیم کن."), 0, 1);
        root.Controls.Add(header, 0, 0);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes,
            BackColor = Canvas
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47));

        // Left: mouse and keyboard. This is intentionally the largest, simplest section.
        var controlCard = CardPanel(new Padding(18), 16, Color.FromArgb(248, 250, 255));
        controlCard.Margin = new Padding(6, 0, 0, 0);
        var controlLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 7,
            Margin = Padding.Empty,
            BackColor = Color.Transparent,
            RightToLeft = RightToLeft.Yes
        };
        controlLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        controlLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        controlLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        controlLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        controlLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        controlLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        controlLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        controlLayout.Controls.Add(CardHeading("موس و کیبورد"), 0, 0);
        controlLayout.Controls.Add(CardHint("فقط یکی را انتخاب کن. برای اکثر استفاده‌ها «پیشنهادی» مناسب‌تر است."), 0, 1);
        controlLayout.Controls.Add(MakeProfileButton(0), 0, 2);
        controlLayout.Controls.Add(MakeProfileButton(1), 0, 3);
        controlLayout.Controls.Add(MakeProfileButton(2), 0, 4);
        controlLayout.Controls.Add(profileDescription, 0, 5);

        var modifierArea = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 60,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes
        };
        modifierArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        modifierArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        modifierArea.Controls.Add(new Label
        {
            Text = "کلید میانبر scrcpy",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes,
            Padding = new Padding(4, 0, 4, 0)
        }, 0, 0);
        var modifierFrame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 7, 6, 7), BackColor = Surface, Margin = new Padding(0, 7, 0, 7) };
        modifierFrame.Paint += (_, e) =>
        {
            using var pen = new Pen(Border, 1f);
            e.Graphics.DrawRectangle(pen, new Rectangle(0, 0, Math.Max(0, modifierFrame.Width - 1), Math.Max(0, modifierFrame.Height - 1)));
        };
        modifierFrame.Controls.Add(shortcutModifier);
        modifierArea.Controls.Add(modifierFrame, 1, 0);
        controlLayout.Controls.Add(modifierArea, 0, 6);
        controlCard.Controls.Add(controlLayout);
        content.Controls.Add(controlCard, 0, 0);

        // Right: quality and connection behaviour in two compact cards.
        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 0, 6, 0),
            BackColor = Canvas,
            RightToLeft = RightToLeft.Yes
        };
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 52));

        var qualityCard = CardPanel(new Padding(16), 16);
        qualityCard.Margin = new Padding(0, 0, 0, 6);
        var qualityLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.Yes
        };
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        qualityLayout.Controls.Add(CardHeading("کیفیت تصویر"), 0, 0);
        qualityLayout.Controls.Add(CardHint("مقادیر فعلی برای اکثر شبکه‌ها مناسب‌اند."), 0, 1);
        var numeric = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            RightToLeft = RightToLeft.Yes,
            Margin = Padding.Empty
        };
        numeric.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        numeric.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        numeric.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.334f));
        numeric.Controls.Add(NumericField("اندازه", maxSize), 0, 0);
        numeric.Controls.Add(NumericField("Mbps", bitrate), 1, 0);
        numeric.Controls.Add(NumericField("FPS", fps), 2, 0);
        qualityLayout.Controls.Add(numeric, 0, 2);

        var presets = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = new Padding(0, 7, 0, 0),
            BackColor = Surface
        };
        Button Preset(string title)
        {
            var b = Action(title);
            b.Height = 34;
            b.Width = 94;
            b.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            b.Margin = new Padding(4, 0, 4, 0);
            return b;
        }
        var balanced = Preset("متعادل");
        var high = Preset("کیفیت بالا");
        var light = Preset("کم‌مصرف");
        balanced.Click += (_, _) => { maxSize.Value = 0; bitrate.Value = 8; fps.Value = 60; };
        high.Click += (_, _) => { maxSize.Value = 0; bitrate.Value = 16; fps.Value = 60; };
        light.Click += (_, _) => { maxSize.Value = 1280; bitrate.Value = 4; fps.Value = 30; };
        presets.Controls.Add(balanced);
        presets.Controls.Add(high);
        presets.Controls.Add(light);
        qualityLayout.Controls.Add(presets, 0, 3);
        qualityCard.Controls.Add(qualityLayout);
        right.Controls.Add(qualityCard, 0, 0);

        var behaviorCard = CardPanel(new Padding(16), 16);
        behaviorCard.Margin = new Padding(0, 6, 0, 0);
        var behaviorLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.Yes
        };
        behaviorLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        behaviorLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        behaviorLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        behaviorLayout.Controls.Add(CardHeading("رفتار اتصال"), 0, 0);
        behaviorLayout.Controls.Add(CardHint("این گزینه‌ها از اتصال بعدی اعمال می‌شوند."), 0, 1);
        var options = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = false,
            RightToLeft = RightToLeft.Yes,
            Padding = new Padding(0, 3, 0, 0),
            BackColor = Surface
        };
        options.Controls.Add(fullscreen);
        options.Controls.Add(autoReconnect);
        options.Controls.Add(stayAwake);
        options.Controls.Add(noAudio);
        options.Controls.Add(turnOff);
        behaviorLayout.Controls.Add(options, 0, 2);
        behaviorCard.Controls.Add(behaviorLayout);
        right.Controls.Add(behaviorCard, 0, 1);
        content.Controls.Add(right, 1, 0);
        root.Controls.Add(content, 0, 1);

        RefreshProfiles();

        var save = Action("ذخیره", true); save.Width = 122;
        var defaults = Action("پیشنهادی"); defaults.Width = 118;
        var cancel = Action("انصراف"); cancel.Width = 105; cancel.DialogResult = DialogResult.Cancel;

        defaults.Click += (_, _) =>
        {
            selectedProfile = 1;
            shortcutModifier.SelectedIndex = 0;
            maxSize.Value = 0;
            bitrate.Value = 8;
            fps.Value = 60;
            fullscreen.Checked = false;
            turnOff.Checked = false;
            stayAwake.Checked = false;
            noAudio.Checked = false;
            autoReconnect.Checked = true;
            RefreshProfiles();
        };

        save.Click += (_, _) =>
        {
            pref.MaxSize = Decimal.ToInt32(maxSize.Value);
            pref.VideoBitRateMbps = Decimal.ToInt32(bitrate.Value);
            pref.MaxFps = Decimal.ToInt32(fps.Value);
            pref.Fullscreen = fullscreen.Checked;
            pref.TurnScreenOff = turnOff.Checked;
            pref.StayAwake = stayAwake.Checked;
            pref.NoAudio = noAudio.Checked;
            pref.ControlProfile = selectedProfile switch
            {
                0 => "Normal",
                2 => "Desktop",
                _ => "Professional"
            };
            pref.ShortcutModifier = modifierValues[Math.Max(0, shortcutModifier.SelectedIndex)];
            _settings.AutoReconnect = autoReconnect.Checked;
            pref.Normalize();
            AppSettingsStore.Save(_settings);
            Log($"تنظیمات ذخیره شد. Control={pref.ControlProfile}, MOD={pref.ShortcutModifier}");
            dialog.DialogResult = DialogResult.OK;
        };

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            BackColor = Canvas,
            RightToLeft = RightToLeft.No
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        footer.Controls.Add(new Label
        {
            Text = "F11: تمام‌صفحه   •   Esc: خروج از تمام‌صفحه",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.FromArgb(120, 133, 151),
            Font = new Font("Segoe UI", 8.9f),
            RightToLeft = RightToLeft.Yes
        }, 0, 0);
        footer.Controls.Add(Actions(save, defaults, cancel), 1, 0);
        root.Controls.Add(footer, 0, 2);

        dialog.Controls.Add(root);
        dialog.CancelButton = cancel;
        dialog.ShowDialog(this);
    }

    private async Task ShowDiagnosticsAsync()
    {
        string report = await DiagnosticsService.RunAsync(Runtime(), _lifetime.Token);
        var last = _settings.LastDevice;
        report += Environment.NewLine + Environment.NewLine + "=== Mobile Connector settings ===" + Environment.NewLine;
        report += "Auto reconnect: " + (_settings.AutoReconnect ? "On" : "Off") + Environment.NewLine;
        report += $"scrcpy: max-size={_settings.Scrcpy.MaxSize}, bitrate={_settings.Scrcpy.VideoBitRateMbps}M, max-fps={_settings.Scrcpy.MaxFps}, fullscreen={_settings.Scrcpy.Fullscreen}, screen-off={_settings.Scrcpy.TurnScreenOff}, stay-awake={_settings.Scrcpy.StayAwake}, no-audio={_settings.Scrcpy.NoAudio}, control={_settings.Scrcpy.ControlProfile}, shortcut-mod={_settings.Scrcpy.ShortcutModifier}" + Environment.NewLine;
        report += last is null ? "Last device: none" : $"Last device: {last.Model} | {last.Link} | {last.Serial}";

        using var dialog = ModernDialog("Mobile Connector | عیب‌یابی", new Size(820, 610));
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(18), BackColor = Canvas };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.Controls.Add(TextLabel("گزارش وضعیت ADB، scrcpy و دستگاه‌های متصل", true), 0, 0);
        var output = new TextBox
        {
            Text = report,
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            RightToLeft = RightToLeft.No,
            Font = new Font("Consolas", 9f),
            BackColor = Color.White,
            ForeColor = Ink
        };
        layout.Controls.Add(output, 0, 1);
        var copy = Action("کپی گزارش"); copy.Width = 130;
        copy.Click += (_, _) => { if (!string.IsNullOrEmpty(report)) Clipboard.SetText(report); };
        var save = Action("ذخیره گزارش"); save.Width = 135;
        save.Click += (_, _) =>
        {
            using var picker = new SaveFileDialog
            {
                Title = "ذخیره گزارش Mobile Connector",
                Filter = "Text file (*.txt)|*.txt|All files (*.*)|*.*",
                FileName = "MobileConnector-Diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt"
            };
            if (picker.ShowDialog(dialog) == DialogResult.OK) File.WriteAllText(picker.FileName, report);
        };
        var close = Action("بستن", true); close.Width = 100; close.DialogResult = DialogResult.OK;
        layout.Controls.Add(Actions(close, save, copy), 0, 2);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = close;
        dialog.CancelButton = close;
        dialog.ShowDialog(this);
    }

    private enum ConnectionMethodChoice { Cancel, Wifi, Usb }

    private ConnectionMethodChoice ShowConnectionMethodDialog()
    {
        using var dialog = ModernDialog("Mobile Connector | روش اتصال", new Size(700, 350));
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 4,
            ColumnCount = 1,
            Padding = new Padding(30, 24, 30, 22),
            RightToLeft = RightToLeft.Yes,
            BackColor = Canvas
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 118));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label
        {
            Text = "چطور می‌خواهی وصل شوی؟",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 18f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes
        }, 0, 0);
        layout.Controls.Add(new Label
        {
            Text = "روش اتصال را انتخاب کن؛ فقط همان مسیر اجرا می‌شود.",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Muted,
            Font = Normal,
            RightToLeft = RightToLeft.Yes
        }, 0, 1);

        ConnectionMethodChoice choice = ConnectionMethodChoice.Cancel;
        var choices = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, RightToLeft = RightToLeft.Yes, Margin = Padding.Empty };
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var wifi = ChoiceButton("Wi‑Fi (بی‌سیم)", "بدون کابل • مناسب استفاده روزمره", true);
        wifi.Dock = DockStyle.Fill;
        wifi.Margin = new Padding(9, 4, 9, 10);
        wifi.Click += (_, _) => { choice = ConnectionMethodChoice.Wifi; dialog.DialogResult = DialogResult.OK; };
        var usb = ChoiceButton("کابل USB", "سریع و مستقیم • بدون تنظیم شبکه", false);
        usb.Dock = DockStyle.Fill;
        usb.Margin = new Padding(9, 4, 9, 10);
        usb.Click += (_, _) => { choice = ConnectionMethodChoice.Usb; dialog.DialogResult = DialogResult.OK; };
        choices.Controls.Add(wifi, 0, 0);
        choices.Controls.Add(usb, 1, 0);
        layout.Controls.Add(choices, 0, 2);

        var cancel = Action("انصراف");
        cancel.Width = 112;
        cancel.Height = 38;
        cancel.DialogResult = DialogResult.Cancel;
        var cancelHost = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, Padding = new Padding(0, 12, 0, 0) };
        cancelHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        cancelHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 122));
        cancelHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        cancel.Dock = DockStyle.Fill;
        cancel.Margin = new Padding(5, 0, 5, 0);
        cancelHost.Controls.Add(cancel, 1, 0);
        layout.Controls.Add(cancelHost, 0, 3);

        dialog.Controls.Add(layout);
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK ? choice : ConnectionMethodChoice.Cancel;
    }

    private async Task ChooseConnectionAndMirror()
    {
        switch (ShowConnectionMethodDialog())
        {
            case ConnectionMethodChoice.Usb:
                await ConnectUsbPhoneAndMirror();
                break;
            case ConnectionMethodChoice.Wifi:
                await ConnectWifiPhoneAndMirror();
                break;
        }
    }

    private static IReadOnlyList<AppDialogHelpLink> UsbConnectionHelpLinks() => new[]
    {
        new AppDialogHelpLink(
            "راهنمای فعال‌کردن اشکال‌زدایی USB",
            "اشکال‌زدایی USB را چطور فعال کنم؟",
            "اشکال‌زدایی USB به Mobile Connector اجازه می‌دهد گوشی را از طریق ADB شناسایی کند.\n\n" +
            "مراحل معمول:\n" +
            "۱. تنظیمات گوشی را باز کنید.\n" +
            "۲. وارد «درباره تلفن» شوید و چند بار روی «شماره ساخت / Build number» بزنید تا گزینه‌های توسعه‌دهنده فعال شود.\n" +
            "۳. به «گزینه‌های توسعه‌دهنده / Developer options» بروید.\n" +
            "۴. «اشکال‌زدایی USB / USB debugging» را روشن کنید.\n\n" +
            "اگر مسیر منو در گوشی شما متفاوت است، داخل تنظیمات عبارت «USB debugging» یا «اشکال‌زدایی USB» را جستجو کنید."),
        new AppDialogHelpLink(
            "راهنمای تأیید اجازه اتصال",
            "اجازه اتصال را چطور تأیید کنم؟",
            "بعد از وصل‌کردن کابل و روشن‌کردن اشکال‌زدایی USB، ممکن است روی گوشی پیام «اجازه اشکال‌زدایی USB / Allow USB debugging» نمایش داده شود.\n\n" +
            "۱. قفل صفحه گوشی را باز کنید.\n" +
            "۲. پیام اجازه را پیدا کنید.\n" +
            "۳. گزینه «اجازه دادن / Allow» را بزنید.\n" +
            "۴. در صورت تمایل، «همیشه از این رایانه اجازه بده» را هم فعال کنید.\n\n" +
            "اگر پیام ظاهر نشد، کابل را یک بار جدا و وصل کنید یا اشکال‌زدایی USB را خاموش و دوباره روشن کنید.")
    };

    private static IReadOnlyList<AppDialogHelpLink> WifiConnectionHelpLinks() => new[]
    {
        new AppDialogHelpLink(
            "راهنمای فعال‌کردن اشکال‌زدایی بی‌سیم",
            "اشکال‌زدایی بی‌سیم را چطور فعال کنم؟",
            "برای اتصال بدون کابل، گوشی باید از قابلیت «اشکال‌زدایی بی‌سیم / Wireless debugging» پشتیبانی کند و این قابلیت روشن باشد.\n\n" +
            "مراحل معمول در Android 11 و جدیدتر:\n" +
            "۱. گوشی و رایانه را به یک شبکه Wi‑Fi وصل کنید.\n" +
            "۲. وارد «گزینه‌های توسعه‌دهنده / Developer options» شوید.\n" +
            "۳. «اشکال‌زدایی بی‌سیم / Wireless debugging» را روشن کنید.\n" +
            "۴. هنگام اتصال، صفحه گوشی را باز و قفل آن را باز نگه دارید.\n\n" +
            "اگر این گزینه را پیدا نمی‌کنید، داخل تنظیمات گوشی عبارت «Wireless debugging» یا «اشکال‌زدایی بی‌سیم» را جستجو کنید."),
        new AppDialogHelpLink(
            "راهنمای جفت‌سازی با کد",
            "جفت‌سازی بی‌سیم با کد چطور انجام می‌شود؟",
            "جفت‌سازی فقط برای ایجاد اعتماد اولیه بین گوشی و این رایانه است.\n\n" +
            "۱. در صفحه «اشکال‌زدایی بی‌سیم» گزینه «Pair device with pairing code / جفت‌سازی دستگاه با کد» را باز کنید.\n" +
            "۲. گوشی یک آدرس IP، پورت جفت‌سازی و کد شش‌رقمی نشان می‌دهد.\n" +
            "۳. همین سه مقدار را در Mobile Connector وارد کنید.\n" +
            "۴. کد موقتی است؛ اگر منقضی شد، یک کد تازه باز کنید.\n\n" +
            "نکته: پورت جفت‌سازی با پورت اتصال اصلی فرق دارد."),
        new AppDialogHelpLink(
            "راهنمای پیدا کردن پورت اتصال",
            "پورت اتصال بی‌سیم کجاست؟",
            "بعد از جفت‌سازی، برنامه معمولاً پورت اتصال را خودش پیدا می‌کند. فقط اگر کشف خودکار موفق نشود، باید آن را دستی وارد کنید.\n\n" +
            "۱. به صفحه اصلی «اشکال‌زدایی بی‌سیم / Wireless debugging» برگردید.\n" +
            "۲. مقدار «IP address & Port / آدرس IP و پورت» را پیدا کنید.\n" +
            "۳. پورت همین صفحه را وارد کنید؛ از پورت داخل پنجره Pairing استفاده نکنید.\n" +
            "۴. مطمئن شوید گوشی و رایانه هنوز روی یک شبکه Wi‑Fi هستند.\n\n" +
            "اگر شبکه مهمان یا قابلیت جداسازی دستگاه‌ها فعال باشد، ممکن است دو دستگاه همدیگر را نبینند.")
    };

    private static IReadOnlyList<AppDialogHelpLink>? ErrorHelpLinks(string message)
    {
        if (message.Contains("جفت", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("pair", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Wireless", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("بی‌سیم", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("mDNS", StringComparison.OrdinalIgnoreCase))
            return WifiConnectionHelpLinks();

        return null;
    }

    private static LinkLabel InlineHelpLink(string text) => new()
    {
        Text = "↗  " + text,
        Dock = DockStyle.Fill,
        AutoSize = false,
        TextAlign = ContentAlignment.MiddleLeft,
        RightToLeft = RightToLeft.Yes,
        LinkColor = Accent,
        ActiveLinkColor = AccentHover,
        VisitedLinkColor = Accent,
        Font = new Font("Segoe UI", 9.4f, FontStyle.Bold),
        Cursor = Cursors.Hand,
        Margin = Padding.Empty,
        Padding = new Padding(0, 2, 0, 2)
    };

    private static void ShowHelpPage(IWin32Window owner, AppDialogHelpLink help)
    {
        AppDialog.Show(owner, help.HelpTitle, help.HelpMessage, AppDialogKind.Information, "بستن");
    }

    private async Task ConnectUsbPhoneAndMirror()
    {
        var rt = Runtime();
        var devices = await AdbClient.DevicesAsync(rt, _lifetime.Token);
        var usbDevices = devices.Where(d => d.Link == "USB").ToList();
        bool usbPhonePresent = usbDevices.Count > 0 || await LooksLikePhoneConnectedByUsb();
        if (!usbPhonePresent)
        {
            AppDialog.Show(this,
                "اتصال با کابل انجام نشد",
                "گوشی از طریق کابل USB شناسایی نشد.\n\nبرای رفع مشکل:\n" +
                "۱. کابل را جدا کنید و دوباره وصل کنید.\n" +
                "۲. «اشکال‌زدایی USB» را فعال کنید — این گزینه اجازه می‌دهد برنامه گوشی را از طریق ADB شناسایی کند.\n" +
                "۳. «اجازه اتصال» را تأیید کنید — اگر پیام امنیتی روی گوشی آمد، گزینه «اجازه دادن» را بزنید.",
                AppDialogKind.Error,
                "بستن",
                helpLinks: UsbConnectionHelpLinks());
            return;
        }

        var readyUsb = usbDevices.Where(d => d.State == "device").ToList();
        if (readyUsb.Count == 0)
        {
            var answer = AppDialog.Show(this,
                "یک مرحله روی گوشی باقی مانده",
                "گوشی با کابل شناسایی شده، اما هنوز اجازه اتصال ADB را نداده است.\n\n" +
                "۲. «اشکال‌زدایی USB» باید روشن باشد.\n" +
                "۳. اگر پیام اجازه اتصال روی گوشی دیده می‌شود، گزینه «اجازه دادن» را بزنید.",
                AppDialogKind.Information,
                "دوباره بررسی کن",
                "انصراف",
                DialogResult.Retry,
                DialogResult.Cancel,
                UsbConnectionHelpLinks());
            if (answer != DialogResult.Retry) return;

            readyUsb = (await WaitForAuthorizedUsbDevices(rt, TimeSpan.FromSeconds(20))).ToList();
            if (readyUsb.Count == 0)
            {
                AppDialog.Show(this,
                    "هنوز اجازه اتصال داده نشده",
                    "گوشی هنوز برای ADB مجوز نداده است.\n\n" +
                    "«اشکال‌زدایی USB» و پیام «اجازه اتصال» روی گوشی را بررسی کنید و دوباره تلاش کنید.",
                    AppDialogKind.Warning,
                    "بستن",
                    helpLinks: UsbConnectionHelpLinks());
                return;
            }
        }

        var selectedUsb = ChooseDevice(readyUsb, "کابل USB");
        if (selectedUsb is null) return;
        await LaunchMirrorAsync(selectedUsb);
        Log("اتصال با کابل USB برقرار شد؛ نمایش گوشی آغاز شد: " + selectedUsb.Serial);
    }

    private async Task ConnectWifiPhoneAndMirror()
    {
        var rt = Runtime();
        var devices = await AdbClient.DevicesAsync(rt, _lifetime.Token);
        var connectedWifi = devices.Where(d => d.Link == "Wi-Fi" && d.State == "device").ToList();
        if (connectedWifi.Count > 0)
        {
            var selected = ChooseDevice(connectedWifi, "Wi-Fi");
            if (selected is null) return;
            await LaunchMirrorAsync(selected);
            Log("اتصال بی‌سیم از قبل برقرار بود؛ نمایش گوشی آغاز شد: " + selected.Serial);
            return;
        }

        var services = await AdbClient.MdnsServicesAsync(rt, _lifetime.Token);

        // Do not mirror the first mDNS hit. Connect every reachable paired endpoint first,
        // then let the user choose if more than one phone is available.
        var connectServices = services.Where(s => s.ServiceType == "connect").ToList();
        foreach (var service in connectServices)
            await TryConnectWifiEndpoint(service.Endpoint, mirror: false, attempts: 2);

        if (connectServices.Count > 0)
        {
            var discoveredWifi = (await AdbClient.DevicesAsync(rt, _lifetime.Token))
                .Where(d => d.Link == "Wi-Fi" && d.State == "device")
                .ToList();
            if (discoveredWifi.Count > 0)
            {
                var selected = ChooseDevice(discoveredWifi, "Wi-Fi");
                if (selected is null) return;
                await LaunchMirrorAsync(selected);
                Log("اتصال بی‌سیم برقرار شد؛ نمایش گوشی آغاز شد: " + selected.Serial);
                return;
            }
        }

        var pairingService = services.FirstOrDefault(s => s.ServiceType == "pairing");
        var pairRequest = ShowPairingDialog(pairingService?.Ip ?? string.Empty,
            pairingService?.Port.ToString() ?? string.Empty);
        if (pairRequest.Choice == PairingChoice.Cancel) return;

        if (pairRequest.Choice == PairingChoice.AlreadyPaired)
        {
            var knownConnect = services.FirstOrDefault(s => s.ServiceType == "connect" &&
                s.Ip.Equals(pairRequest.Ip, StringComparison.OrdinalIgnoreCase));
            var connectRequest = ShowConnectDialog(pairRequest.Ip, knownConnect?.Port.ToString() ?? string.Empty);
            if (!connectRequest.Accepted) return;
            string endpoint = AdbClient.Endpoint(connectRequest.Ip, connectRequest.Port);
            await ConnectWifiEndpointOrThrow(endpoint, mirror: true, attempts: 3);
            return;
        }

        string pairEndpoint = AdbClient.Endpoint(pairRequest.Ip, pairRequest.Port);
        string pairingCode = pairRequest.Code;
        var pairResult = await AdbClient.PairAsync(rt, pairEndpoint, pairingCode, _lifetime.Token);
        pairingCode = string.Empty;
        Log("Pair " + pairEndpoint + ": " + pairResult.Output);
        if (!pairResult.Ok || !pairResult.Output.Contains("successfully paired", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "جفت‌سازی بی‌سیم انجام نشد.\n\n" +
                "• در گوشی یک کد جفت‌سازی تازه باز کنید.\n" +
                "• آدرس IP، پورت جفت‌سازی و کد شش‌رقمی را دوباره بررسی کنید.\n" +
                "• مطمئن شوید گوشی و رایانه روی یک شبکه Wi‑Fi هستند.");

        Log("جفت‌سازی موفق بود؛ در حال پیدا کردن خودکار پورت اتصال ...");
        string? discoveredEndpoint = await WaitForConnectEndpoint(rt, pairRequest.Ip, TimeSpan.FromSeconds(12));
        if (!string.IsNullOrWhiteSpace(discoveredEndpoint) &&
            await TryConnectWifiEndpoint(discoveredEndpoint, mirror: true, attempts: 3))
            return;

        var fallbackConnect = ShowConnectDialog(pairRequest.Ip, string.Empty);
        if (!fallbackConnect.Accepted) return;
        await ConnectWifiEndpointOrThrow(AdbClient.Endpoint(fallbackConnect.Ip, fallbackConnect.Port), mirror: true, attempts: 3);
    }

    private async Task LaunchMirrorAsync(AndroidDevice device)
    {
        var rt = Runtime();
        var remembered = new LastDeviceSettings
        {
            Serial = device.Serial,
            Model = device.Model,
            Link = device.Link,
            Endpoint = device.Link == "Wi-Fi" ? device.Serial : null,
            LastConnectedUtc = DateTimeOffset.UtcNow
        };

        var previous = _settings.LastDevice;
        _settings.LastDevice = remembered;
        AppSettingsStore.Save(_settings);
        UpdateLastDeviceUi();
        try
        {
            await AdbClient.MirrorAsync(rt, device.Serial, _settings.Scrcpy, _lifetime.Token,
                info => HandleUnexpectedMirrorExitAsync(remembered, info),
                _fullscreenEscape.Track, _fullscreenEscape.Untrack);
        }
        catch
        {
            _settings.LastDevice = previous;
            AppSettingsStore.Save(_settings);
            UpdateLastDeviceUi();
            throw;
        }
    }

    private async Task ReconnectLastDeviceAsync()
    {
        if (_settings.LastDevice is null)
        {
            AppDialog.Show(this, "گوشی قبلی ثبت نشده",
                "اول یک بار از «اتصال گوشی» استفاده کن تا گوشی و روش اتصال ذخیره شود.",
                AppDialogKind.Information);
            return;
        }

        if (!await ReconnectLastDeviceCore(_settings.LastDevice, automatic: false))
            throw new InvalidOperationException(
                "اتصال مجدد انجام نشد.\n\n" +
                "اگر اتصال قبلی Wi‑Fi بوده، «اشکال‌زدایی بی‌سیم» و شبکه را بررسی کن. " +
                "اگر USB بوده، کابل و مجوز ADB را بررسی کن.");
    }

    private async Task<bool> ReconnectLastDeviceCore(LastDeviceSettings last, bool automatic)
    {
        var rt = Runtime();
        int attempts = automatic ? 3 : 2;

        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            _lifetime.Token.ThrowIfCancellationRequested();
            Log($"اتصال مجدد به {last.Model} ({attempt}/{attempts}) ...");

            var devices = await AdbClient.DevicesAsync(rt, _lifetime.Token);
            AndroidDevice? ready = devices.FirstOrDefault(d =>
                d.State == "device" && d.Serial.Equals(last.Serial, StringComparison.OrdinalIgnoreCase));

            if (ready is null && last.Link == "USB")
            {
                var sameModel = devices.Where(d => d.Link == "USB" && d.State == "device" &&
                    d.Model.Equals(last.Model, StringComparison.OrdinalIgnoreCase)).ToList();
                if (sameModel.Count == 1) ready = sameModel[0];
            }

            if (ready is not null)
            {
                await LaunchMirrorAsync(ready);
                Log("اتصال مجدد برقرار شد: " + ready.Serial);
                return true;
            }

            if (last.Link == "Wi-Fi")
            {
                var endpoints = new List<string>();
                if (!string.IsNullOrWhiteSpace(last.Endpoint)) endpoints.Add(last.Endpoint);

                try
                {
                    var services = await AdbClient.MdnsServicesAsync(rt, _lifetime.Token);
                    string? lastAddress = null;
                    if (!string.IsNullOrWhiteSpace(last.Endpoint) &&
                        AdbClient.TryGetEndpointAddress(last.Endpoint, out string address))
                        lastAddress = address;

                    foreach (var service in services.Where(s => s.ServiceType == "connect"))
                    {
                        if (lastAddress is not null && service.Ip.Equals(lastAddress, StringComparison.OrdinalIgnoreCase))
                            endpoints.Add(service.Endpoint);
                    }
                }
                catch (Exception ex)
                {
                    Log("mDNS در اتصال مجدد پاسخ نداد: " + ex.Message);
                }

                foreach (string endpoint in endpoints.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var result = await AdbClient.ConnectAsync(rt, endpoint, _lifetime.Token);
                    Log("Reconnect " + endpoint + ": " + result.Output);
                    if (!result.Ok || result.Output.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
                        result.Output.Contains("cannot", StringComparison.OrdinalIgnoreCase))
                        continue;

                    await Task.Delay(450, _lifetime.Token);
                    var afterConnect = await AdbClient.DevicesAsync(rt, _lifetime.Token);
                    var connected = afterConnect.FirstOrDefault(d => d.Link == "Wi-Fi" && d.State == "device" &&
                        d.Serial.Equals(endpoint, StringComparison.OrdinalIgnoreCase));
                    if (connected is null)
                    {
                        var sameModel = afterConnect.Where(d => d.Link == "Wi-Fi" && d.State == "device" &&
                            d.Model.Equals(last.Model, StringComparison.OrdinalIgnoreCase)).ToList();
                        if (sameModel.Count == 1) connected = sameModel[0];
                    }
                    if (connected is null) continue;

                    await LaunchMirrorAsync(connected);
                    Log("اتصال مجدد Wi‑Fi برقرار شد: " + connected.Serial);
                    return true;
                }
            }

            if (attempt < attempts)
                await Task.Delay(automatic ? 1300 : 700, _lifetime.Token);
        }

        return false;
    }

    private Task HandleUnexpectedMirrorExitAsync(LastDeviceSettings device, ProcessExitInfo info)
    {
        if (_closing || !_settings.AutoReconnect || IsDisposed || !IsHandleCreated)
            return Task.CompletedTask;

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            BeginInvoke(new Action(async () =>
            {
                try
                {
                    if (_closing || _autoReconnectInProgress || _working || !_settings.AutoReconnect)
                        return;
                    if (_settings.LastDevice is not null &&
                        !_settings.LastDevice.Serial.Equals(device.Serial, StringComparison.OrdinalIgnoreCase))
                        return;

                    _autoReconnectInProgress = true;
                    SetStatus("●  اتصال قطع شد؛ تلاش برای اتصال مجدد ...", Accent);
                    Log("scrcpy غیرمنتظره بسته شد (کد " + info.ExitCode + "). اتصال مجدد خودکار شروع شد.");

                    bool ok = await ReconnectLastDeviceCore(device, automatic: true);
                    if (ok)
                    {
                        SetStatus("●  اتصال مجدد برقرار شد", Success);
                    }
                    else
                    {
                        SetStatus("●  اتصال قطع است", Color.FromArgb(201, 61, 61));
                        Log("اتصال مجدد خودکار پس از ۳ تلاش موفق نشد.");
                    }
                }
                catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    SetStatus("●  اتصال قطع است", Color.FromArgb(201, 61, 61));
                    Log("Auto reconnect error: " + ex.Message);
                }
                finally
                {
                    _autoReconnectInProgress = false;
                    completion.TrySetResult(true);
                }
            }));
        }
        catch
        {
            completion.TrySetResult(true);
        }
        return completion.Task;
    }

    private AndroidDevice? ChooseDevice(IReadOnlyList<AndroidDevice> devices, string connectionName)
    {
        if (devices.Count == 1) return devices[0];

        using var dialog = ModernDialog("Mobile Connector | انتخاب گوشی", new Size(540, 190));
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(22), BackColor = Canvas };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(TextLabel("چند گوشی از طریق " + connectionName + " آماده هستند. گوشی موردنظر را انتخاب کن."), 0, 0);
        var combo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, RightToLeft = RightToLeft.No, Font = new Font("Segoe UI", 10.5f), FlatStyle = FlatStyle.Flat, BackColor = Surface, ForeColor = Ink };
        foreach (var d in devices) combo.Items.Add(d.Model + "  —  " + d.Serial);
        combo.SelectedIndex = 0;
        layout.Controls.Add(combo, 0, 1);
        var ok = Action("ادامه", true); ok.Width = 120; ok.DialogResult = DialogResult.OK;
        var cancel = Action("انصراف"); cancel.Width = 110; cancel.DialogResult = DialogResult.Cancel;
        layout.Controls.Add(Actions(ok, cancel), 0, 2);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK ? devices[combo.SelectedIndex] : null;
    }

    private async Task<bool> LooksLikePhoneConnectedByUsb()
    {
        const string script =
            "$ErrorActionPreference='SilentlyContinue'; " +
            "$d=Get-PnpDevice -PresentOnly | Where-Object { " +
            "($_.Class -eq 'WPD' -or $_.Class -eq 'AndroidUsbDeviceClass' -or " +
            "$_.FriendlyName -match 'Android|MTP|Samsung|Pixel|Xiaomi|Redmi|POCO|OnePlus|OPPO|vivo|Motorola|Huawei|Honor') " +
            "-and $_.InstanceId -like 'USB\\VID_*' } | Select-Object -First 1 -ExpandProperty InstanceId; " +
            "if($d){$d}";

        try
        {
            var result = await CommandRunner.RunAsync("powershell.exe",
                new[] { "-NoProfile", "-NonInteractive", "-Command", script }, TimeSpan.FromSeconds(6),
                cancellationToken: _lifetime.Token);
            return result.Ok && !string.IsNullOrWhiteSpace(result.Output);
        }
        catch
        {
            // PnP probing is only a UX hint. ADB remains the source of truth.
            return false;
        }
    }

    private async Task<IReadOnlyList<AndroidDevice>> WaitForAuthorizedUsbDevices(ToolRuntime runtime, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            var devices = await AdbClient.DevicesAsync(runtime, _lifetime.Token);
            var ready = devices.Where(d => d.Link == "USB" && d.State == "device").ToList();
            if (ready.Count > 0) return ready;
            await Task.Delay(650, _lifetime.Token);
        }
        return Array.Empty<AndroidDevice>();
    }

    private enum PairingChoice { Cancel, Pair, AlreadyPaired }

    private (PairingChoice Choice, string Ip, string Port, string Code) ShowPairingDialog(string initialIp, string initialPort)
    {
        using var dialog = ModernDialog("Mobile Connector | اطلاعات لازم برای اتصال", new Size(720, 440));

        var ip = FieldInput("192.168.137.2"); ip.Text = initialIp;
        var port = FieldInput("37123"); port.Text = initialPort; port.MaxLength = 5; port.MinimumSize = new Size(0, 32);
        var code = FieldInput("000000"); code.MaxLength = 6; code.UseSystemPasswordChar = true; code.MinimumSize = new Size(0, 32);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, ColumnCount = 1, Padding = new Padding(24), BackColor = Canvas };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(TextLabel("در گوشی «اشکال‌زدایی بی‌سیم» را روشن کنید و «جفت‌سازی دستگاه با کد» را باز کنید. اگر برنامه IP یا پورت را پیدا کرده باشد، از قبل پر شده است."), 0, 0);
        layout.Controls.Add(Field("آدرس IP گوشی", ip), 0, 1);
        var pairRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, RightToLeft = RightToLeft.Yes, Padding = new Padding(0, 4, 0, 4), Margin = Padding.Empty };
        pairRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        pairRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        pairRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        pairRow.Controls.Add(Field("پورت جفت‌سازی", port), 0, 0);
        pairRow.Controls.Add(Field("کد شش‌رقمی", code), 1, 0);
        layout.Controls.Add(pairRow, 0, 2);

        var pairHelp = InlineHelpLink("راهنمای جفت‌سازی بی‌سیم با کد");
        pairHelp.LinkClicked += (_, _) => ShowHelpPage(dialog, WifiConnectionHelpLinks()[1]);
        layout.Controls.Add(pairHelp, 0, 3);

        var showCode = new CheckBox { Text = "نمایش کد", AutoSize = true, ForeColor = Muted, RightToLeft = RightToLeft.Yes };
        showCode.CheckedChanged += (_, _) => code.UseSystemPasswordChar = !showCode.Checked;
        layout.Controls.Add(showCode, 0, 4);

        PairingChoice choice = PairingChoice.Cancel;
        var pair = Action("جفت‌سازی و ادامه", true); pair.Width = 180;
        pair.Click += (_, _) =>
        {
            try
            {
                _ = AdbClient.Endpoint(ip.Text, port.Text);
                if (!System.Text.RegularExpressions.Regex.IsMatch(code.Text.Trim(), @"^\d{6}$"))
                    throw new ArgumentException("کد جفت‌سازی باید ۶ رقم باشد.");
                choice = PairingChoice.Pair;
                dialog.DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                AppDialog.Show(dialog, "اطلاعات واردشده درست نیست", ex.Message, AppDialogKind.Warning, "بستن",
                    helpLinks: WifiConnectionHelpLinks());
            }
        };
        var already = Action("قبلاً جفت شده‌ام"); already.Width = 175;
        already.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(ip.Text))
            {
                AppDialog.Show(dialog, "آدرس IP لازم است", "آدرس IP گوشی را از صفحه «اشکال‌زدایی بی‌سیم» وارد کنید و دوباره ادامه دهید.",
                    AppDialogKind.Warning, "بستن", helpLinks: WifiConnectionHelpLinks());
                return;
            }
            choice = PairingChoice.AlreadyPaired;
            dialog.DialogResult = DialogResult.OK;
        };
        var cancel = Action("انصراف"); cancel.Width = 105; cancel.DialogResult = DialogResult.Cancel;
        layout.Controls.Add(Actions(pair, already, cancel), 0, 5);
        dialog.Controls.Add(layout);
        dialog.CancelButton = cancel;

        var result = dialog.ShowDialog(this);
        string codeValue = code.Text.Trim();
        code.Clear();
        if (result != DialogResult.OK) choice = PairingChoice.Cancel;
        return (choice, ip.Text.Trim(), port.Text.Trim(), codeValue);
    }

    private (bool Accepted, string Ip, string Port) ShowConnectDialog(string initialIp, string initialPort)
    {
        using var dialog = ModernDialog("Mobile Connector | پورت اتصال", new Size(620, 300));
        var ip = FieldInput("192.168.137.2"); ip.Text = initialIp;
        var port = FieldInput("41341"); port.Text = initialPort; port.MaxLength = 5;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1, Padding = new Padding(24), BackColor = Canvas };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(TextLabel("پورت اتصال خودکار پیدا نشد. آدرس IP و پورت را از صفحه اصلی «اشکال‌زدایی بی‌سیم» وارد کنید؛ این پورت با پورت جفت‌سازی فرق دارد."), 0, 0);
        var fields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, RightToLeft = RightToLeft.Yes };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        fields.Controls.Add(Field("آدرس IP گوشی", ip), 0, 0);
        fields.Controls.Add(Field("پورت اتصال", port), 1, 0);
        layout.Controls.Add(fields, 0, 1);
        layout.Controls.Add(TextLabel("این پنجره فقط وقتی باز می‌شود که برنامه نتواند پورت اتصال را خودش پیدا کند."), 0, 2);
        var portHelp = InlineHelpLink("پورت اتصال را از کجا پیدا کنم؟");
        portHelp.LinkClicked += (_, _) => ShowHelpPage(dialog, WifiConnectionHelpLinks()[2]);
        layout.Controls.Add(portHelp, 0, 3);
        bool accepted = false;
        var ok = Action("اتصال", true); ok.Width = 120;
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
                AppDialog.Show(dialog, "اطلاعات واردشده درست نیست", ex.Message, AppDialogKind.Warning, "بستن",
                    helpLinks: WifiConnectionHelpLinks());
            }
        };
        var cancel = Action("انصراف"); cancel.Width = 105; cancel.DialogResult = DialogResult.Cancel;
        layout.Controls.Add(Actions(ok, cancel), 0, 4);
        dialog.Controls.Add(layout);
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK) accepted = false;
        return (accepted, ip.Text.Trim(), port.Text.Trim());
    }

    private async Task<string?> WaitForConnectEndpoint(ToolRuntime runtime, string ip, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            var services = await AdbClient.MdnsServicesAsync(runtime, _lifetime.Token);
            var match = services.FirstOrDefault(s => s.ServiceType == "connect" &&
                s.Ip.Equals(ip, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match.Endpoint;
            await Task.Delay(700, _lifetime.Token);
        }
        return null;
    }

    private async Task ConnectWifiEndpointOrThrow(string endpoint, bool mirror, int attempts = 1)
    {
        if (await TryConnectWifiEndpoint(endpoint, mirror, attempts)) return;
        throw new InvalidOperationException(
            "اتصال بی‌سیم کامل نشد.\n\n" +
            "• «اشکال‌زدایی بی‌سیم» روی گوشی روشن باشد.\n" +
            "• گوشی و رایانه روی یک شبکه Wi‑Fi باشند.\n" +
            "• اگر پورت خواسته شد، پورت صفحه اصلی «اشکال‌زدایی بی‌سیم» را وارد کنید.");
    }

    private async Task<bool> TryConnectWifiEndpoint(string endpoint, bool mirror, int attempts = 1)
    {
        var rt = Runtime();
        CommandResult? lastResult = null;

        for (int attempt = 1; attempt <= Math.Max(1, attempts); attempt++)
        {
            lastResult = await AdbClient.ConnectAsync(rt, endpoint, _lifetime.Token);
            Log("Connect " + endpoint + " (" + attempt + "/" + Math.Max(1, attempts) + "): " + lastResult.Output);

            bool commandFailed = !lastResult.Ok ||
                lastResult.Output.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
                lastResult.Output.Contains("cannot", StringComparison.OrdinalIgnoreCase);

            if (!commandFailed)
            {
                for (int stateCheck = 0; stateCheck < 4; stateCheck++)
                {
                    var devices = await AdbClient.DevicesAsync(rt, _lifetime.Token);
                    var connected = devices.FirstOrDefault(d =>
                        d.Serial.Equals(endpoint, StringComparison.OrdinalIgnoreCase) && d.State == "device");
                    if (connected is not null)
                    {
                        if (mirror)
                        {
                            await LaunchMirrorAsync(connected);
                            Log("نمایش گوشی آغاز شد: " + connected.Serial);
                        }
                        return true;
                    }
                    await Task.Delay(350, _lifetime.Token);
                }
            }

            if (attempt < attempts) await Task.Delay(700, _lifetime.Token);
        }

        if (lastResult is not null) Log("اتصال خودکار به " + endpoint + " کامل نشد: " + lastResult.Output);
        return false;
    }

    private ToolRuntime Runtime() => _runtime ??= ToolRuntime.GetOrAsk(this) ?? throw new InvalidOperationException("پوشه scrcpy انتخاب نشده است.");

    private static string FriendlyErrorTitle(string message)
    {
        if (message.Contains("USB", StringComparison.OrdinalIgnoreCase) || message.Contains("کابل", StringComparison.OrdinalIgnoreCase))
            return "اتصال با کابل انجام نشد";
        if (message.Contains("جفت", StringComparison.OrdinalIgnoreCase) || message.Contains("pair", StringComparison.OrdinalIgnoreCase))
            return "جفت‌سازی انجام نشد";
        if (message.Contains("Wireless", StringComparison.OrdinalIgnoreCase) || message.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase) || message.Contains("بی‌سیم", StringComparison.OrdinalIgnoreCase))
            return "اتصال بی‌سیم انجام نشد";
        if (message.Contains("scrcpy", StringComparison.OrdinalIgnoreCase) || message.Contains("adb", StringComparison.OrdinalIgnoreCase) || message.Contains("ابزار", StringComparison.OrdinalIgnoreCase))
            return "ابزار اتصال آماده نیست";
        return "عملیات انجام نشد";
    }

    private void SetStatus(string text, Color color)
    {
        _status.Text = text;
        _status.ForeColor = color;
    }

    private async Task Safe(Func<Task> action, string busyText = "●  در حال اتصال ...")
    {
        if (_working) return;
        _working = true; UseWaitCursor = true; SetStatus(busyText, Accent);
        try { await action(); SetStatus("●  آماده", Success); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // The form is closing; do not show an error dialog for intentional cancellation.
        }
        catch (Exception ex)
        {
            SetStatus("●  خطا", Color.FromArgb(201, 61, 61));
            Log("ERROR: " + ex.Message);
            AppDialog.Show(this, FriendlyErrorTitle(ex.Message), ex.Message, AppDialogKind.Error, "بستن",
                helpLinks: ErrorHelpLinks(ex.Message));
        }
        finally { _working = false; UseWaitCursor = false; }
    }

    private void SafeSync(System.Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            Log("ERROR: " + ex.Message);
            AppDialog.Show(this, FriendlyErrorTitle(ex.Message), ex.Message, AppDialogKind.Error, "بستن",
                helpLinks: ErrorHelpLinks(ex.Message));
        }
    }

    private void Log(string message)
    {
        if (_log.IsDisposed) return;
        _log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
    }
}
