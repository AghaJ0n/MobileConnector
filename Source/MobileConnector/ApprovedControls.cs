using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal sealed class ConnectionCard : RoundedPanel
{
    internal enum Kind { Usb, Wifi }

    private readonly Kind _kind;
    private readonly SelectionIndicator _indicator;
    private bool _selected;

    internal event EventHandler? SelectedByUser;

    internal bool IsSelected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            ApplyStyle();
        }
    }

    internal ConnectionCard(Kind kind)
    {
        _kind = kind;
        Radius = 17;
        Padding = new Padding(18, 13, 18, 14);
        Cursor = Cursors.Hand;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 77));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var top = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));

        _indicator = new SelectionIndicator
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 10, 8, 10)
        };
        top.Controls.Add(_indicator, 0, 0);

        var text = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes
        };
        text.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        text.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        text.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = kind == Kind.Usb ? "اتصال از طریق USB" : "اتصال از طریق Wi‑Fi",
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.BottomRight,
            ForeColor = UiPalette.Ink,
            Font = new Font("Segoe UI", 13f, FontStyle.Bold)
        }, 0, 0);
        text.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = kind == Kind.Usb ? "گوشی را با کابل USB به کامپیوتر متصل کنید." : "با واردکردن IP، به صورت بی‌سیم متصل شوید.",
            RightToLeft = RightToLeft.Yes,
            TextAlign = ContentAlignment.TopRight,
            ForeColor = UiPalette.Muted,
            Font = new Font("Segoe UI", 9.3f)
        }, 0, 1);
        top.Controls.Add(text, 1, 0);
        top.Controls.Add(new ConnectionGlyph(kind) { Dock = DockStyle.Fill, Margin = new Padding(8, 3, 0, 3) }, 2, 0);
        layout.Controls.Add(top, 0, 0);

        var separator = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(223, 234, 248), Margin = Padding.Empty };
        layout.Controls.Add(separator, 0, 1);

        var steps = new RoundedPanel
        {
            Dock = DockStyle.Fill,
            Radius = 11,
            BorderColor = Color.Transparent,
            BackColor = kind == Kind.Usb ? Color.FromArgb(244, 248, 255) : Color.FromArgb(242, 252, 247),
            Margin = new Padding(0, 11, 0, 0),
            Padding = new Padding(12, 5, 12, 5)
        };
        var stepGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        stepGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stepGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
        stepGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        stepGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        string s1 = kind == Kind.Usb ? "گزینه USB Debugging را در گوشی فعال کنید." : "گوشی و کامپیوتر را به یک شبکه Wi‑Fi متصل کنید.";
        string s2 = kind == Kind.Usb ? "گوشی را با کابل USB به کامپیوتر وصل کنید." : "IP گوشی را وارد کرده و متصل شوید.";
        stepGrid.Controls.Add(StepText(s1), 0, 0);
        stepGrid.Controls.Add(new StepBadge("1", kind), 1, 0);
        stepGrid.Controls.Add(StepText(s2), 0, 1);
        stepGrid.Controls.Add(new StepBadge("2", kind), 1, 1);
        steps.Controls.Add(stepGrid);
        layout.Controls.Add(steps, 0, 2);
        Controls.Add(layout);

        WireClick(this);
        ApplyStyle();
    }

    private static Label StepText(string text) => new()
    {
        Dock = DockStyle.Fill,
        Text = text,
        RightToLeft = RightToLeft.Yes,
        TextAlign = ContentAlignment.MiddleRight,
        ForeColor = UiPalette.Muted,
        Font = new Font("Segoe UI", 9.1f)
    };

    private void WireClick(Control control)
    {
        control.Cursor = Cursors.Hand;
        control.Click += (_, _) => SelectedByUser?.Invoke(this, EventArgs.Empty);
        foreach (Control child in control.Controls) WireClick(child);
    }

    private void ApplyStyle()
    {
        Color accent = _kind == Kind.Usb ? UiPalette.Blue : UiPalette.Green;
        BackColor = _selected
            ? (_kind == Kind.Usb ? Color.FromArgb(247, 250, 255) : Color.FromArgb(246, 254, 249))
            : UiPalette.Surface;
        BorderColor = _selected ? accent : UiPalette.Border;
        BorderWidth = _selected ? 2f : 1f;
        _indicator.Checked = _selected;
        _indicator.Accent = accent;
        Invalidate();
    }
}

internal sealed class UiButton : Button
{
    private readonly Color _normal;
    private readonly Color _hover;
    private readonly int _radius = 11;

    internal UiButton(string text, bool primary, int width)
    {
        Text = text;
        Width = width;
        Height = 54;
        AutoSize = false;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = primary ? 0 : 1;
        FlatAppearance.BorderColor = UiPalette.Border;
        Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        Cursor = Cursors.Hand;
        RightToLeft = RightToLeft.Yes;
        Margin = new Padding(6, 0, 0, 0);
        TabStop = true;
        _normal = primary ? UiPalette.Blue : Color.FromArgb(249, 252, 255);
        _hover = primary ? Color.FromArgb(26, 82, 210) : Color.FromArgb(240, 247, 255);
        BackColor = _normal;
        ForeColor = primary ? Color.White : UiPalette.Blue;
        FlatAppearance.MouseOverBackColor = _hover;
        FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(24, 70, 180) : Color.FromArgb(232, 242, 255);
        Resize += (_, _) => ApplyRegion();
        EnabledChanged += (_, _) => BackColor = Enabled ? _normal : Color.FromArgb(245, 247, 250);
        ApplyRegion();
    }

    private void ApplyRegion()
    {
        if (Width < 2 || Height < 2) return;
        using var path = DrawingUtil.RoundPath(new Rectangle(0, 0, Width, Height), _radius);
        Region?.Dispose();
        Region = new Region(path);
    }
}

internal class RoundedPanel : Panel
{
    internal int Radius { get; set; } = 16;
    internal Color BorderColor { get; set; } = UiPalette.Border;
    internal float BorderWidth { get; set; } = 1f;

    internal RoundedPanel()
    {
        DoubleBuffered = true;
        Resize += (_, _) => UpdateRegion();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 2 || Height < 2 || BorderColor == Color.Transparent || BorderWidth <= 0) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = DrawingUtil.RoundPath(new Rectangle(0, 0, Width, Height), Radius);
        using var pen = new Pen(BorderColor, BorderWidth) { Alignment = PenAlignment.Inset };
        e.Graphics.DrawPath(pen, path);
    }

    private void UpdateRegion()
    {
        if (Width < 2 || Height < 2) return;
        using var path = DrawingUtil.RoundPath(new Rectangle(0, 0, Width, Height), Radius);
        Region?.Dispose();
        Region = new Region(path);
    }
}

internal sealed class SelectionIndicator : Control
{
    internal bool Checked { get; set; }
    internal Color Accent { get; set; } = UiPalette.Blue;

    internal SelectionIndicator()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int size = Math.Min(34, Math.Min(Width - 4, Height - 4));
        var rect = new Rectangle((Width - size) / 2, (Height - size) / 2, size, size);
        using var pen = new Pen(Checked ? Accent : Color.FromArgb(159, 177, 207), Checked ? 2.4f : 1.8f);
        if (Checked)
        {
            using var fill = new SolidBrush(Accent);
            e.Graphics.FillEllipse(fill, rect);
            e.Graphics.DrawEllipse(Pens.White, Rectangle.Inflate(rect, -5, -5));
            using var checkPen = new Pen(Color.White, 2.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            Point a = new(rect.Left + size / 4, rect.Top + size / 2);
            Point b = new(rect.Left + size * 44 / 100, rect.Top + size * 68 / 100);
            Point c = new(rect.Left + size * 76 / 100, rect.Top + size * 32 / 100);
            e.Graphics.DrawLines(checkPen, new[] { a, b, c });
        }
        else e.Graphics.DrawEllipse(pen, rect);
    }
}

internal sealed class ConnectionGlyph : Control
{
    private readonly ConnectionCard.Kind _kind;

    internal ConnectionGlyph(ConnectionCard.Kind kind)
    {
        _kind = kind;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Color accent = _kind == ConnectionCard.Kind.Usb ? UiPalette.Blue : UiPalette.Green;
        Color soft = _kind == ConnectionCard.Kind.Usb ? Color.FromArgb(238, 245, 255) : Color.FromArgb(231, 251, 240);
        var rect = new Rectangle(2, 2, Math.Max(1, Width - 4), Math.Max(1, Height - 4));
        using (var path = DrawingUtil.RoundPath(rect, 14))
        using (var brush = new SolidBrush(soft)) e.Graphics.FillPath(brush, path);
        using var pen = new Pen(accent, 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (_kind == ConnectionCard.Kind.Wifi)
        {
            int cx = Width / 2;
            int cy = Height / 2 + 8;
            e.Graphics.DrawArc(pen, cx - 24, cy - 30, 48, 36, 205, 130);
            e.Graphics.DrawArc(pen, cx - 16, cy - 19, 32, 24, 205, 130);
            e.Graphics.DrawArc(pen, cx - 8, cy - 8, 16, 12, 205, 130);
            using var dot = new SolidBrush(accent);
            e.Graphics.FillEllipse(dot, cx - 3, cy + 4, 6, 6);
        }
        else
        {
            int cx = Width / 2;
            int top = Height / 2 - 24;
            int bottom = Height / 2 + 24;
            e.Graphics.DrawLine(pen, cx, bottom, cx, top + 8);
            e.Graphics.DrawLine(pen, cx, top + 8, cx - 10, top + 18);
            e.Graphics.DrawLine(pen, cx, top + 8, cx + 10, top + 18);
            e.Graphics.DrawLine(pen, cx, Height / 2 + 4, cx - 13, Height / 2 + 15);
            e.Graphics.DrawLine(pen, cx - 13, Height / 2 + 15, cx - 13, Height / 2 + 22);
            using var brush = new SolidBrush(accent);
            e.Graphics.FillEllipse(brush, cx - 17, Height / 2 + 20, 8, 8);
            e.Graphics.FillRectangle(brush, cx - 5, bottom - 4, 10, 8);
        }
    }
}

internal sealed class StepBadge : Control
{
    private readonly string _text;
    private readonly ConnectionCard.Kind _kind;

    internal StepBadge(string text, ConnectionCard.Kind kind)
    {
        _text = text;
        _kind = kind;
        DoubleBuffered = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int s = Math.Min(29, Math.Min(Width - 4, Height - 4));
        var rect = new Rectangle((Width - s) / 2, (Height - s) / 2, s, s);
        Color fill = _kind == ConnectionCard.Kind.Usb ? Color.FromArgb(228, 239, 255) : Color.FromArgb(220, 249, 232);
        Color ink = _kind == ConnectionCard.Kind.Usb ? UiPalette.Blue : UiPalette.Green;
        using var brush = new SolidBrush(fill);
        e.Graphics.FillEllipse(brush, rect);
        TextRenderer.DrawText(e.Graphics, _text, new Font("Segoe UI", 9f, FontStyle.Bold), rect, ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

internal sealed class StatusDot : Control
{
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int s = Math.Min(20, Math.Min(Width - 2, Height - 2));
        using var brush = new SolidBrush(UiPalette.Green);
        e.Graphics.FillEllipse(brush, (Width - s) / 2, (Height - s) / 2, s, s);
    }
}

internal static class DrawingUtil
{
    internal static GraphicsPath RoundPath(Rectangle bounds, int radius)
    {
        int r = Math.Max(2, Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2));
        int d = r * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d - 1, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d - 1, bounds.Bottom - d - 1, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d - 1, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
