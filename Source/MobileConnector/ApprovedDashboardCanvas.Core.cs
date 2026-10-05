using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal sealed partial class ApprovedDashboardCanvas : Control
{
    private const int W = 1298;
    private const int H = 919;

    private readonly MainForm _form;
    private readonly Bitmap? _appIcon;
    private readonly System.Windows.Forms.Timer _refreshTimer;

    private Mode _mode;
    private bool _busy;

    private enum Mode { Usb, Wifi }

    private static readonly Color Ink = Color.FromArgb(11, 31, 70);
    private static readonly Color Muted = Color.FromArgb(95, 115, 150);
    private static readonly Color Blue = Color.FromArgb(37, 99, 235);
    private static readonly Color BlueSoft = Color.FromArgb(245, 249, 255);
    private static readonly Color Green = Color.FromArgb(22, 163, 74);
    private static readonly Color GreenSoft = Color.FromArgb(245, 254, 248);
    private static readonly Color Canvas = Color.FromArgb(239, 247, 255);
    private static readonly Color Border = Color.FromArgb(220, 230, 244);
    private static readonly Color White = Color.White;

    internal ApprovedDashboardCanvas(MainForm form)
    {
        _form = form;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        BackColor = Canvas;
        TabStop = true;

        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw, true);

        try { _appIcon = form.Icon?.ToBitmap(); }
        catch { _appIcon = null; }

        var settings = ApprovedUiHost.GetField<AppSettings>(_form, "_settings");
        _mode = settings?.LastDevice?.Link == "Wi-Fi" ? Mode.Wifi : Mode.Usb;

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 600 };
        _refreshTimer.Tick += (_, _) => Invalidate();
        _refreshTimer.Start();

        Disposed += (_, _) =>
        {
            _refreshTimer.Stop();
            _refreshTimer.Dispose();
            _appIcon?.Dispose();
        };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var r = LogicalRect();

        e.Graphics.Clear(Canvas);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        e.Graphics.CompositingQuality = CompositingQuality.HighQuality;

        DrawBackground(e.Graphics, r);
        DrawHero(e.Graphics, r);
        DrawTopActions(e.Graphics, r);
        DrawStatus(e.Graphics, r);
        DrawConnectionCards(e.Graphics, r);
        DrawSettingsCard(e.Graphics, r);
        DrawToolsCard(e.Graphics, r);
    }

    private RectangleF LogicalRect()
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return RectangleF.Empty;
        double aspect = W / (double)H;
        double clientAspect = ClientSize.Width / (double)ClientSize.Height;

        if (clientAspect > aspect)
        {
            float h = ClientSize.Height;
            float w = (float)(h * aspect);
            return new RectangleF((ClientSize.Width - w) / 2f, 0, w, h);
        }

        float width = ClientSize.Width;
        float height = (float)(width / aspect);
        return new RectangleF(0, (ClientSize.Height - height) / 2f, width, height);
    }

    private static RectangleF M(RectangleF r, float x, float y, float w, float h)
    {
        float sx = r.Width / W, sy = r.Height / H;
        return new RectangleF(r.X + x * sx, r.Y + y * sy, w * sx, h * sy);
    }

    private static PointF M(RectangleF r, float x, float y)
    {
        float sx = r.Width / W, sy = r.Height / H;
        return new PointF(r.X + x * sx, r.Y + y * sy);
    }

    private static float S(RectangleF r, float value) => value * r.Width / W;

    private static GraphicsPath Round(RectangleF rect, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        var p = new GraphicsPath();
        p.AddArc(rect.X, rect.Y, d, d, 180, 90);
        p.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        p.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        p.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static void Card(Graphics g, RectangleF rect, Color fill, Color border, float radius, float width = 1f)
    {
        using var path = Round(rect, radius);
        using var b = new SolidBrush(fill);
        g.FillPath(b, path);
        if (width > 0)
        {
            using var p = new Pen(border, width);
            g.DrawPath(p, path);
        }
    }

    private static void Text(Graphics g, RectangleF r, string text, RectangleF src, float size,
        FontStyle style, Color color, bool rtl, StringAlignment align)
    {
        var rect = M(r, src.X, src.Y, src.Width, src.Height);
        float scale = r.Width / W;
        using var font = new Font("Segoe UI", Math.Max(7f, size * scale), style, GraphicsUnit.Point);
        using var brush = new SolidBrush(color);
        using var fmt = new StringFormat
        {
            Alignment = align,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = rtl ? StringFormatFlags.DirectionRightToLeft : 0
        };
        g.DrawString(text, font, brush, rect, fmt);
    }
}
