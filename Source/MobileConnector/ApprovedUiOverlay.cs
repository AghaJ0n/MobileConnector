using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal static class ApprovedUiBootstrap
{
    private static bool _applied;

    [ModuleInitializer]
    internal static void Initialize()
    {
        Application.Idle += ApplyWhenReady;
    }

    private static void ApplyWhenReady(object? sender, EventArgs e)
    {
        if (_applied) return;
        var form = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
        if (form is null) return;

        _applied = true;
        Application.Idle -= ApplyWhenReady;
        ApprovedDashboard.Apply(form);
    }
}

internal static class ApprovedDashboard
{
    private static readonly Color Ink = Color.FromArgb(18, 35, 67);
    private static readonly Color Muted = Color.FromArgb(93, 111, 145);
    private static readonly Color Canvas = Color.FromArgb(242, 248, 255);
    private static readonly Color Surface = Color.White;
    private static readonly Color Border = Color.FromArgb(220, 229, 242);
    private static readonly Color Blue = Color.FromArgb(37, 99, 235);
    private static readonly Color BlueSoft = Color.FromArgb(244, 248, 255);
    private static readonly Color Green = Color.FromArgb(22, 163, 74);
    private static readonly Color GreenSoft = Color.FromArgb(243, 253, 247);

    private enum Mode { Usb, Wifi }

    internal static void Apply(MainForm form)
    {
        try
        {
            form.SuspendLayout();
            form.MinimumSize = new Size(1080, 720);
            form.Size = new Size(1280, 840);

            HideLegacyHeader(form);

            var pageHost = GetField<Panel>(form, "_pageHost");
            if (pageHost is null) return;

            pageHost.SuspendLayout();
            pageHost.Controls.Clear();
            pageHost.BackColor = Canvas;
            pageHost.Controls.Add(BuildDashboard(form));
            pageHost.ResumeLayout(true);
        }
        finally
        {
            form.ResumeLayout(true);
        }
    }

    private static void HideLegacyHeader(MainForm form)
    {
        var shell = form.Controls.OfType<TableLayoutPanel>().FirstOrDefault();
        if (shell is null || shell.RowCount < 3) return;

        var header = shell.GetControlFromPosition(0, 0);
        if (header is not null) header.Visible = false;
        shell.RowStyles[0].SizeType = SizeType.Absolute;
        shell.RowStyles[0].Height = 0;
    }

    private static Control BuildDashboard(MainForm form)
    {
        var settings = GetField<AppSettings>(form, "_settings") ?? new AppSettings();
        Mode mode = settings.LastDevice?.Link == "Wi-Fi" ? Mode.Wifi : Mode.Usb;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Canvas,
            Margin = Padding.Empty,
            Padding = new Padding(22, 14, 22, 10),
            RightToLeft = RightToLeft.No
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 184));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 52));

        var hero = new ConnectionHeroPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 9) };
        var usbCard = ConnectionCard(
            "اتصال از طریق USB",
            "گوشی را با کابل USB به کامپیوتر متصل کنید.\r\n\r\n۱  USB Debugging را در گوشی فعال کنید.\r\n۲  گوشی را با کابل USB وصل کنید.");
        var wifiCard = ConnectionCard(
            "اتصال از طریق Wi‑Fi",
            "با Wireless Debugging بدون کابل متصل شوید.\r\n\r\n۱  گوشی و کامپیوتر روی یک شبکه Wi‑Fi باشند.\r\n۲  در صورت نیاز Pairing را انجام دهید.");

        var connect = ActionButton("اتصال گوشی", true);
        var reconnect = ActionButton("اتصال مجدد");
        var settingsButton = ActionButton("تنظیمات");
        var diagnostics = ActionButton("عیب‌یابی");

        var lastDevice = new Label
        {
            Dock = DockStyle.Fill,
            Text = "آخرین گوشی: ثبت نشده",
            TextAlign = ContentAlignment.MiddleRight,
            RightToLeft = RightToLeft.Yes,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 9.4f, FontStyle.Bold)
        };
        var ready = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            RightToLeft = RightToLeft.Yes,
            ForeColor = Blue,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold)
        };

        SetField(form, "_reconnectButton", reconnect);
        SetField(form, "_lastDeviceLabel", lastDevice);
        InvokeVoid(form, "UpdateLastDeviceUi");

        var heroCard = Card(new Padding(14, 10, 14, 10));
        var heroGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            BackColor = Color.Transparent,
            RightToLeft = RightToLeft.No
        };
        heroGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
        heroGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
        heroGrid.Controls.Add(hero, 0, 0);

        var heroRight = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            BackColor = Color.Transparent,
            RightToLeft = RightToLeft.Yes
        };
        heroRight.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        heroRight.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        heroRight.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        heroRight.Controls.Add(new Label
        {
            Text = "اتصال اندروید به ویندوز",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            RightToLeft = RightToLeft.Yes,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 20f, FontStyle.Bold)
        }, 0, 0);
        heroRight.Controls.Add(new Label
        {
            Text = "اتصال، نمایش و کنترل گوشی روی ویندوز",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            RightToLeft = RightToLeft.Yes,
            ForeColor = Muted,
            Font = new Font("Segoe UI", 10f)
        }, 0, 1);

        var actions = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(0, 8, 0, 3),
            RightToLeft = RightToLeft.Yes
        };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23.33f));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23.33f));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23.34f));
        foreach (var button in new[] { connect, reconnect, settingsButton, diagnostics })
        {
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(5, 0, 5, 0);
        }
        actions.Controls.Add(connect, 0, 0);
        actions.Controls.Add(reconnect, 1, 0);
        actions.Controls.Add(settingsButton, 2, 0);
        actions.Controls.Add(diagnostics, 3, 0);
        heroRight.Controls.Add(actions, 0, 2);
        heroGrid.Controls.Add(heroRight, 1, 0);
        heroCard.Controls.Add(heroGrid);
        root.Controls.Add(heroCard, 0, 0);

        var statusCard = Card(new Padding(18, 4, 18, 4), 14);
        statusCard.Margin = new Padding(0, 0, 0, 9);
        var statusGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        statusGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        statusGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        statusGrid.Controls.Add(ready, 0, 0);
        statusGrid.Controls.Add(lastDevice, 1, 0);
        statusCard.Controls.Add(statusGrid);
        root.Controls.Add(statusCard, 0, 1);

        var choices = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(0, 0, 0, 9),
            RightToLeft = RightToLeft.No
        };
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        usbCard.Margin = new Padding(0, 0, 7, 0);
        wifiCard.Margin = new Padding(7, 0, 0, 0);
        choices.Controls.Add(usbCard, 0, 0);
        choices.Controls.Add(wifiCard, 1, 0);
        root.Controls.Add(choices, 0, 2);

        var bitrate = SummaryLabel();
        var fps = SummaryLabel();
        var fullscreen = SummaryLabel();
        var profile = SummaryLabel();

        var summaryCard = Card(new Padding(18));
        summaryCard.Margin = new Padding(0, 0, 7, 0);
        var summaryLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes
        };
        summaryLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        for (int i = 0; i < 4; i++) summaryLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
        summaryLayout.Controls.Add(Heading("تنظیمات فعلی"), 0, 0);
        summaryLayout.Controls.Add(bitrate, 0, 1);
        summaryLayout.Controls.Add(fps, 0, 2);
        summaryLayout.Controls.Add(fullscreen, 0, 3);
        summaryLayout.Controls.Add(profile, 0, 4);
        summaryCard.Controls.Add(summaryLayout);

        var toolsCard = Card(new Padding(18));
        toolsCard.Margin = new Padding(7, 0, 0, 0);
        var toolsLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes
        };
        toolsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        toolsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 36));
        toolsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 36));
        toolsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 28));
        toolsLayout.Controls.Add(Heading("وضعیت و ابزارها"), 0, 0);
        toolsLayout.Controls.Add(ToolLabel("●  ADB\r\n     آماده برای اتصال و شناسایی دستگاه"), 0, 1);
        toolsLayout.Controls.Add(ToolLabel("●  scrcpy\r\n     آماده برای نمایش و کنترل گوشی"), 0, 2);
        var checkTools = ActionButton("بررسی مجدد");
        checkTools.Dock = DockStyle.Fill;
        checkTools.Margin = new Padding(0, 4, 0, 0);
        toolsLayout.Controls.Add(checkTools, 0, 3);
        toolsCard.Controls.Add(toolsLayout);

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
        bottom.Controls.Add(summaryCard, 0, 0);
        bottom.Controls.Add(toolsCard, 1, 0);
        root.Controls.Add(bottom, 0, 3);

        void RefreshSummary()
        {
            var current = GetField<AppSettings>(form, "_settings") ?? settings;
            bitrate.Text = $"کیفیت ویدیو (Bitrate)                         {current.Scrcpy.VideoBitRateMbps} Mbps";
            fps.Text = $"حداکثر نرخ فریم (FPS)                         {current.Scrcpy.MaxFps}";
            fullscreen.Text = $"نمایش در تمام‌صفحه                         {(current.Scrcpy.Fullscreen ? "فعال" : "غیرفعال")}";
            string p = current.Scrcpy.ControlProfile switch
            {
                "Normal" => "معمولی",
                "Desktop" => "دسکتاپ",
                _ => "پیشنهادی"
            };
            profile.Text = $"پروفایل موس و کیبورد                         {p}";
        }

        void RefreshMode()
        {
            bool usb = mode == Mode.Usb;
            hero.WifiMode = !usb;
            StyleChoice(usbCard, usb, Blue, BlueSoft, "✓   اتصال از طریق USB");
            StyleChoice(wifiCard, !usb, Green, GreenSoft, "✓   اتصال از طریق Wi‑Fi");
            connect.Text = usb ? "اتصال گوشی با USB" : "اتصال گوشی با Wi‑Fi";
            ready.Text = usb ? "●  آماده برای اتصال با کابل USB" : "●  آماده برای اتصال بی‌سیم Wi‑Fi";
            ready.ForeColor = usb ? Blue : Green;
        }

        usbCard.Click += (_, _) => { mode = Mode.Usb; RefreshMode(); };
        wifiCard.Click += (_, _) => { mode = Mode.Wifi; RefreshMode(); };
        connect.Click += async (_, _) => await InvokeTaskWithUiError(form,
            mode == Mode.Usb ? "ConnectUsbPhoneAndMirror" : "ConnectWifiPhoneAndMirror");
        reconnect.Click += async (_, _) => await InvokeTaskWithUiError(form, "ReconnectLastDeviceAsync");
        settingsButton.Click += (_, _) =>
        {
            InvokeVoid(form, "ShowScrcpySettingsDialog");
            RefreshSummary();
        };
        diagnostics.Click += async (_, _) => await InvokeTaskWithUiError(form, "ShowDiagnosticsAsync");
        checkTools.Click += async (_, _) => await InvokeTaskWithUiError(form, "ShowDiagnosticsAsync");

        RefreshSummary();
        RefreshMode();
        return root;
    }

    private static Button ConnectionCard(string title, string body)
    {
        var b = new Button
        {
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            BackColor = Surface,
            ForeColor = Ink,
            Text = title + "\r\n\r\n" + body,
            TextAlign = ContentAlignment.MiddleCenter,
            RightToLeft = RightToLeft.Yes,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            Padding = new Padding(18),
            Cursor = Cursors.Hand,
            TabStop = true
        };
        b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.BorderColor = Border;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(248, 251, 255);
        Round(b, 16);
        return b;
    }

    private static void StyleChoice(Button button, bool selected, Color accent, Color selectedBack, string checkedTitle)
    {
        var lines = button.Text.Replace("✓   ", string.Empty).Split(new[] { "\r\n" }, StringSplitOptions.None);
        if (lines.Length > 0) lines[0] = selected ? checkedTitle : checkedTitle.Replace("✓   ", string.Empty);
        button.Text = string.Join("\r\n", lines);
        button.BackColor = selected ? selectedBack : Surface;
        button.ForeColor = selected ? accent : Ink;
        button.FlatAppearance.BorderSize = selected ? 2 : 1;
        button.FlatAppearance.BorderColor = selected ? accent : Border;
    }

    private static Panel Card(Padding padding, int radius = 16)
    {
        var panel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Surface,
            Padding = padding,
            Margin = Padding.Empty
        };
        Round(panel, radius);
        panel.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = RoundedPath(new Rectangle(0, 0, Math.Max(1, panel.Width - 1), Math.Max(1, panel.Height - 1)), radius);
            using var pen = new Pen(Border, 1f);
            e.Graphics.DrawPath(pen, path);
        };
        return panel;
    }

    private static Button ActionButton(string text, bool primary = false)
    {
        var button = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Blue : Color.FromArgb(247, 250, 255),
            ForeColor = primary ? Color.White : Blue,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            TabStop = true
        };
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = Color.FromArgb(209, 222, 242);
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(29, 78, 216) : Color.FromArgb(239, 245, 255);
        Round(button, 10);
        return button;
    }

    private static Label Heading(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        RightToLeft = RightToLeft.Yes,
        ForeColor = Ink,
        Font = new Font("Segoe UI", 11.5f, FontStyle.Bold)
    };

    private static Label SummaryLabel() => new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        RightToLeft = RightToLeft.Yes,
        ForeColor = Color.FromArgb(66, 82, 110),
        Font = new Font("Segoe UI", 9.3f),
        Padding = new Padding(6, 0, 6, 0)
    };

    private static Label ToolLabel(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        RightToLeft = RightToLeft.Yes,
        ForeColor = Green,
        Font = new Font("Segoe UI", 9.3f, FontStyle.Bold),
        Padding = new Padding(8, 4, 8, 4)
    };

    private static T? GetField<T>(MainForm form, string name) where T : class
    {
        return typeof(MainForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(form) as T;
    }

    private static void SetField(MainForm form, string name, object value)
    {
        typeof(MainForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(form, value);
    }

    private static void InvokeVoid(MainForm form, string method)
    {
        try
        {
            typeof(MainForm).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(form, null);
        }
        catch (TargetInvocationException ex)
        {
            MessageBox.Show(form, ex.InnerException?.Message ?? ex.Message, "MobileConnector", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static async Task InvokeTaskWithUiError(MainForm form, string method)
    {
        try
        {
            var result = typeof(MainForm).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(form, null);
            if (result is Task task) await task;
        }
        catch (TargetInvocationException ex)
        {
            MessageBox.Show(form, ex.InnerException?.Message ?? ex.Message, "MobileConnector", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(form, ex.Message, "MobileConnector", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static void Round(Control control, int radius)
    {
        void ApplyRegion()
        {
            if (control.Width <= 0 || control.Height <= 0) return;
            using var path = RoundedPath(new Rectangle(0, 0, control.Width, control.Height), radius);
            var old = control.Region;
            control.Region = new Region(path);
            old?.Dispose();
        }
        control.SizeChanged += (_, _) => ApplyRegion();
        ApplyRegion();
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

    private sealed class ConnectionHeroPanel : Panel
    {
        private bool _wifiMode;
        public bool WifiMode
        {
            get => _wifiMode;
            set { _wifiMode = value; Invalidate(); }
        }

        public ConnectionHeroPanel()
        {
            DoubleBuffered = true;
            BackColor = Color.Transparent;
            Margin = new Padding(0, 0, 16, 0);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w < 50 || h < 50) return;

            using var bg = new LinearGradientBrush(ClientRectangle, Color.FromArgb(247, 252, 255), Color.FromArgb(229, 242, 255), 0f);
            g.FillRectangle(bg, ClientRectangle);

            int phoneW = Math.Max(55, w / 6);
            int phoneH = Math.Min(h - 24, (int)(phoneW * 1.75));
            int phoneX = Math.Max(14, w / 16);
            int phoneY = (h - phoneH) / 2;
            using var phoneBody = new SolidBrush(Color.FromArgb(22, 34, 50));
            using var phoneScreen = new LinearGradientBrush(new Rectangle(phoneX + 5, phoneY + 7, phoneW - 10, phoneH - 14), Color.FromArgb(38, 150, 255), Color.FromArgb(20, 210, 153), 60f);
            using var phonePath = RoundedPath(new Rectangle(phoneX, phoneY, phoneW, phoneH), 12);
            g.FillPath(phoneBody, phonePath);
            using var screenPath = RoundedPath(new Rectangle(phoneX + 5, phoneY + 7, phoneW - 10, phoneH - 14), 8);
            g.FillPath(phoneScreen, screenPath);
            using var androidFont = new Font("Segoe UI Symbol", Math.Max(18, phoneW / 3f), FontStyle.Bold);
            using var white = new SolidBrush(Color.White);
            g.DrawString("♙", androidFont, white, phoneX + phoneW / 2f - androidFont.Size, phoneY + phoneH / 2f - androidFont.Size);

            int laptopX = w / 2;
            int laptopW = Math.Max(150, w - laptopX - 16);
            int laptopH = Math.Min(h - 40, (int)(laptopW * 0.55));
            int laptopY = (h - laptopH) / 2 - 2;
            using var dark = new SolidBrush(Color.FromArgb(24, 37, 54));
            var screenRect = new Rectangle(laptopX, laptopY, laptopW, Math.Max(70, laptopH - 18));
            g.FillRectangle(dark, screenRect);
            var inner = Rectangle.Inflate(screenRect, -6, -6);
            using var win = new LinearGradientBrush(inner, Color.FromArgb(45, 128, 246), Color.FromArgb(16, 91, 203), 35f);
            g.FillRectangle(win, inner);
            int baseY = screenRect.Bottom;
            using var baseBrush = new SolidBrush(Color.FromArgb(168, 180, 194));
            g.FillPolygon(baseBrush, new[]
            {
                new Point(laptopX - 10, baseY),
                new Point(laptopX + laptopW + 10, baseY),
                new Point(laptopX + laptopW - 2, baseY + 14),
                new Point(laptopX + 2, baseY + 14)
            });

            if (_wifiMode)
            {
                DrawWifi(g, phoneX + phoneW + 22, h / 2, Math.Max(36, w / 11));
            }
            else
            {
                using var cablePen = new Pen(Color.FromArgb(48, 58, 70), Math.Max(4, w / 120f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                var p1 = new Point(phoneX + phoneW, phoneY + phoneH - 22);
                var p2 = new Point(laptopX, baseY - 12);
                using var path = new GraphicsPath();
                path.AddBezier(p1, new Point(p1.X + 32, p1.Y + 8), new Point(p2.X - 55, p2.Y + 18), p2);
                g.DrawPath(cablePen, path);
            }
        }

        private static void DrawWifi(Graphics g, int cx, int cy, int radius)
        {
            using var pen = new Pen(Color.FromArgb(35, 135, 238), Math.Max(4, radius / 8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            for (int i = 0; i < 3; i++)
            {
                int r = radius - i * radius / 4;
                var rect = new Rectangle(cx - r, cy - r, r * 2, r * 2);
                g.DrawArc(pen, rect, 215, 110);
            }
            using var dot = new SolidBrush(Color.FromArgb(35, 135, 238));
            g.FillEllipse(dot, cx - 7, cy + radius / 2 - 3, 14, 14);
        }
    }
}
