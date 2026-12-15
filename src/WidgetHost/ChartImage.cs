using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using WidgetCore;

namespace WidgetHost;

internal static class ChartImage
{
    public static byte[] Draw(string kind, double[] values)
    {
        const int width = 640;
        int height = kind == "sparkline" ? 144 : 88;
        using var bitmap = new Bitmap(width, height);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (kind == "sparkline") Trend(g, values);
        else if (kind == "checks") Checks(g, values);
        else if (kind == "battery") Battery(g, (float)values[^1]);
        else Scale(g, values[^1], kind == "storm");
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    private static void Checks(Graphics g, double[] values)
    {
        const int count = ChartHistory.Capacity;
        using var tick = new Pen(Color.White, 13) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int i = 0; i < count; i++)
        {
            int index = i - count + values.Length;
            int x = 10 + i * 20;
            var state = index < 0 ? -2 : values[index];
            tick.Color = state switch
            {
                1 => Color.FromArgb(25, 157, 116), 0 => Color.FromArgb(222, 124, 40),
                -1 => Color.FromArgb(156, 109, 190), _ => Color.FromArgb(116, 128, 138, 152)
            };
            int top = state switch { 1 => 10, 0 => 41, -1 => 61, _ => 74 };
            g.DrawLine(tick, x, top, x, 76);
        }
    }

    private static void Battery(Graphics g, float level)
    {
        using var frame = new Pen(Color.FromArgb(132, 145, 157), 4);
        g.DrawRoundedRectangle(frame, new Rectangle(3, 5, 612, 78), new Size(16, 16));
        g.FillRectangle(Brushes.SlateGray, 622, 29, 12, 30);
        using var charge = new SolidBrush(level <= 20 ? Color.DarkOrange : Color.FromArgb(25, 157, 116));
        using var empty = new SolidBrush(Color.FromArgb(65, 128, 138, 152));
        for (int i = 0; i < 25; i++)
        {
            int x = 11 + i * 24;
            g.FillRectangle(empty, x, 14, 20, 60);
            float fill = Math.Clamp(level / 4 - i, 0, 1);
            if (fill > 0) g.FillRectangle(charge, x, 14, 20 * fill, 60);
        }
    }

    private static void Scale(Graphics g, double value, bool storm)
    {
        Color[] bands = storm
            ? [Color.SlateGray, Color.SteelBlue, Color.LightSeaGreen, Color.MediumSeaGreen, Color.Goldenrod, Color.IndianRed]
            : [Color.MediumSeaGreen, Color.Gold, Color.DarkOrange, Color.IndianRed, Color.MediumOrchid, Color.Maroon];
        double[] edges = [0, 50, 100, 150, 200, 300, 500];
        int band = storm ? (int)value : Math.Min(5, edges.Count(edge => edge < value && edge > 0));
        double part = storm ? 0.5 : Math.Clamp((value - edges[band]) / (edges[band + 1] - edges[band]), 0, 1);
        for (int i = 0; i < bands.Length; i++)
        {
            using var brush = new SolidBrush(bands[i]);
            g.FillRoundedRectangle(brush, new Rectangle(23 + i * 100, 41, 94, 32), new Size(8, 8));
        }
        int x = 23 + 100 * band + (int)(94 * part);
        g.FillPolygon(Brushes.SlateGray, new Point[] { new(x - 13, 6), new(x + 13, 6), new(x, 31) });
        g.FillEllipse(Brushes.White, x - 11, 46, 22, 22);
        g.FillEllipse(Brushes.MidnightBlue, x - 7, 50, 14, 14);
    }

    private static void Trend(Graphics g, double[] values)
    {
        using var grid = new Pen(Color.FromArgb(55, 162, 197, 229), 2);
        for (int y = 14; y < 144; y += 36) g.DrawLine(grid, 10, y, 624, y);
        double scale = Math.Max(1, values.Max(Math.Abs));
        double min = values.Min() / scale, span = values.Max() / scale - min;
        var points = values.Select((v, i) => new PointF(
            values.Length == 1 ? 615 : 24 + 591f * i / (values.Length - 1),
            span == 0 ? 72 : (float)(122 - 104 * ((v / scale - min) / span)))).ToArray();
        var end = points[^1];
        if (points.Length > 1)
        {
            using var area = new LinearGradientBrush(new Rectangle(0, 0, 640, 144),
                Color.FromArgb(90, 38, 142, 214), Color.FromArgb(0, 38, 142, 214), 90f);
            PointF[] polygon = [new(24, 143), .. points, new(end.X, 143)];
            g.FillPolygon(area, polygon);
            using var pen = new Pen(Color.FromArgb(36, 139, 211), 5) { LineJoin = LineJoin.Round };
            g.DrawLines(pen, points);
        }
        g.FillEllipse(Brushes.DodgerBlue, end.X - 11, end.Y - 11, 22, 22);
        g.FillEllipse(Brushes.White, end.X - 6, end.Y - 6, 12, 12);
    }
}
