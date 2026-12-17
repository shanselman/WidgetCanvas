using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using WidgetCore;
using static WidgetCore.EverydayPlot;

namespace WidgetHost;

internal static class EverydayImage
{
    internal static Snapshot Render(Snapshot reading, Entry entry, bool small)
    {
        if (small || reading.Diagram == null || !CardTemplate.ShowsImage(entry)) return reading;
        try { return reading with { Image = Draw(reading.Diagram) }; }
        catch (Exception e) when (e is ArgumentException or ExternalException)
        {
            System.Diagnostics.Trace.TraceWarning("Everyday diagram unavailable: {0:X8}", e.HResult);
            return reading;
        }
    }

    private static readonly Color Ink = Color.FromArgb(19, 32, 56), Rail = Color.FromArgb(51, 70, 98),
        White = Color.FromArgb(243, 248, 255), Soft = Color.FromArgb(183, 201, 226),
        Mint = Color.FromArgb(83, 228, 187), Blue = Color.FromArgb(100, 176, 255),
        Gold = Color.FromArgb(255, 199, 95), Coral = Color.FromArgb(255, 133, 125);

    internal static byte[] Draw(EverydayPlot plot)
    {
        using var bitmap = new Bitmap(640, 208);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var frame = new GraphicsPath();
        frame.AddRoundedRectangle(new Rectangle(0, 0, 640, 208), new Size(22, 22));
        using var backdrop = new LinearGradientBrush(new Point(0, 208), new Point(640, 0), Ink, Color.FromArgb(32, 49, 79));
        g.FillPath(backdrop, frame);
        using var face = new Font("Segoe UI Semibold", 24, GraphicsUnit.Pixel);
        using var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap,
            LineAlignment = StringAlignment.Center };
        void Text(string text, float x, float y, float width, Color color, StringAlignment align = StringAlignment.Near)
        {
            using var brush = new SolidBrush(color);
            format.Alignment = align;
            g.DrawString(text, face, brush, new RectangleF(x, y - 18, width, 36), format);
        }
        void Line(float x, float y, float x2, float y2, Color color, float width = 4)
        {
            using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, x, y, x2, y2);
        }
        void Box(float x, float y, float w, float h, Color color)
        {
            using var brush = new SolidBrush(color);
            g.FillRectangle(brush, x, y, w, h);
        }
        void Dot(float x, float y, float radius, Color color)
        {
            using var brush = new SolidBrush(color);
            g.FillEllipse(brush, x - radius, y - radius, 2 * radius, 2 * radius);
        }
        void Arc(float x, float y, float radius, float start, float sweep, Color color, int width)
        {
            using var pen = new Pen(color, width);
            g.DrawArc(pen, x - radius, y - radius, radius * 2, radius * 2, start, sweep);
        }

        switch (plot)
        {
            case Timeline timeline:
            {
                const int left = 150, right = 516;
                float step = 148f / timeline.Rows.Length;
                for (int i = 0; i < timeline.Rows.Length; i++)
                {
                    var row = timeline.Rows[i];
                    float y = 10 + (i + .5f) * step, height = Math.Min(38, step * .62f);
                    Text(row.Label, 16, y, left - 20, White);
                    Text(row.Caption, right + 4, y, 106, Soft, StringAlignment.Far);
                    float unit = (right - left) / (float)row.Levels.Length;
                    for (int a = 0, b; a < row.Levels.Length; a = b)
                    {
                        for (b = a + 1; b < row.Levels.Length && row.Levels[b] == row.Levels[a]; b++) { }
                        var color = row.Levels[a] switch { 0 => Rail, 1 => Color.FromArgb(84, 109, 144),
                            2 => i % 2 == 0 ? Mint : Blue, _ => Coral };
                        Box(left + unit * a, y - height / 2, unit * (b - a), height, color);
                    }
                }
                if (timeline.Marker is >= 0 and <= 1)
                {
                    float x = left + (right - left) * (float)timeline.Marker;
                    Line(x, 14, x, 150, Gold);
                    Dot(x, 14, 6, Gold);
                }
                Text(timeline.Start, left - 6, 177, 180, Soft);
                Text(timeline.End, right - 174, 177, 180, Soft, StringAlignment.Far);
                break;
            }
            case Storage storage:
            {
                double fullHours = Math.Max(1, Math.Ceiling(storage.Hours * 2));
                for (int i = 0; i < 3; i++)
                {
                    double tick = fullHours * i / 2;
                    Text(tick < 48 ? $"{tick:0.#}h" : $"{tick / 24:0.#}d", 125 + 143 * i, 27, 110, Soft, StringAlignment.Center);
                }
                for (int i = 0; i < 3; i++)
                {
                    double multiple = Math.Pow(2, i - 1), duration = storage.Hours / multiple;
                    int y = 73 + 50 * i;
                    Text($"{storage.Mbps * multiple:0.#} Mbps", 18, y, 157, i == 1 ? Mint : Soft);
                    for (int j = 0; j < 24; j++)
                        Box(180 + 12 * j, y - 14, 9, 28, j < 24 * duration / fullHours ? i == 1 ? Mint : Blue : Rail);
                    string label = duration < 1 ? $"{(int)(duration * 60)} min" : duration < 24 ? $"{duration:0.##} h" : $"{duration / 24:0.#} d";
                    Text(label, 466, y, 152, White, StringAlignment.Far);
                }
                break;
            }
            case Budget b:
            {
                double size = b.Limit - b.Margin, scale = Math.Max(size, b.Limit) * 1.08;
                float limit = 36 + (float)(568 * b.Limit / scale);
                Text($"{size:0.##} MB", 30, 44, 276, White);
                Text($"Limit {b.Limit:0.##} MB", 300, 44, 308, Gold, StringAlignment.Far);
                Box(36, 94, 568, 35, Rail);
                Box(36, 94, (float)(568 * size / scale), 35, b.Margin >= 0 ? Mint : Coral);
                for (int i = 0; i <= 20; i++) Box(35 + 28.4f * i, 136, 2, i % 5 == 0 ? 22 : 10, Soft);
                Line(limit, 79, limit, 162, Gold, 5);
                Dot(limit, 167, 8, Gold);
                break;
            }
            case Displays layout:
            {
                var bounds = layout.Screens.Aggregate(Rectangle.Union);
                float scale = Math.Min(576f / bounds.Width, 154f / bounds.Height);
                float X(int x) => 320 + (x - bounds.Left - bounds.Width / 2f) * scale;
                float Y(int y) => 104 + (y - bounds.Top - bounds.Height / 2f) * scale;
                for (int i = 0; i < layout.Screens.Length; i++)
                {
                    var r = layout.Screens[i];
                    float x = X(r.Left), y = Y(r.Top), w = r.Width * scale, h = r.Height * scale;
                    bool active = layout.Pointer is Point pt && r.Contains(pt);
                    if (w < 14 || h < 14) continue;
                    Box(x + 2, y + 2, w - 4, h - 4, active ? Mint : Blue);
                    Box(x + 7, y + 7, w - 14, h - 14, Rail);
                    Text($"{i + 1}", x, y + h / 2, w, Soft, StringAlignment.Center);
                }
                if (layout.Pointer is Point p)
                {
                    float x = X(p.X), y = Y(p.Y);
                    Dot(x, y, 21, Color.FromArgb(125, Gold));
                    Dot(x, y, 12, Ink);
                    Dot(x, y, 8, Gold);
                }
                break;
            }
            case Audio audio:
            {
                Color State(bool? muted) => muted switch { true => Coral, false => Mint, _ => Soft };
                string Label(bool? muted) => muted switch { true => "Muted", false => "Unmuted", _ => "Unknown" };
                var mic = State(audio.MicMuted);
                var output = State(audio.OutputMuted);
                Line(112, 47, 112, 84, mic, 39);
                Arc(112, 82, 35, 0, 180, mic, 7);
                Line(112, 118, 112, 132, mic, 6);
                Line(92, 133, 132, 133, mic, 6);
                Arc(528, 85, 48, 180, 180, output, 9);
                Line(482, 86, 482, 118, output, 23);
                Line(574, 86, 574, 118, output, 23);
                for (int x = 194; x < 410; x += 18) Dot(x, 86, 4, Rail);
                Line(409, 68, 428, 86, Soft, 6);
                Line(409, 104, 428, 86, Soft, 6);
                Text($"Mic · {Label(audio.MicMuted)}", 4, 168, 216, White, StringAlignment.Center);
                Text($"Out · {Label(audio.OutputMuted)}", 420, 168, 216, White, StringAlignment.Center);
                break;
            }
            case Sunlight sun:
            {
                int count = sun.Altitudes.Length;
                float X(int i) => 32 + 576f * i / count;
                float Y(int i) => 145 - (float)Math.Max(0, sun.Altitudes[i]) * 1.3f;
                for (int i = 0; i < count - 1; i++)
                {
                    if (sun.Exposed[i]) Box(X(i), Y(i), X(i + 1) - X(i) + .5f, 146 - Y(i), Color.FromArgb(110, Gold));
                    Line(X(i), Y(i), X(i + 1), Y(i + 1), sun.Exposed[i] ? Gold : sun.Altitudes[i] > 0 ? Blue : Rail, 5);
                }
                int marker = Math.Clamp((int)(sun.Now * count), 0, count - 1);
                Line(X(marker), 24, X(marker), 146, Soft, 2);
                Dot(X(marker), Y(marker), 11, White);
                Text("00:00", 26, 176, 108, Soft);
                Text("Window", 206, 176, 228, Gold, StringAlignment.Center);
                Text("24:00", 508, 176, 104, Soft, StringAlignment.Far);
                break;
            }
            case Finish finish:
            {
                var duration = finish.Estimate - finish.Checked;
                Arc(107, 104, 70, 0, 360, Rail, 13);
                Arc(107, 104, 70, -90, (float)Math.Min(360, duration.TotalHours * 30), Mint, 13);
                for (int i = 0; i < 12; i++)
                    Dot(107 + 51 * MathF.Cos(i * MathF.PI / 6), 104 + 51 * MathF.Sin(i * MathF.PI / 6), 3, Soft);
                void Hand(double turns, float length)
                {
                    float angle = (float)(turns * Math.Tau);
                    Line(107, 104, 107 + length * MathF.Sin(angle), 104 - length * MathF.Cos(angle), White);
                }
                Hand(finish.Estimate.Minute / 60d, 43);
                Hand(finish.Estimate.TimeOfDay.TotalHours / 12, 29);
                Text($"Checked   {finish.Checked:HH:mm}", 226, 48, 380, Soft);
                Text($"Finish      {finish.Estimate:ddd HH:mm}", 226, 104, 380, White);
                Text($"{(int)duration.TotalHours} h {duration.Minutes} min remaining", 226, 160, 380, Mint);
                break;
            }
            case Runs runs:
            {
                float step = 570f / runs.Retries.Length;
                for (int i = 0; i < runs.Retries.Length; i++)
                {
                    int n = runs.Retries[i];
                    float x = 35 + step * (i + .5f);
                    Line(x, 124, x, 108 - 22 * Math.Min(n, 3), n == 0 ? Mint : Coral, Math.Min(26, step * .65f));
                    if (n > 0 && step > 45) Text($"{n}", x - step / 2, 25, step, White, StringAlignment.Center);
                }
                Text("Clean", 30, 171, 120, Mint);
                Text("Retried", 158, 171, 154, Coral);
                Text("Newest →", 376, 171, 232, Soft, StringAlignment.Far);
                break;
            }
            case Rack rack:
            {
                int count = rack.Free + rack.Occupied + rack.Disabled;
                int rows = (count + 24) / 25, columns = (count + rows - 1) / rows;
                float w = Math.Min(52, 580f / columns), h = Math.Min(86, 112f / rows);
                for (int i = 0; i < count; i++)
                {
                    float x = 320 + (i % columns - columns / 2f) * w, y = 84 + (i / columns - rows / 2f) * h;
                    if (i < rack.Free)
                    {
                        Box(x, y, w - 5, h - 4, Mint);
                        Box(x + 3, y + 3, w - 11, h - 10, Ink);
                    }
                    else if (i < rack.Free + rack.Occupied) Box(x, y, w - 5, h - 4, Blue);
                    else
                    {
                        Line(x + 2, y + 2, x + w - 7, y + h - 6, Coral);
                        Line(x + 2, y + h - 6, x + w - 7, y + 2, Coral);
                    }
                }
                Text("Free", 36, 172, 128, Mint);
                Text("Occupied", 194, 172, 174, Blue);
                Text("Out of service", 370, 172, 232, Coral, StringAlignment.Far);
                break;
            }
            case Lanes pool:
            {
                float h = 126f / pool.Total;
                for (int i = 0; i < pool.Total; i++)
                {
                    float y = 19 + i * h;
                    Box(30, y, 284, h - 2, i < pool.Scheduled ? Blue : Rail);
                    Box(326, y, 284, h - 2, i < pool.Next ? Mint : Rail);
                    if (h < 12) continue;
                    for (int x = 48; x < 604; x += 296)
                    {
                        Line(x, y + h / 2, x + 246, y + h / 2, Ink, 3);
                        Line(x, y + h * .3f, x, y + h * .7f, Ink, 3);
                        Line(x + 246, y + h * .3f, x + 246, y + h * .7f, Ink, 3);
                    }
                }
                Text($"Now · {pool.Scheduled}", 24, 174, 284, White, StringAlignment.Center);
                Text($"{pool.Change} · {pool.Next}", 326, 174, 284, White, StringAlignment.Center);
                break;
            }
        }
        using var bytes = new MemoryStream();
        bitmap.Save(bytes, ImageFormat.Png);
        return bytes.ToArray();
    }
}
