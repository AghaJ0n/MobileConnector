using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal sealed partial class ApprovedDashboard
{
    private Control BuildHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            BackColor = UiPalette.Canvas,
            RightToLeft = RightToLeft.No
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));

        var heroFrame = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 12, 0),
            BackColor = Color.FromArgb(233, 244, 255),
            BorderColor = Color.Transparent,
            Radius = 22,
            Padding = Padding.Empty
        };
        _hero.Dock = DockStyle.Fill;
        _hero.Margin = Padding.Empty;
        _hero.SizeMode = PictureBoxSizeMode.Zoom;
        _hero.BackColor = Color.FromArgb(233, 244, 255);
        heroFrame.Controls.Add(_hero);
        header.Controls.Add(heroFrame, 0, 0);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(12, 0, 0, 0),
            Padding = Padding.Empty,
            BackColor = UiPalette.Canvas,
            RightToLeft = RightToLeft.Yes
        };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var titleRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
        titleRow.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "اتصال اندروید به ویندوز",
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.BottomRight,
            ForeColor = UiPalette.Ink,
            Font = new Font("Segoe UI", 24f, FontStyle.Bold),
            Padding = new Padding(0, 0, 8, 0)
        }, 0, 0);

        var brandIcon = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            Margin = new Padding(10, 6, 0, 0),
            Image = _form.Icon?.ToBitmap()
        };
        titleRow.Controls.Add(brandIcon, 1, 0);
        right.Controls.Add(titleRow, 0, 0);

        right.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "اتصال، نمایش و کنترل گوشی روی ویندوز",
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.TopRight,
            ForeColor = UiPalette.Muted,
            Font = new Font("Segoe UI", 11.5f),
            Padding = new Padding(0, 4, 8, 0)
        }, 0, 1);

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 0),
            Margin = Padding.Empty,
            BackColor = UiPalette.Canvas,
            RightToLeft = RightToLeft.Yes
        };
        var connect = new UiButton("اتصال گوشی   🔗", true, 185);
        _reconnectButton = new UiButton("اتصال مجدد   ↻", false, 160);
        var settings = new UiButton("تنظیمات   ⚙", false, 145);
        var diagnostics = new UiButton("عیب‌یابی   🔧", false, 145);

        connect.Click += async (_, _) => await RunConnectionAsync();
        _reconnectButton.Click += async (_, _) => await InvokeSafeAsync("ReconnectLastDeviceAsync", "در حال اتصال مجدد ...");
        settings.Click += (_, _) => InvokeVoid("ShowScrcpySettingsDialog");
        diagnostics.Click += async (_, _) => await InvokeSafeAsync("ShowDiagnosticsAsync", "در حال بررسی ...");

        actions.Controls.Add(connect);
        actions.Controls.Add(_reconnectButton);
        actions.Controls.Add(settings);
        actions.Controls.Add(diagnostics);
        right.Controls.Add(actions, 0, 2);

        header.Controls.Add(right, 1, 0);
        return header;
    }

    private Control BuildStatusStrip()
    {
        var card = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            Radius = 18,
            BackColor = UiPalette.Surface,
            BorderColor = UiPalette.Border,
            Margin = Padding.Empty,
            Padding = new Padding(20, 10, 20, 10)
        };

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));

        var left = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        left.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
        left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        left.Controls.Add(new StatusDot { Dock = DockStyle.Fill, Margin = new Padding(0, 10, 8, 10) }, 0, 0);

        var statusText = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty
        };
        statusText.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        statusText.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        _readyTitle.Dock = DockStyle.Fill;
        _readyTitle.TextAlign = ContentAlignment.BottomLeft;
        _readyTitle.ForeColor = UiPalette.Green;
        _readyTitle.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
        _readyTitle.RightToLeft = RightToLeft.Yes;
        _readySub.Dock = DockStyle.Fill;
        _readySub.TextAlign = ContentAlignment.TopLeft;
        _readySub.ForeColor = UiPalette.Muted;
        _readySub.Font = new Font("Segoe UI", 9.5f);
        _readySub.RightToLeft = RightToLeft.Yes;
        statusText.Controls.Add(_readyTitle, 0, 0);
        statusText.Controls.Add(_readySub, 0, 1);
        left.Controls.Add(statusText, 1, 0);
        grid.Controls.Add(left, 0, 0);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
        _lastDevice.Dock = DockStyle.Fill;
        _lastDevice.TextAlign = ContentAlignment.MiddleRight;
        _lastDevice.RightToLeft = RightToLeft.Yes;
        _lastDevice.ForeColor = UiPalette.Muted;
        _lastDevice.Font = new Font("Segoe UI", 10.5f);
        right.Controls.Add(_lastDevice, 0, 0);
        right.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "▯",
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = UiPalette.Muted,
            Font = new Font("Segoe UI Symbol", 22f)
        }, 1, 0);
        grid.Controls.Add(right, 1, 0);

        card.Controls.Add(grid);
        return card;
    }

    private Control BuildSettingsCard()
    {
        var card = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 7, 0),
            Radius = 18,
            BackColor = UiPalette.Surface,
            BorderColor = UiPalette.Border,
            Padding = new Padding(18, 10, 18, 12)
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes
        };
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        for (int i = 0; i < 4; i++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
        grid.Controls.Add(SectionTitle("تنظیمات فعلی", "⚙"), 0, 0);
        grid.Controls.Add(SettingRow("کیفیت ویدیو (Bitrate)", _bitrateValue, "▣"), 0, 1);
        grid.Controls.Add(SettingRow("حداکثر نرخ فریم (FPS)", _fpsValue, "▭"), 0, 2);
        grid.Controls.Add(SettingRow("نمایش در تمام‌صفحه", _fullscreenValue, "⛶"), 0, 3);
        grid.Controls.Add(SettingRow("پروفایل موس و کیبورد", _profileValue, "◉"), 0, 4);
        card.Controls.Add(grid);
        return card;
    }

    private Control BuildToolsCard()
    {
        var card = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(7, 0, 0, 0),
            Radius = 18,
            BackColor = UiPalette.Surface,
            BorderColor = UiPalette.Border,
            Padding = new Padding(18, 10, 18, 12)
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes
        };
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
        grid.Controls.Add(SectionTitle("وضعیت و ابزارها", "ϟ"), 0, 0);
        grid.Controls.Add(ToolRow("ADB", "آماده است - ابزار اتصال و شناسایی دستگاه"), 0, 1);
        grid.Controls.Add(ToolRow("scrcpy", "آماده است - نمایش و کنترل گوشی"), 0, 2);

        var info = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            Radius = 11,
            BackColor = UiPalette.InfoSoft,
            BorderColor = Color.Transparent,
            Margin = new Padding(0, 7, 0, 0),
            Padding = new Padding(12, 0, 12, 0)
        };
        info.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "ⓘ   همه چیز آماده است. برای شروع، روی دکمه «اتصال گوشی» کلیک کنید.",
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = UiPalette.Muted,
            Font = new Font("Segoe UI", 9f)
        });
        grid.Controls.Add(info, 0, 3);
        card.Controls.Add(grid);
        return card;
    }

    private static Control SectionTitle(string text, string icon)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
        row.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = text,
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            ForeColor = UiPalette.Ink
        }, 0, 0);
        row.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = icon,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI Symbol", 16f, FontStyle.Bold),
            ForeColor = UiPalette.Blue
        }, 1, 0);
        return row;
    }

    private static Control SettingRow(string label, Label value, string icon)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No,
            Padding = new Padding(0, 1, 0, 1)
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 38));
        value.Dock = DockStyle.Fill;
        value.TextAlign = ContentAlignment.MiddleLeft;
        value.ForeColor = UiPalette.Muted;
        value.Font = new Font("Segoe UI", 9.5f);
        row.Controls.Add(value, 0, 0);
        row.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = label,
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = UiPalette.Muted,
            Font = new Font("Segoe UI", 9.5f)
        }, 1, 0);
        row.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = icon,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = UiPalette.Muted,
            Font = new Font("Segoe UI Symbol", 12f)
        }, 2, 0);
        row.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(232, 239, 250));
            e.Graphics.DrawLine(pen, 0, row.Height - 1, row.Width, row.Height - 1);
        };
        return row;
    }

    private Control ToolRow(string name, string details)
    {
        var row = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            Radius = 11,
            BackColor = Color.White,
            BorderColor = Color.FromArgb(225, 235, 248),
            Margin = new Padding(0, 2, 0, 5),
            Padding = new Padding(10, 4, 10, 4)
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
        grid.Controls.Add(new StatusDot { Dock = DockStyle.Fill, Margin = new Padding(4, 10, 5, 10) }, 0, 0);
        grid.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = name,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = UiPalette.Ink,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold)
        }, 1, 0);
        grid.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = details,
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = UiPalette.Muted,
            Font = new Font("Segoe UI", 8.6f)
        }, 2, 0);
        var check = new UiButton("بررسی مجدد", false, 108) { Height = 34, Margin = new Padding(5, 5, 0, 5), Font = new Font("Segoe UI", 8.6f) };
        check.Click += async (_, _) => await InvokeSafeAsync("ShowDiagnosticsAsync", "در حال بررسی ...");
        grid.Controls.Add(check, 3, 0);
        row.Controls.Add(grid);
        return row;
    }

}
