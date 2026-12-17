using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using WidgetCore;

namespace WidgetHost;

internal static class PcImage
{
    private static readonly Color Cpu = Color.FromArgb(224, 104, 63);
    private static readonly Color Gpu = Color.FromArgb(148, 111, 219);
    private static readonly Color Ram = Color.FromArgb(18, 156, 134);
    private static readonly Color Rail = Color.FromArgb(95, 130, 134, 143);

    public static byte[] Draw(PcUsage usage, bool includeGpu)
    {
        using var bitmap = new Bitmap(600, 208);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var label = new Font("Segoe UI", 30, FontStyle.Bold, GraphicsUnit.Pixel);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        if (includeGpu)
        {
            Bar(36, "CPU", usage.Cpu, Cpu);
            Bar(104, "GPU", usage.Gpu, Gpu);
            Bar(172, "RAM", usage.Ram, Ram);
        }
        else
        {
            Dial(155, "CPU", usage.Cpu, Cpu);
            Dial(445, "RAM", usage.Ram, Ram);
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();

        void Bar(int y, string name, double? load, Color color)
        {
            using var ink = new SolidBrush(color);
            using var track = new SolidBrush(Rail);
            g.DrawString(name, label, ink, 52, y, center);
            if (load == null)
            {
                g.DrawString("N/A", label, ink, 347, y, center);
                return;
            }
            for (int i = 0; i < 28; i++)
            {
                var bar = new Rectangle(112 + i * 17, y - 18, 12, 36);
                double amount = Math.Clamp(load.Value * 0.28 - i, 0, 1);
                if (amount < 1) g.FillRoundedRectangle(track, bar, new Size(4, 4));
                if (amount == 0) continue;
                bar.Width = Math.Max(1, (int)Math.Round(bar.Width * amount));
                int corner = Math.Min(4, bar.Width / 2);
                if (corner == 0) g.FillRectangle(ink, bar);
                else g.FillRoundedRectangle(ink, bar, new Size(corner, corner));
            }
        }

        void Dial(int x, string name, double load, Color color)
        {
            const float start = 145, sweep = 250;
            using var ink = new SolidBrush(color);
            using var dial = new Pen(Rail, 15) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            var arc = new Rectangle(x - 96, 19, 192, 192);
            g.DrawArc(dial, arc, start, sweep);
            dial.Color = color;
            float amount = (float)(load * sweep / 100);
            if (amount > 0) g.DrawArc(dial, arc, start, amount);
            PointF At(double angle, float r) => new(x + r * (float)Math.Cos(angle * Math.PI / 180),
                115 + r * (float)Math.Sin(angle * Math.PI / 180));
            using var ticks = new Pen(Color.FromArgb(175, 131, 135, 145), 3);
            for (int i = 0; i <= 20; i++)
            {
                float angle = start + sweep * i / 20;
                g.DrawLine(ticks, At(angle, 80), At(angle, i % 5 == 0 ? 65 : 73));
            }
            float a = start + amount;
            g.FillPolygon(ink, [At(a - 90, 8), At(a, 81), At(a + 90, 8)]);
            g.FillEllipse(ink, x - 10, 105, 20, 20);
            g.DrawString(name, label, ink, x, 169, center);
        }
    }
}
