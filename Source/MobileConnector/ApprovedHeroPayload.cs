using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal static class ApprovedHeroPayload
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("MCHERO01PAYLOAD!");
    private const int FooterSize = 16 + 8 + 8;

    internal static bool TryLoad(out Bitmap? usb, out Bitmap? wifi)
    {
        usb = null;
        wifi = null;
        try
        {
            using var stream = new FileStream(Application.ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length <= FooterSize) return false;
            stream.Position = stream.Length - FooterSize;
            using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
            if (!reader.ReadBytes(Magic.Length).SequenceEqual(Magic)) return false;
            long usbLength = reader.ReadInt64();
            long wifiLength = reader.ReadInt64();
            if (usbLength <= 0 || wifiLength <= 0 || usbLength > 4_000_000 || wifiLength > 4_000_000) return false;
            long start = stream.Length - FooterSize - usbLength - wifiLength;
            if (start < 0) return false;
            stream.Position = start;
            byte[] usbBytes = reader.ReadBytes(checked((int)usbLength));
            byte[] wifiBytes = reader.ReadBytes(checked((int)wifiLength));
            if (usbBytes.Length != usbLength || wifiBytes.Length != wifiLength) return false;
            usb = Decode(usbBytes);
            wifi = Decode(wifiBytes);
            return true;
        }
        catch
        {
            usb?.Dispose();
            wifi?.Dispose();
            usb = null;
            wifi = null;
            return false;
        }
    }

    private static Bitmap Decode(byte[] data)
    {
        using var ms = new MemoryStream(data, false);
        using var image = Image.FromStream(ms, true, true);
        return new Bitmap(image);
    }
}

internal static class HeroFallback
{
    internal static Bitmap Create(bool wifi)
    {
        var bmp = new Bitmap(555, 278);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.FromArgb(233, 244, 255));
        using var ink = new Pen(Color.FromArgb(16, 36, 62), 7f);
        using var blue = new SolidBrush(Color.FromArgb(40, 134, 235));
        using var cyan = new SolidBrush(Color.FromArgb(35, 191, 194));
        var phone = new Rectangle(42, 38, 82, 188);
        g.FillRectangle(cyan, phone);
        g.DrawRectangle(ink, phone);
        var screen = new Rectangle(256, 45, 235, 145);
        g.FillRectangle(blue, screen);
        g.DrawRectangle(ink, screen);
        using (var basePen = new Pen(Color.Gray, 10f)) g.DrawLine(basePen, 235, 207, 510, 207);
        g.FillRectangle(Brushes.LightGray, 272, 190, 206, 23);
        if (wifi)
        {
            using var p = new Pen(UiPalette.Blue, 9f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(p, 145, 80, 90, 70, 205, 130);
            g.DrawArc(p, 160, 100, 60, 46, 205, 130);
            g.FillEllipse(blue, 187, 145, 10, 10);
        }
        else
        {
            using var cable = new Pen(Color.FromArgb(80, 90, 100), 7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawBezier(cable, 124, 176, 165, 176, 165, 220, 235, 220);
        }
        return bmp;
    }
}
