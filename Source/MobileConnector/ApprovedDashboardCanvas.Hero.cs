using System.Drawing;
using System.Drawing.Drawing2D;

namespace MRR.MobileConnector;

internal sealed partial class ApprovedDashboardCanvas
{
    private void DrawBackground(Graphics g, RectangleF r)
    {
        using var b = new LinearGradientBrush(
            M(r, 0, 0, W, H),
            Color.FromArgb(250, 253, 255),
            Color.FromArgb(234, 245, 255), 90f);
        g.FillRectangle(b, M(r, 0, 0, W, H));

        using var haze = new SolidBrush(Color.FromArgb(55, 211, 233, 255));
        g.FillEllipse(haze, M(r, -100, -90, 500, 340));
        g.FillEllipse(haze, M(r, 960, 80, 500, 330));
    }

    private void DrawHero(Graphics g, RectangleF r)
    {
        DrawConnectionIllustration(g, r);

        if (_appIcon is not null)
            g.DrawImage(_appIcon, M(r, 1196, 24, 82, 82));

        Text(g, r, "اتصال اندروید به ویندوز",
            new RectangleF(806, 27, 374, 58),
            25.5f, FontStyle.Bold, Ink, true, StringAlignment.Far);

        Text(g, r, "اتصال، نمایش و کنترل گوشی روی ویندوز",
            new RectangleF(802, 88, 378, 38),
            11.7f, FontStyle.Regular, Muted, true, StringAlignment.Far);
    }

    private void DrawConnectionIllustration(Graphics g, RectangleF r)
    {
        using (var glow = new LinearGradientBrush(M(r, 25, 18, 520, 210),
                   Color.FromArgb(232, 246, 255), Color.FromArgb(250, 253, 255), 0f))
            g.FillEllipse(glow, M(r, 10, 5, 540, 230));

        using (var sh = new SolidBrush(Color.FromArgb(28, 22, 58, 100)))
            g.FillEllipse(sh, M(r, 65, 194, 128, 18));

        var phone = M(r, 77, 48, 98, 162);
        using (var body = new SolidBrush(Color.FromArgb(20, 31, 48)))
        using (var pp = Round(phone, S(r, 15)))
            g.FillPath(body, pp);
        var screen = M(r, 83, 55, 86, 147);
        using (var scr = new LinearGradientBrush(screen,
                   Color.FromArgb(28, 137, 250), Color.FromArgb(32, 210, 163), 90f))
        using (var sp = Round(screen, S(r, 10)))
            g.FillPath(scr, sp);
        using (var notch = new SolidBrush(Color.FromArgb(18, 32, 49)))
            g.FillRoundedRectangle(notch, M(r, 115, 59, 23, 5), S(r, 3));

        Text(g, r, "●", new RectangleF(104, 104, 43, 43), 20f, FontStyle.Bold,
            Color.White, false, StringAlignment.Center);
        using (var pen = new Pen(Color.White, S(r, 2)))
        {
            g.DrawLine(pen, M(r, 115, 114), M(r, 108, 104));
            g.DrawLine(pen, M(r, 136, 114), M(r, 143, 104));
        }

        using (var sh = new SolidBrush(Color.FromArgb(30, 22, 58, 100)))
            g.FillEllipse(sh, M(r, 263, 198, 295, 18));

        var lid = M(r, 285, 58, 250, 145);
        using (var dark = new SolidBrush(Color.FromArgb(27, 39, 54)))
        using (var lp = Round(lid, S(r, 7)))
            g.FillPath(dark, lp);
        var laptopScreen = M(r, 293, 67, 234, 127);
        using (var sb = new LinearGradientBrush(laptopScreen,
                   Color.FromArgb(37, 122, 242), Color.FromArgb(34, 92, 221), 35f))
            g.FillRectangle(sb, laptopScreen);

        using (var b1 = new SolidBrush(Color.FromArgb(145, 35, 198, 255)))
        using (var b2 = new SolidBrush(Color.FromArgb(120, 79, 128, 255)))
        using (var b3 = new SolidBrush(Color.FromArgb(100, 20, 81, 204)))
        {
            g.FillEllipse(b1, M(r, 333, 84, 122, 92));
            g.FillEllipse(b2, M(r, 385, 76, 105, 102));
            g.FillEllipse(b3, M(r, 358, 112, 150, 73));
        }
        using (var white = new Pen(Color.FromArgb(110, 226, 246, 255), S(r, 4)))
        {
            g.DrawArc(white, M(r, 336, 91, 137, 77), 205, 210);
            g.DrawArc(white, M(r, 366, 87, 112, 93), 18, 220);
        }

        using (var baseBrush = new LinearGradientBrush(M(r, 266, 198, 290, 20),
                   Color.FromArgb(210, 219, 229), Color.FromArgb(138, 152, 168), 90f))
        {
            var pts = new[] { M(r, 274, 195), M(r, 548, 195), M(r, 562, 211), M(r, 260, 211) };
            g.FillPolygon(baseBrush, pts);
        }

        if (_mode == Mode.Usb)
            DrawUsbLink(g, r);
        else
            DrawWifiLink(g, r);
    }

    private void DrawUsbLink(Graphics g, RectangleF r)
    {
        using var cable = new Pen(Color.FromArgb(62, 73, 88), S(r, 4))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        using var path = new GraphicsPath();
        var p0 = M(r, 175, 142);
        var p1 = M(r, 205, 142);
        var p2 = M(r, 204, 188);
        var p3 = M(r, 273, 188);
        path.AddBezier(p0, M(r, 188, 142), M(r, 204, 148), p1);
        path.AddBezier(p1, M(r, 204, 157), M(r, 203, 180), p2);
        path.AddBezier(p2, M(r, 217, 194), M(r, 252, 188), p3);
        g.DrawPath(cable, path);
        using var plug = new SolidBrush(Color.FromArgb(65, 75, 89));
        g.FillRectangle(plug, M(r, 171, 133, 13, 18));
    }

    private void DrawWifiLink(Graphics g, RectangleF r)
    {
        var c = M(r, 230, 128);
        Color wifi = Color.FromArgb(37, 137, 242);
        for (int i = 0; i < 3; i++)
        {
            float w = 92 - i * 25;
            float h = 70 - i * 19;
            using var pen = new Pen(Color.FromArgb(235 - i * 25, wifi), S(r, 6))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawArc(pen, new RectangleF(c.X - S(r, w / 2), c.Y - S(r, h / 2), S(r, w), S(r, h)), 205, 130);
        }
        using var dot = new SolidBrush(wifi);
        g.FillEllipse(dot, M(r, 222, 151, 16, 16));
    }

    private void DrawTopActions(Graphics g, RectangleF r)
    {
        DrawAction(g, r, new RectangleF(1097, 142, 201, 70), "اتصال گوشی", true, "↗");
        DrawAction(g, r, new RectangleF(904, 142, 185, 70), "اتصال مجدد", false, "⟳");
        DrawAction(g, r, new RectangleF(732, 142, 160, 70), "تنظیمات", false, "⚙");
        DrawAction(g, r, new RectangleF(568, 142, 153, 70), "عیب‌یابی", false, "⌕");
    }

    private void DrawAction(Graphics g, RectangleF r, RectangleF src, string label, bool primary, string icon)
    {
        var rect = M(r, src.X, src.Y, src.Width, src.Height);
        Card(g, rect,
            primary ? Blue : Color.FromArgb(248, 251, 255),
            primary ? Blue : Color.FromArgb(210, 225, 244),
            S(r, 11), S(r, 1));

        Color c = primary ? White : Blue;
        Text(g, r, icon,
            new RectangleF(src.Right - 50, src.Y + 13, 36, 44),
            20f, FontStyle.Regular, c, false, StringAlignment.Center);
        Text(g, r, label,
            new RectangleF(src.X + 14, src.Y + 11, src.Width - 66, 48),
            12.2f, FontStyle.Bold, c, true, StringAlignment.Center);
    }

    private void DrawStatus(Graphics g, RectangleF r)
    {
        Card(g, M(r, 31, 254, 1267, 101), White, Border, S(r, 16), S(r, 1));

        var status = ApprovedUiHost.GetField<Label>(_form, "_status");
        string statusText = (status?.Text ?? "●  آماده").Replace("●", string.Empty).Trim();
        if (statusText == "آماده") statusText = "آماده برای اتصال";

        Color statusColor = status?.ForeColor ?? Green;
        using (var dot = new SolidBrush(statusColor))
            g.FillEllipse(dot, M(r, 54, 293, 24, 24));

        Text(g, r, statusText, new RectangleF(92, 277, 390, 32),
            13.6f, FontStyle.Bold, statusColor, true, StringAlignment.Near);

        string hint = _busy ? "لطفاً تا پایان عملیات صبر کنید."
            : _mode == Mode.Wifi ? "ADB و scrcpy برای اتصال بی‌سیم آماده هستند."
            : "ADB و scrcpy آماده هستند.";
        Text(g, r, hint, new RectangleF(92, 311, 430, 28),
            9.6f, FontStyle.Regular, Muted, true, StringAlignment.Near);

        var settings = ApprovedUiHost.GetField<AppSettings>(_form, "_settings");
        string lastDevice = "آخرین گوشی: ثبت نشده";
        if (settings?.LastDevice is { } last && !string.IsNullOrWhiteSpace(last.Serial))
        {
            string model = string.IsNullOrWhiteSpace(last.Model) || last.Model == "—" ? "Android" : last.Model;
            string link = last.Link == "Wi-Fi" ? "Wi‑Fi" : last.Link;
            lastDevice = $"آخرین گوشی: {model}  •  {link}";
        }
        Text(g, r, lastDevice, new RectangleF(850, 280, 395, 45),
            10.3f, FontStyle.Regular, Muted, true, StringAlignment.Far);

        var phone = M(r, 1260, 285, 19, 37);
        using var pen = new Pen(Color.FromArgb(75, 96, 135), S(r, 2));
        using var path = Round(phone, S(r, 4));
        g.DrawPath(pen, path);
    }
}

internal static class GraphicsRoundRectExtensions
{
    internal static void FillRoundedRectangle(this Graphics g, Brush brush, RectangleF rect, float radius)
    {
        using var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        g.FillPath(brush, path);
    }
}
