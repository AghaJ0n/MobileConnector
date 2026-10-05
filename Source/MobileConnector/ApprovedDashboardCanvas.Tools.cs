using System.Drawing;

namespace MRR.MobileConnector;

internal sealed partial class ApprovedDashboardCanvas
{
    private void DrawToolsCard(Graphics g, RectangleF r)
    {
        var card = new RectangleF(678, 660, 620, 259);
        Card(g, M(r, card.X, card.Y, card.Width, card.Height), White, Border, S(r, 16));

        Text(g, r, "⌁", new RectangleF(card.Right - 63, card.Y + 16, 34, 34),
            16f, FontStyle.Bold, Blue, false, StringAlignment.Center);
        Text(g, r, "وضعیت و ابزارها", new RectangleF(card.Right - 290, card.Y + 14, 215, 37),
            13.2f, FontStyle.Bold, Ink, true, StringAlignment.Far);

        DrawToolRow(g, r, card, 0, "ADB", "آماده است");
        DrawToolRow(g, r, card, 1, "scrcpy", "نسخه 4.1  -  آماده است");

        Card(g, M(r, card.X + 25, card.Bottom - 57, card.Width - 50, 42),
            Color.FromArgb(245, 249, 255), Color.Transparent, S(r, 10), 0);

        Text(g, r, "ⓘ", new RectangleF(card.X + 35, card.Bottom - 51, 35, 30),
            13f, FontStyle.Regular, Blue, false, StringAlignment.Center);
        Text(g, r, "همه چیز آماده است. برای شروع، روی دکمه «اتصال گوشی» کلیک کنید.",
            new RectangleF(card.X + 78, card.Bottom - 52, card.Width - 120, 32),
            8.8f, FontStyle.Regular, Muted, true, StringAlignment.Far);
    }

    private void DrawToolRow(Graphics g, RectangleF r, RectangleF card, int index, string name, string sub)
    {
        float top = card.Y + 63 + index * 67;
        Card(g, M(r, card.X + 24, top, card.Width - 48, 58),
            Color.FromArgb(253, 254, 255), Color.FromArgb(228, 235, 246), S(r, 9));

        using (var b = new SolidBrush(Green))
            g.FillEllipse(b, M(r, card.X + 42, top + 20, 18, 18));

        Text(g, r, name, new RectangleF(card.X + 74, top + 6, 140, 24),
            10.6f, FontStyle.Bold, Ink, false, StringAlignment.Near);
        Text(g, r, sub, new RectangleF(card.X + 74, top + 28, 280, 24),
            8.9f, FontStyle.Regular, Muted, true, StringAlignment.Near);

        Card(g, M(r, card.Right - 141, top + 11, 112, 36),
            Color.FromArgb(249, 252, 255), Color.FromArgb(203, 221, 246), S(r, 8));
        Text(g, r, "بررسی مجدد", new RectangleF(card.Right - 141, top + 11, 112, 36),
            8.8f, FontStyle.Bold, Blue, true, StringAlignment.Center);
    }
}
