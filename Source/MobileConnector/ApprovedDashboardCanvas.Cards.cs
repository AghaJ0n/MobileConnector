using System.Drawing;

namespace MRR.MobileConnector;

internal sealed partial class ApprovedDashboardCanvas
{
    private void DrawConnectionCards(Graphics g, RectangleF r)
    {
        DrawConnectionCard(g, r, new RectangleF(31, 374, 631, 264), Mode.Usb);
        DrawConnectionCard(g, r, new RectangleF(678, 374, 620, 264), Mode.Wifi);
    }

    private void DrawConnectionCard(Graphics g, RectangleF r, RectangleF src, Mode mode)
    {
        bool selected = _mode == mode;
        Color accent = mode == Mode.Usb ? Blue : Green;
        Color fill = selected ? (mode == Mode.Usb ? BlueSoft : GreenSoft) : White;

        Card(g, M(r, src.X, src.Y, src.Width, src.Height),
            fill, selected ? accent : Border, S(r, 16), selected ? S(r, 2) : S(r, 1));

        float iconX = src.Right - 88;
        Card(g, M(r, iconX, src.Y + 24, 62, 62),
            mode == Mode.Usb ? Color.FromArgb(239, 245, 255) : Color.FromArgb(235, 252, 242),
            Color.Transparent, S(r, 13), 0);

        Text(g, r, mode == Mode.Usb ? "↕" : "●",
            new RectangleF(iconX, src.Y + 27, 62, 55),
            mode == Mode.Usb ? 22f : 18f, FontStyle.Bold, accent, false, StringAlignment.Center);

        Text(g, r, mode == Mode.Usb ? "اتصال از طریق USB" : "اتصال از طریق Wi‑Fi",
            new RectangleF(src.X + 155, src.Y + 28, src.Width - 255, 32),
            13.5f, FontStyle.Bold, Ink, true, StringAlignment.Far);

        Text(g, r,
            mode == Mode.Usb ? "گوشی را با کابل USB به کامپیوتر متصل کنید."
                             : "با واردکردن IP، به صورت بی‌سیم متصل شوید.",
            new RectangleF(src.X + 120, src.Y + 63, src.Width - 220, 29),
            9.5f, FontStyle.Regular, Muted, true, StringAlignment.Far);

        using (var pen = new Pen(Color.FromArgb(222, 231, 244), S(r, 1)))
            g.DrawLine(pen, M(r, src.X + 22, src.Y + 116), M(r, src.Right - 22, src.Y + 116));

        DrawStep(g, r, src, 1,
            mode == Mode.Usb ? "گزینه USB Debugging را در گوشی فعال کنید."
                             : "گوشی و کامپیوتر را به یک شبکه Wi‑Fi متصل کنید.", mode);
        DrawStep(g, r, src, 2,
            mode == Mode.Usb ? "گوشی را با کابل USB به کامپیوتر وصل کنید."
                             : "در صورت نیاز Pairing را انجام دهید.", mode);

        var radio = M(r, src.X + 22, src.Y + 28, 36, 36);
        using var rp = new Pen(selected ? accent : Color.FromArgb(147, 164, 195), S(r, 2));
        g.DrawEllipse(rp, radio);
        if (selected)
        {
            using var rb = new SolidBrush(accent);
            g.FillEllipse(rb, M(r, src.X + 27, src.Y + 33, 26, 26));
            Text(g, r, "✓", new RectangleF(src.X + 26, src.Y + 31, 28, 28),
                11f, FontStyle.Bold, White, false, StringAlignment.Center);
        }
    }

    private void DrawStep(Graphics g, RectangleF r, RectangleF card, int number, string text, Mode mode)
    {
        float y = card.Y + (number == 1 ? 149 : 195);
        Color accent = mode == Mode.Usb ? Blue : Green;
        using (var b = new SolidBrush(mode == Mode.Usb
            ? Color.FromArgb(226, 237, 255) : Color.FromArgb(224, 249, 233)))
            g.FillEllipse(b, M(r, card.Right - 72, y + 4, 34, 34));

        Text(g, r, number.ToString(), new RectangleF(card.Right - 72, y + 2, 34, 36),
            10.2f, FontStyle.Bold, accent, false, StringAlignment.Center);
        Text(g, r, text, new RectangleF(card.X + 80, y, card.Width - 175, 40),
            9.5f, FontStyle.Regular, Color.FromArgb(69, 92, 133), true, StringAlignment.Far);
    }

    private void DrawSettingsCard(Graphics g, RectangleF r)
    {
        var card = new RectangleF(31, 660, 631, 259);
        Card(g, M(r, card.X, card.Y, card.Width, card.Height), White, Border, S(r, 16));

        Text(g, r, "⚙", new RectangleF(card.Right - 63, card.Y + 16, 34, 34),
            16f, FontStyle.Bold, Blue, false, StringAlignment.Center);
        Text(g, r, "تنظیمات فعلی", new RectangleF(card.Right - 270, card.Y + 14, 190, 37),
            13.2f, FontStyle.Bold, Ink, true, StringAlignment.Far);

        var settings = ApprovedUiHost.GetField<AppSettings>(_form, "_settings");
        int bitrate = settings?.Scrcpy.VideoBitRateMbps ?? 8;
        int fps = settings?.Scrcpy.MaxFps ?? 60;
        bool fullscreen = settings?.Scrcpy.Fullscreen ?? false;
        string profile = settings?.Scrcpy.ControlProfile switch
        {
            "Normal" => "معمولی",
            "Desktop" => "دسکتاپ",
            _ => "پیشنهادی"
        };

        DrawSettingRow(g, r, card, 0, "کیفیت ویدیو (Bitrate)", $"{bitrate} Mbps", "▣");
        DrawSettingRow(g, r, card, 1, "حداکثر نرخ فریم (FPS)", fps.ToString(), "▭");
        DrawSettingRow(g, r, card, 2, "نمایش در تمام‌صفحه", fullscreen ? "فعال" : "غیرفعال", "⌗");
        DrawSettingRow(g, r, card, 3, "پروفایل موس و کیبورد", profile, "◉");
    }

    private void DrawSettingRow(Graphics g, RectangleF r, RectangleF card, int index,
        string label, string value, string icon)
    {
        float top = card.Y + 60 + index * 46;
        if (index > 0)
        {
            using var pen = new Pen(Color.FromArgb(230, 236, 247), S(r, 1));
            g.DrawLine(pen, M(r, card.X + 23, top), M(r, card.Right - 23, top));
        }

        Text(g, r, icon, new RectangleF(card.Right - 65, top + 5, 30, 30),
            11f, FontStyle.Regular, Color.FromArgb(75, 96, 135), false, StringAlignment.Center);
        Text(g, r, label, new RectangleF(card.X + 220, top + 4, card.Width - 310, 34),
            9.3f, FontStyle.Regular, Color.FromArgb(69, 92, 133), true, StringAlignment.Far);
        Text(g, r, value, new RectangleF(card.X + 60, top + 4, 165, 34),
            9.2f, FontStyle.Regular, Color.FromArgb(69, 92, 133), false, StringAlignment.Near);
    }
}
