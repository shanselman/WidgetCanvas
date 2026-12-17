using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using WidgetCore;

namespace WidgetHost;

// Transparent plots share mid-tone inks across light and dark cards.
internal static class ScienceImage
{
    private const int W = 600, H = 300;
    private const double Rad = Math.PI / 180;
    private static readonly Color Slate = Hex(0x7D8590);
    private static readonly Color Rule = Hex(0x7D8590, 100);
    private static readonly Color Hair = Hex(0x7D8590, 58);
    private static readonly Color Orange = Hex(0xD9731A);
    private static readonly Color Amber = Hex(0xC08A12);
    private static readonly Color Teal = Hex(0x14A08A);
    private static readonly Color Blue = Hex(0x3B87D9);
    private static readonly Color Coral = Hex(0xE0584E);
    private static readonly Color Violet = Hex(0x9670E0);
    private static readonly Color Rust = Hex(0xC9643C);
    private static readonly Lazy<Bitmap> LunarTexture = new(() => Asset("LunarSurface.jpg"));
    private static readonly Lazy<(bool[] Mask, int Width, int Height)> Land = new(LandMask);

    private static Color Hex(int rgb, int alpha = 255) => Color.FromArgb(alpha, rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255);

    private static Bitmap Asset(string name)
    {
        using var stream = typeof(ScienceImage).Assembly.GetManifestResourceStream("Science." + name)
            ?? throw new InvalidDataException("Missing science artwork.");
        using var original = new Bitmap(stream);
        return new Bitmap(original);
    }

    private static (bool[], int, int) LandMask()
    {
        using var land = Asset("Land.png");
        var pixels = new int[land.Width * land.Height];
        var data = land.LockBits(new Rectangle(0, 0, land.Width, land.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
        finally { land.UnlockBits(data); }
        return (pixels.Select(p => (p >> 16 & 255) > 127).ToArray(), land.Width, land.Height);
    }

    public static byte[] Draw(SciencePlot plot, bool board)
    {
        using var image = new Bitmap(W, H);
        using (var g = Graphics.FromImage(image))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            switch (plot)
            {
                case SciencePlot.Moon moon: DrawMoon(g, moon); break;
                case SciencePlot.Sky sky: DrawSky(g, sky); break;
                case SciencePlot.Jupiter jupiter: DrawJupiter(g, jupiter); break;
                case SciencePlot.Orbits orbits: DrawOrbits(g, orbits); break;
                case SciencePlot.Dial dial: DrawDial(g, dial); break;
                case SciencePlot.Bars bars: DrawBars(g, bars); break;
                case SciencePlot.Curve chart: DrawCurve(g, chart); break;
                case SciencePlot.World world: DrawWorld(g, world); break;
                case SciencePlot.Events events: DrawEvents(g, events); break;
                case SciencePlot.Solar sun: DrawSun(g, sun); break;
                case SciencePlot.Pass pass: DrawPass(g, pass); break;
                default: throw new InvalidDataException("Unsupported science graphic.");
            }
        }
        int limit = board ? Cards.MaxImageBytes : 192_000;
        for (int width = W; width >= 90; width = width * 4 / 5)
        {
            using var output = new MemoryStream();
            if (width == W) image.Save(output, ImageFormat.Png);
            else
            {
                using var scaled = new Bitmap(image, width, width / 2);
                scaled.Save(output, ImageFormat.Png);
            }
            if (output.Length <= limit) return output.ToArray();
        }
        throw new InvalidDataException("The science graphic exceeds the available space.");
    }

    private static Font Face(int size, bool strong) =>
        new(strong ? "Segoe UI Semibold" : "Segoe UI", size, FontStyle.Regular, GraphicsUnit.Pixel);

    private static void Label(Graphics g, string text, float x, float y, Color color, int size = 22,
        StringAlignment align = StringAlignment.Near, bool strong = true)
    {
        using var font = Face(size, strong);
        using var brush = new SolidBrush(color);
        using var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = align, LineAlignment = StringAlignment.Center };
        format.FormatFlags |= StringFormatFlags.NoWrap;
        g.DrawString(text, font, brush, x, y, format);
    }

    private static float Measure(Graphics g, string text, int size, bool strong = true)
    {
        using var font = Face(size, strong);
        return g.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic).Width;
    }

    private static PointF Polar(float x, float y, double radius, double angle) =>
        new(x + (float)(radius * Math.Sin(angle * Rad)), y - (float)(radius * Math.Cos(angle * Rad)));

    private static void Dot(Graphics g, float x, float y, float radius, Color color)
    {
        using var fill = new SolidBrush(color);
        g.FillEllipse(fill, x - radius, y - radius, radius * 2, radius * 2);
    }

    private static void Ring(Graphics g, float x, float y, float radius, Color color, float width = 1.5f)
    {
        using var pen = new Pen(color, width);
        g.DrawEllipse(pen, x - radius, y - radius, radius * 2, radius * 2);
    }

    private static void Line(Graphics g, Color color, float width, PointF a, PointF b, bool round = true)
    {
        using var pen = new Pen(color, width);
        if (round) pen.StartCap = pen.EndCap = LineCap.Round;
        g.DrawLine(pen, a, b);
    }

    private static void Arrow(Graphics g, Color color, float width, PointF from, PointF to)
    {
        using var cap = new AdjustableArrowCap(3, 3, true);
        using var pen = new Pen(color, width) { StartCap = LineCap.Round, CustomEndCap = cap };
        g.DrawLine(pen, from, to);
    }

    private static GraphicsPath Rounded(float x, float y, float width, float height, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + width - d, y, d, d, 270, 90);
        path.AddArc(x + width - d, y + height - d, d, d, 0, 90);
        path.AddArc(x, y + height - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void Panel(Graphics g, Color color)
    {
        using var path = Rounded(0, 0, W, H, 22);
        using var fill = new SolidBrush(color);
        g.FillPath(fill, path);
    }

    // Build a local raster without sharing a GDI+ graphics context between desktop and Board.
    private static Bitmap Pixels(int width, int height, Func<int, int, int> color)
    {
        var frame = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var pixels = new int[width * height];
        for (int row = 0; row < height; ++row)
            for (int col = 0; col < width; ++col) pixels[row * width + col] = color(col, row);
        var data = frame.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(pixels, 0, data.Scan0, pixels.Length); }
        finally { frame.UnlockBits(data); }
        return frame;
    }

    // Paint a raster through a vector shape so its edge is anti-aliased.
    private static void Fill(Graphics g, Bitmap frame, float x, float y, GraphicsPath shape)
    {
        using var brush = new TextureBrush(frame) { WrapMode = WrapMode.Clamp };
        brush.TranslateTransform(x, y);
        g.FillPath(brush, shape);
    }

    private static void Compass(Graphics g, float x, float y, float radius, bool sky, Color color, int size = 20)
    {
        string[] points = sky ? ["N", "W", "S", "E"] : ["N", "E", "S", "W"];
        for (int i = 0; i < 4; i++)
        {
            var p = Polar(x, y, radius + size * 0.85f, i * 90);
            Label(g, points[i], p.X, p.Y, color, size, StringAlignment.Center);
        }
    }

    private static void DomeGrid(Graphics g, float x, float y, float radius, Color color)
    {
        Ring(g, x, y, radius / 3, color, 1.2f);
        Ring(g, x, y, radius * 2 / 3, color, 1.2f);
        for (int i = 0; i < 360; i += 45) Line(g, color, 1.2f, Polar(x, y, radius / 3, i), Polar(x, y, radius, i), false);
    }

    private static void MoonDisk(Graphics g, SciencePlot.Moon moon, float cx, float cy, int diameter)
    {
        var texture = LunarTexture.Value;
        double sz = moon.Fraction * 2 - 1;
        double sx = Math.CopySign(Math.Sqrt(Math.Max(0, 1 - sz * sz)), 180 - moon.Phase);
        double tilt = moon.Latitude * Rad, edge = 1 + 3d / diameter;
        Bitmap frame;
        lock (texture)
        {
            frame = Pixels(diameter, diameter, (i, j) =>
            {
                double x = (2 * i + 1d) / diameter - 1, y = 1 - (2 * j + 1d) / diameter;
                double r2 = x * x + y * y;
                if (r2 > edge * edge) return 0;
                if (r2 > 1) { x /= Math.Sqrt(r2); y /= Math.Sqrt(r2); }
                double z = Math.Sqrt(Math.Max(0, 1 - x * x - y * y));
                double lat = Math.Asin(Math.Clamp(y * Math.Cos(tilt) + z * Math.Sin(tilt), -1, 1)) / Rad;
                double lon = Math.Atan2(x, z * Math.Cos(tilt) - y * Math.Sin(tilt)) / Rad + moon.Longitude;
                int u = (int)Math.Clamp((lon / 225 + 0.5) * texture.Width, 0, texture.Width - 1);
                int v = (int)Math.Clamp((0.5 - lat / 180) * texture.Height, 0, texture.Height - 1);
                double albedo = texture.GetPixel(u, v).R;
                double sun = Math.Max(0, x * sx + z * sz);
                int light = (int)Math.Clamp((60 + albedo * 0.83) * (0.13 + 0.87 * Math.Pow(sun, 0.28)), 0, 255) & ~7;
                return Color.FromArgb(light, light, Math.Min(255, light + 3)).ToArgb();
            });
        }
        float left = cx - diameter / 2f, top = cy - diameter / 2f;
        using (frame)
        using (var shape = new GraphicsPath())
        {
            shape.AddEllipse(left, top, diameter, diameter);
            Fill(g, frame, left, top, shape);
        }
        Ring(g, cx, cy, diameter / 2f + 0.5f, Rule, 1.5f);
    }

    private static void PhaseIcon(Graphics g, float x, float y, float radius, int quarter)
    {
        using var lit = new SolidBrush(Slate);
        var box = new RectangleF(x - radius, y - radius, radius * 2, radius * 2);
        if (quarter == 2) g.FillEllipse(lit, box);
        else if (quarter is 1 or 3) g.FillPie(lit, box.X, box.Y, box.Width, box.Height, quarter == 1 ? -90 : 90, 180);
        Ring(g, x, y, radius, Slate, 2);
    }

    private static void DrawMoon(Graphics g, SciencePlot.Moon moon)
    {
        MoonDisk(g, moon, 146, 150, 240);
        if (moon.Path != null)
        {
            const float cx = 448, cy = 150, scale = 13;
            Label(g, "LIBRATION", 448, 24, Slate, 20, StringAlignment.Center);
            Line(g, Rule, 2, new(cx - 128, cy), new(cx + 128, cy));
            Line(g, Rule, 2, new(cx, cy - 104), new(cx, cy + 104));
            for (int d = -8; d <= 8; d += 4)
                if (d != 0)
                {
                    Line(g, Rule, 2, new(cx + d * scale, cy - 5), new(cx + d * scale, cy + 5));
                    Line(g, Rule, 2, new(cx - 5, cy - d * scale), new(cx + 5, cy - d * scale));
                }
            Label(g, "lon", cx + 132, cy - 16, Slate, 19, StringAlignment.Far);
            Label(g, "lat", cx + 12, cy - 98, Slate, 19);
            var path = moon.Path.Select(p => new PointF(cx + scale * (float)p.X, cy - scale * (float)p.Y)).ToArray();
            using (var trace = new Pen(Violet, 3.5f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(trace, path);
            var current = path[path.Length / 2];
            Ring(g, current.X, current.Y, 11, Amber, 2.5f);
            Dot(g, current.X, current.Y, 6, Amber);
            Label(g, "±14 days · 4° ticks", cx, 276, Slate, 20, StringAlignment.Center);
            return;
        }
        const float left = 334, right = 566, track = 214;
        Label(g, "ILLUMINATED", 322, 58, Slate, 20);
        Label(g, $"{moon.Fraction:P0}", 314, 126, Amber, 76);
        float at = left + (right - left) * (float)(Math.Clamp(moon.Phase, 0, 360) / 360);
        using (var clip = new Region(new RectangleF(0, 0, W, H)))
        {
            for (int i = 0; i < 5; i++)
            {
                using var hole = new GraphicsPath();
                hole.AddEllipse(left + (right - left) * i / 4 - 15, track - 15, 30, 30);
                clip.Exclude(hole);
            }
            g.Clip = clip;
            Line(g, Rule, 4, new(left, track), new(right, track), false);
            Line(g, Amber, 4, new(left, track), new(at, track), false);
            g.ResetClip();
        }
        for (int i = 0; i < 5; i++) PhaseIcon(g, left + (right - left) * i / 4, track, 10, i % 4);
        using (var pointer = new SolidBrush(Amber))
            g.FillPolygon(pointer, new PointF[] { new(at - 9, track - 34), new(at + 9, track - 34), new(at, track - 20) });
        Label(g, "New", left, 252, Slate, 20, StringAlignment.Center);
        Label(g, "Full", (left + right) / 2, 252, Slate, 20, StringAlignment.Center);
        Label(g, "New", right, 252, Slate, 20, StringAlignment.Center);
    }

    private static void DrawSky(Graphics g, SciencePlot.Sky sky)
    {
        const float cx = 146, cy = 150, r = 122;
        var star = Hex(0xF4F0E6);
        var planet = Hex(0xF6B94A);
        Dot(g, cx, cy, r, Hex(0x16171B));
        DomeGrid(g, cx, cy, r, Color.FromArgb(30, 255, 255, 255));
        Ring(g, cx, cy, r, Rule, 2);
        Compass(g, cx, cy, r, true, Slate, 19);
        var pos = sky.Objects.Select(o => Polar(cx, cy, r * (1 - o.Altitude / 90), -o.Azimuth)).ToArray();
        using (var pen = new Pen(Color.FromArgb(92, 214, 222, 236), 1.4f))
            foreach (var (a, b) in sky.Lines)
                if (sky.Objects[a].Altitude >= 0 && sky.Objects[b].Altitude >= 0) g.DrawLine(pen, pos[a], pos[b]);
        for (int i = 0; i < pos.Length; i++)
        {
            var o = sky.Objects[i];
            if (o.Altitude < 0) continue;
            Dot(g, pos[i].X, pos[i].Y, o.Planet ? 5 : Math.Max(1.1f, 3.8f - (float)o.Magnitude * 0.6f), o.Planet ? planet : star);
        }
        Label(g, "ABOVE HORIZON", 318, 30, Slate, 20);
        var targets = sky.Objects.Where(o => o.Altitude >= 0 && o.Name.Length > 0)
            .OrderByDescending(o => o.Planet).ThenByDescending(o => o.Altitude).Take(5);
        float y = 78;
        foreach (var o in targets)
        {
            Dot(g, 326, y, 6, o.Planet ? Orange : Slate);
            Label(g, o.Name, 342, y, o.Planet ? Orange : Slate, 23);
            Label(g, $"{o.Altitude:0}° {Ephemeris.Bearing(o.Azimuth)}", 582, y, Blue, 23, StringAlignment.Far);
            y += 46;
        }
    }

    private static void DrawJupiter(Graphics g, SciencePlot.Jupiter jupiter)
    {
        Panel(g, Hex(0x18181B));
        const float scale = 9.2f;
        var tone = Hex(0x8E8C96);
        var moons = jupiter.Moons.OrderBy(m => m.X).ToArray();
        Label(g, "W", 24, 150, tone, 21);
        Label(g, "E", 576, 150, tone, 21, StringAlignment.Far);
        Line(g, Color.FromArgb(46, 255, 255, 255), 1.5f, new(50, 150), new(550, 150));
        Dot(g, 300, 150, scale, Hex(0xE3B783));
        using (var disk = new GraphicsPath())
        {
            disk.AddEllipse(300 - scale, 150 - scale, scale * 2, scale * 2);
            g.SetClip(disk);
            Line(g, Hex(0xA9663D), 2.4f, new(288, 146.5f), new(312, 146.5f), false);
            Line(g, Hex(0xA9663D), 2.4f, new(288, 153.5f), new(312, 153.5f), false);
            g.ResetClip();
        }
        var colors = new Dictionary<string, Color>
        {
            ["Io"] = Hex(0xF2D06B), ["Europa"] = Hex(0xEDE3CF), ["Ganymede"] = Hex(0xC7B299), ["Callisto"] = Hex(0xA8978A)
        };
        for (int i = 0; i < moons.Length; i++)
        {
            var m = moons[i];
            var color = colors.GetValueOrDefault(m.Name, Hex(0xD8D4CC));
            float x = 300 + (float)m.X * scale, y = 150 - (float)m.Y * scale;
            float labelX = 300 + 141 * (i - (moons.Length - 1) / 2f);
            bool up = i % 2 == 0;
            Line(g, Color.FromArgb(70, 255, 255, 255), 1.5f, new(x, y + (up ? -8 : 8)), new(labelX, up ? 72 : 228));
            if (!m.Behind || m.X * m.X + m.Y * m.Y > 1) Dot(g, x, y, 6.5f, color);
            Label(g, m.Name, labelX, up ? 48 : 252, color, 24, StringAlignment.Center);
        }
    }

    private static void DrawOrbits(Graphics g, SciencePlot.Orbits orbits)
    {
        Panel(g, Hex(0x1E1A17));
        Color[] colors = [Hex(0xB3ABA1), Hex(0xEAC47C), Hex(0x4FA6E6), Hex(0xE5683F), Hex(0xD9A46A), Hex(0xE9D18F),
            Hex(0x82D9D6), Hex(0x6E8CF0)];
        var ink = Hex(0xEDE5DA);
        var orbit = Color.FromArgb(44, 255, 236, 214);
        Dot(g, 150, 150, 12, Hex(0xF6B33F));
        for (int i = 0; i < orbits.Planets.Length; i++)
        {
            var planet = orbits.Planets[i];
            var color = colors[i % colors.Length];
            float radius = 25 + i * 15;
            Ring(g, 150, 150, radius, orbit, 1.4f);
            var pt = Polar(150, 150, radius, 90 - planet.Longitude);
            Dot(g, pt.X, pt.Y, i is 4 or 5 ? 7 : 5.5f, color);
            if (planet.Name == "Saturn")
            {
                var state = g.Save();
                g.TranslateTransform(pt.X, pt.Y);
                g.RotateTransform(-24);
                using var ring = new Pen(color, 1.8f);
                g.DrawEllipse(ring, -13, -4, 26, 8);
                g.Restore(state);
            }
            float x = 322 + 140 * (i / 4), y = 60 + 60 * (i % 4);
            Dot(g, x, y, 7, color);
            Label(g, planet.Name, x + 18, y, ink, 23);
        }
    }

    private static void DrawWorld(Graphics g, SciencePlot.World world)
    {
        static PointF Map(double lat, double lon) => new((float)((lon + 180) * W / 360), (float)((90 - lat) * H / 180));
        var (mask, lw, lh) = Land.Value;
        bool sun = world.SunLatitude is not null && world.SunLongitude is not null;
        double dec = (world.SunLatitude ?? 0) * Rad, sinDec = Math.Sin(dec), cosDec = Math.Cos(dec);
        // Two by two samples per pixel smooth both coastlines and the terminator.
        var cosHours = Enumerable.Range(0, W * 2).Select(x => Math.Cos((360d * (x + 0.5) / (W * 2) - 180 - (world.SunLongitude ?? 0)) * Rad)).ToArray();
        var latitudes = Enumerable.Range(0, H * 2).Select(y => Math.SinCos((90 - (y + 0.5) * 180d / (H * 2)) * Rad)).ToArray();
        int[] sea = [0x2E86B2, 0x245F7E, 0x1F272F], ground = [0xE6CA93, 0xA38B62, 0x4B4537];
        using var frame = Pixels(W, H, (x, y) =>
        {
            int a = 0, r = 0, gr = 0, b = 0;
            for (int k = 0; k < 4; k++)
            {
                int sx = x * 2 + (k & 1), sy = y * 2 + (k >> 1);
                bool solid = mask[sy * lh / (H * 2) * lw + sx * lw / (W * 2)];
                if (!sun)
                {
                    if (solid) a += 112;
                    continue;
                }
                var (sin, cos) = latitudes[sy];
                double altitude = sin * sinDec + cos * cosDec * cosHours[sx];
                int state = altitude >= 0 ? 0 : altitude >= -0.1045 ? 1 : 2;
                int c = solid ? ground[state] : sea[state];
                a += 255; r += c >> 16 & 255; gr += c >> 8 & 255; b += c & 255;
            }
            if (!sun) return a == 0 ? 0 : Color.FromArgb(a / 4, Slate).ToArgb();
            return Color.FromArgb(a / 4, r / 4, gr / 4, b / 4).ToArgb();
        });
        if (sun)
        {
            using var shape = Rounded(0, 0, W, H, 22);
            Fill(g, frame, 0, 0, shape);
            var at = Map(world.SunLatitude!.Value, world.SunLongitude!.Value);
            Dot(g, at.X, at.Y, 13, Hex(0x3A2A10));
            Dot(g, at.X, at.Y, 10, Hex(0xFFC24A));
        }
        else g.DrawImageUnscaled(frame, 0, 0);
        foreach (var q in (world.Quakes ?? []).OrderBy(q => q.Magnitude))
        {
            var p = Map(q.Lat, q.Lon);
            float radius = (float)Math.Max(4.5, 2.6 * (q.Magnitude - 1.3));
            var color = q.Magnitude >= 5 ? Coral : Orange;
            Dot(g, p.X, p.Y, radius, Color.FromArgb(96, color));
            Ring(g, p.X, p.Y, radius, color, 2.2f);
        }
        var here = Map(world.Latitude, world.Longitude);
        if (sun)
        {
            Dot(g, here.X, here.Y, 8, Hex(0x1B1B1B));
            Dot(g, here.X, here.Y, 5.5f, Color.White);
        }
        else
        {
            Ring(g, here.X, here.Y, 10, Blue, 2.5f);
            Dot(g, here.X, here.Y, 4, Blue);
        }
    }

    private static void DrawDial(Graphics g, SciencePlot.Dial dial)
    {
        if (dial.Label.StartsWith("MARS", StringComparison.Ordinal)) DrawMars(g, dial);
        else if (dial.Label is "SHADOW" or "NIGHT") DrawShadow(g, dial);
        else DrawCurrent(g, dial);
    }

    private static void DrawMars(Graphics g, SciencePlot.Dial dial)
    {
        const float cx = 440, cy = 150, r = 128;
        var face = Hex(0xB24F2B);
        var cream = Hex(0xFBE7D6);
        Dot(g, cx, cy, r, face);
        for (int n = 0; n < 24; n++)
        {
            bool major = n % 6 == 0;
            Line(g, major ? cream : Color.FromArgb(150, cream), major ? 4 : 2.2f,
                Polar(cx, cy, r - (major ? 22 : 13), n * 15), Polar(cx, cy, r - 7, n * 15));
        }
        foreach (int h in new[] { 0, 6, 12, 18 })
        {
            var p = Polar(cx, cy, r - 44, h * 15);
            Label(g, $"{h:00}", p.X, p.Y, cream, 22, StringAlignment.Center);
        }
        Line(g, cream, 7, Polar(cx, cy, -16, dial.Angle), Polar(cx, cy, r - 62, dial.Angle));
        Dot(g, cx, cy, 9, cream);
        Dot(g, cx, cy, 3.5f, face);
        int minutes = (int)Math.Floor((dial.Angle / 15 % 24 + 24) % 24 * 60 + 1e-6) % 1440;
        Label(g, dial.Label, 24, 70, Slate, 20);
        Label(g, $"{minutes / 60:00}:{minutes % 60:00}", 16, 146, Rust, 80);
        Label(g, "MTC", 24, 222, Slate, 22);
    }

    private static void DrawCurrent(Graphics g, SciencePlot.Dial dial)
    {
        const float cx = 150, cy = 150, r = 112;
        Dot(g, cx, cy, r, Hex(0x13808C));
        var foam = Color.FromArgb(70, 255, 255, 255);
        for (int i = 0; i < 360; i += 30)
            Line(g, i % 90 == 0 ? Color.FromArgb(170, 255, 255, 255) : foam, 2,
                Polar(cx, cy, r - (i % 90 == 0 ? 14 : 8), i), Polar(cx, cy, r - 2, i));
        using (var disk = new GraphicsPath())
        {
            disk.AddEllipse(cx - r + 3, cy - r + 3, (r - 3) * 2, (r - 3) * 2);
            g.SetClip(disk);
            foreach (float offset in new[] { -54f, 54f })
            {
                var mid = Polar(cx, cy, offset, dial.Angle + 90);
                Arrow(g, foam, 3, Polar(mid.X, mid.Y, -70, dial.Angle), Polar(mid.X, mid.Y, 60, dial.Angle));
            }
            g.ResetClip();
        }
        Arrow(g, Color.White, 8, Polar(cx, cy, -74, dial.Angle), Polar(cx, cy, 70, dial.Angle));
        Compass(g, cx, cy, r, false, Slate);
        Label(g, dial.Label, 320, 70, Slate, 20);
        Label(g, $"{dial.Angle:0}°", 312, 142, Teal, 78);
        Label(g, $"toward {Ephemeris.Bearing(dial.Angle)}", 320, 218, Slate, 24);
    }

    private static void DrawShadow(Graphics g, SciencePlot.Dial dial)
    {
        const float cx = 150, cy = 150, r = 112;
        bool night = dial.Label == "NIGHT";
        var plate = night ? Hex(0x434658) : Hex(0xD9C397);
        var mark = night ? Color.FromArgb(120, 255, 255, 255) : Hex(0x8F7046);
        Dot(g, cx, cy, r, plate);
        for (int i = 0; i < 360; i += 15)
            Line(g, i % 90 == 0 ? mark : Color.FromArgb(night ? 60 : 110, mark), i % 90 == 0 ? 3 : 1.6f,
                Polar(cx, cy, r - (i % 90 == 0 ? 16 : 8), i), Polar(cx, cy, r - 3, i));
        Compass(g, cx, cy, r, false, Slate);
        Label(g, "SHADOW", 320, 70, Slate, 20);
        if (night)
        {
            Dot(g, cx, cy, 40, Hex(0xEFE7D5));
            Dot(g, cx + 19, cy - 14, 38, plate);
            Label(g, "Night", 312, 142, Violet, 78);
            Label(g, "Sun below horizon", 320, 218, Slate, 24);
            return;
        }
        var ink = Hex(0x47372A);
        double length = dial.Length is double value ? Math.Clamp(value * 55, 32, 103) : 102;
        Line(g, ink, 10, new(cx, cy), Polar(cx, cy, length, dial.Angle));
        var sun = Polar(cx, cy, r - 24, dial.Angle + 180);
        Dot(g, sun.X, sun.Y, 12, Hex(0x9A6510));
        Dot(g, sun.X, sun.Y, 9.5f, Hex(0xF4AE38));
        Dot(g, cx, cy, 7, ink);
        string distance = dial.Length is double m ? $"{m:0.00} m" : $"{dial.Angle:0}°";
        int size = (int)(74 * Math.Min(1, 274 / Measure(g, distance, 74)));
        Label(g, distance, 312, 142, Rust, size);
        Label(g, $"{dial.Angle:0}° {Ephemeris.Bearing(dial.Angle)} · 1 m rod", 320, 218, Slate, 24);
    }

    private static void DrawCurve(Graphics g, SciencePlot.Curve plot)
    {
        const float left = 36, right = 564, top = 50, bottom = 228;
        var values = plot.Values.Concat(plot.Reference ?? []).ToArray();
        bool solar = plot.Start == "00:00", rain = plot.Reference != null;
        double low = Math.Min(0, values.Min()), high = Math.Max(0.1, values.Max());
        float Y(double v) => bottom - (bottom - top) * (float)((v - low) / (high - low));
        PointF[] Points(double[] series) => series.Select((v, i) =>
            new PointF(left + (right - left) * i / (series.Length - 1), Y(v))).ToArray();
        var accent = solar ? Orange : rain ? Blue : Teal;
        string unit = solar ? "°" : rain ? " mm" : " m";
        float zero = Y(0);
        for (int i = 0; i <= 4; i++)
        {
            float x = left + (right - left) * i / 4;
            Line(g, Hair, 1.5f, new(x, top), new(x, bottom), false);
        }
        Line(g, Hair, 1.5f, new(left, top), new(right, top), false);
        var points = Points(plot.Values);
        var area = points.Select(p => solar ? new PointF(p.X, Math.Min(p.Y, zero)) : p).ToList();
        float floor = solar ? zero : bottom;
        area.Add(new(right, floor));
        area.Add(new(left, floor));
        using (var fill = new SolidBrush(Color.FromArgb(solar ? 70 : 52, accent))) g.FillPolygon(fill, area.ToArray());
        Line(g, Rule, 2.5f, new(left, zero), new(right, zero), false);
        if (plot.Reference != null)
        {
            using var dashed = new Pen(Amber, 3.5f) { DashPattern = [2.2f, 1.6f], LineJoin = LineJoin.Round };
            g.DrawLines(dashed, Points(plot.Reference));
        }
        using (var trace = new Pen(solar ? Rule : accent, solar ? 3 : 4.5f) { LineJoin = LineJoin.Round })
            g.DrawLines(trace, points);
        if (solar)
        {
            g.SetClip(new RectangleF(0, 0, W, zero));
            using var day = new Pen(accent, 4.5f) { LineJoin = LineJoin.Round };
            g.DrawLines(day, points);
            g.ResetClip();
        }
        double marker = Math.Clamp(plot.Marker, 0, 1) * (points.Length - 1);
        int before = Math.Min((int)marker, points.Length - 2);
        float markerX = left + (float)Math.Clamp(plot.Marker, 0, 1) * (right - left);
        float markerY = points[before].Y + (float)(marker - before) * (points[before + 1].Y - points[before].Y);
        if (markerY + 14 < bottom)
            using (var drop = new Pen(Rule, 2) { DashPattern = [2, 2] }) g.DrawLine(drop, markerX, markerY + 14, markerX, bottom);
        Ring(g, markerX, markerY, 12, accent, 2.5f);
        Dot(g, markerX, markerY, 7, accent);
        if (rain)
        {
            Line(g, accent, 4.5f, new(left, 266), new(left + 24, 266));
            Label(g, plot.Start, left + 34, 266, accent, 21);
            float width = Measure(g, plot.End, 21);
            using (var dashed = new Pen(Amber, 3.5f) { DashPattern = [2.2f, 1.6f] })
                g.DrawLine(dashed, right - width - 38, 266, right - width - 10, 266);
            Label(g, plot.End, right, 266, Amber, 21, StringAlignment.Far);
        }
        else
        {
            Label(g, plot.Start, left, 266, Slate, 21);
            Label(g, plot.End, right, 266, Slate, 21, StringAlignment.Far);
        }
        string peak = $"{values.Max():0.#}{unit}";
        if (solar)
        {
            int index = Array.IndexOf(plot.Values, plot.Values.Max());
            float x = Math.Clamp(points[index].X, left + 40, right - 40);
            Label(g, peak, x, Math.Max(20, points[index].Y - 32), accent, 23, StringAlignment.Center);
        }
        else Label(g, peak, right, 26, accent, 23, StringAlignment.Far);
    }

    private static Color PlanetInk(string name) => name switch
    {
        "Sun" => Orange, "Mercury" => Slate, "Venus" => Amber, "Moon" => Slate, "Mars" => Rust,
        "Jupiter" => Hex(0xB8743A), "Saturn" => Hex(0xA88A2E), "Uranus" => Teal, "Neptune" => Blue, _ => Violet
    };

    private static double Step(double max)
    {
        double raw = max / 4, scale = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double n = raw / scale;
        return (n < 1.5 ? 1 : n < 3.5 ? 2 : n < 7.5 ? 5 : 10) * scale;
    }

    private static void DrawBars(Graphics g, SciencePlot.Bars bars)
    {
        double max = Math.Max(1e-9, bars.Items.Max(v => v.Amount));
        if (bars.Items.Length <= 3)
        {
            const float x0 = 56, x1 = 552, axis = 214;
            float X(double v) => x0 + (x1 - x0) * (float)(v / max);
            Color[] colors = [Teal, Violet, Coral];
            Line(g, Rule, 3, new(x0, axis), new(x1, axis));
            string unit = bars.Items[0].Label.Split(' ')[^1];
            double step = Step(max);
            for (double v = step; v < max * 0.93; v += step)
            {
                Line(g, Rule, 3, new(X(v), axis - 7), new(X(v), axis + 7));
                Label(g, v + step >= max * 0.93 ? $"{v:0} {unit}" : $"{v:0}", X(v), axis + 32, Slate, 20, StringAlignment.Center);
            }
            Dot(g, x0, axis, 10, Blue);
            if (bars.Items.All(i => i.Name.StartsWith("Voyager", StringComparison.Ordinal)))
                Label(g, "Earth", x0, axis + 32, Blue, 20, StringAlignment.Center);
            var ordered = bars.Items.Select((item, i) => (item, color: colors[i % colors.Length]))
                .OrderByDescending(p => p.item.Amount).ToArray();
            for (int k = 0; k < ordered.Length; k++)
            {
                var (item, color) = ordered[k];
                float x = X(item.Amount), y = 54 + 66 * k;
                Line(g, color, 3, new(x, y + 16), new(x, axis));
                Dot(g, x, axis, 8, color);
                bool flip = x < W / 2;
                float nameWidth = Measure(g, item.Name, 25), valueWidth = Measure(g, item.Label, 24, false);
                float start = flip ? x - 6 : x + 6 - nameWidth - 12 - valueWidth;
                Label(g, item.Name, start, y, color, 25);
                Label(g, item.Label, start + nameWidth + 12, y, Slate, 24, StringAlignment.Near, false);
            }
            return;
        }
        float gap = Math.Min(44, 272f / bars.Items.Length);
        float y0 = 150 - (bars.Items.Length - 1) * gap / 2;
        foreach (var item in bars.Items)
        {
            var color = PlanetInk(item.Name);
            Dot(g, 26, y0, 6.5f, color);
            Label(g, item.Name, 42, y0, color, 22);
            Line(g, Hair, 9, new(156, y0), new(468, y0));
            Line(g, color, 9, new(156, y0), new(156 + 312 * (float)(item.Amount / max), y0));
            Label(g, item.Label, 582, y0, Slate, 22, StringAlignment.Far);
            y0 += gap;
        }
    }

    private static void EventGlyph(Graphics g, string name, float x, float y, Color sun, Color ink)
    {
        if (name.Contains("solar eclipse", StringComparison.OrdinalIgnoreCase))
        {
            Dot(g, x, y, 11, sun);
            Dot(g, x + 3, y - 2, 9, ink);
        }
        else if (name.Contains("lunar eclipse", StringComparison.OrdinalIgnoreCase)) Dot(g, x, y, 11, Hex(0xB4532A));
        else if (name is "Equinox" or "Solstice")
        {
            Dot(g, x, y, 6.5f, sun);
            for (int a = 0; a < 360; a += 45) Line(g, sun, 2.2f, Polar(x, y, 9, a), Polar(x, y, 12.5, a));
        }
        else if (name.Contains("full moon", StringComparison.OrdinalIgnoreCase))
        {
            Dot(g, x, y, 11, Hex(0xE4DCCD));
            Ring(g, x, y, 11, Hex(0x9C8E7B), 2);
        }
        else if (name.Contains("Jupiter", StringComparison.Ordinal))
        {
            Dot(g, x - 4, y + 2, 8, Hex(0xB9AE9E));
            Dot(g, x + 7, y - 6, 4.5f, Hex(0xC9874E));
        }
        else Dot(g, x, y, 7, ink);
    }

    private static void DrawEvents(Graphics g, SciencePlot.Events events)
    {
        var items = events.Items;
        if (items.Any(i => i.When.EndsWith(" lit", StringComparison.Ordinal)))
        {
            Color[] accents = [Orange, Violet, Teal, Blue, Coral];
            float pitch = Math.Min(90, 270f / items.Length), y0 = 150 - (items.Length - 1) * pitch / 2;
            for (int i = 0; i < items.Length; i++)
            {
                var (name, when) = items[i];
                var color = accents[i % accents.Length];
                float y = y0 + i * pitch;
                if (i > 0) Line(g, Hair, 1.5f, new(24, y - pitch / 2), new(576, y - pitch / 2), false);
                Line(g, Color.FromArgb(110, color), 3, new(70, y - 19), new(46, y + 3));
                Line(g, color, 4, new(46, y + 3), new(36, y + 12));
                Dot(g, 35, y + 13, 5, color);
                Label(g, name, 84, y, color, 29);
                var parts = when.Split("    ", StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2)
                {
                    Label(g, parts[0], 462, y, Slate, 24, StringAlignment.Far);
                    Label(g, parts[1], 582, y, Slate, 22, StringAlignment.Far, false);
                }
                else Label(g, when, 582, y, Slate, 22, StringAlignment.Far);
            }
            return;
        }
        var paper = Hex(0xF4EDE1);
        Panel(g, paper);
        var ink = Hex(0x2E2924);
        var muted = Hex(0x7A6A58);
        var accent = Hex(0xB4532A);
        float row = Math.Min(58, 256f / items.Length), first = 150 - (items.Length - 1) * row / 2;
        if (items.Length > 1) Line(g, Hex(0xDCCDB6), 3, new(48, first), new(48, first + (items.Length - 1) * row));
        for (int i = 0; i < items.Length; i++)
        {
            float y = first + i * row;
            Dot(g, 48, y, 15, paper);
            EventGlyph(g, items[i].Name, 48, y, Hex(0xE09A2C), ink);
            Label(g, items[i].Name, 78, y, i == 0 ? accent : ink, i == 0 ? 26 : 24);
            Label(g, items[i].When, 574, y, i == 0 ? accent : muted, 22, StringAlignment.Far);
        }
    }

    private static void DrawSun(Graphics g, SciencePlot.Solar plot)
    {
        if (plot.Image.Length != 0)
        {
            using var stream = new MemoryStream(plot.Image);
            using var disk = Image.FromStream(stream);
            if (disk.Width > 4096 || disk.Height > 4096) throw new InvalidDataException("Oversized solar image.");
            using (var lens = new GraphicsPath())
            {
                lens.AddEllipse(152, 2, 296, 296);
                using var black = new SolidBrush(Color.Black);
                g.FillPath(black, lens);
                g.SetClip(lens);
                // Keep the provider's bottom caption outside the circular aperture.
                g.DrawImage(disk, 136, -14, 328, 328);
                g.ResetClip();
            }
            Label(g, "GOES SUVI", 24, 34, Slate, 20);
            Label(g, "195 Å", 576, 266, Orange, 26, StringAlignment.Far);
            return;
        }
        // A fixed illustration for the offline card, never an invented live image.
        var rim = Hex(0xDA5524);
        foreach (int angle in new[] { 58, 63, 230, 312, 315 })
        {
            using var loop = new Pen(angle % 2 == 0 ? rim : Orange, 3);
            g.DrawBezier(loop, Polar(300, 150, 118, angle - 9), Polar(300, 150, 165, angle - 6),
                Polar(300, 150, 157, angle + 12), Polar(300, 150, 117, angle + 8));
        }
        Dot(g, 300, 150, 124, rim);
        Dot(g, 300, 150, 119, Hex(0xF69030));
        var pattern = new Random(195);
        for (int i = 0; i < 210; i++)
        {
            float radius = 111 * MathF.Sqrt(pattern.NextSingle());
            float angle = pattern.NextSingle() * 360;
            var at = Polar(300, 150, radius, angle);
            float length = 2 + pattern.NextSingle() * 5;
            var color = i % 3 == 0 ? Hex(0xFEE377, 160) : Hex(0xD34A19, 88);
            Line(g, color, 1.5f + pattern.NextSingle() * 3, Polar(at.X, at.Y, -length, angle + 72),
                Polar(at.X, at.Y, length, angle + 72));
        }
        foreach (var (x, y, size) in new[] { (235, 120, 1f), (247, 128, 0.7f), (325, 172, 1.1f), (366, 95, 0.8f), (288, 175, 0.75f), (349, 201, 0.9f) })
        {
            Dot(g, x, y, 10 * size, Hex(0xFFCA58));
            Dot(g, x, y, 7 * size, Hex(0xA73F14));
            Dot(g, x, y, 3.5f * size, Hex(0x522112));
        }
    }

    private static void DrawPass(Graphics g, SciencePlot.Pass pass)
    {
        Panel(g, Hex(0x2A1F3B));
        bool empty = pass.Track.Length < 2;
        const float cx = 150, cy = 150, r = 112;
        var lilac = Hex(0xCBBEE6);
        Dot(g, cx, cy, r, Hex(0x382B4F));
        DomeGrid(g, cx, cy, r, Color.FromArgb(38, 255, 255, 255));
        Ring(g, cx, cy, r, Color.FromArgb(90, 203, 190, 230), 2);
        Compass(g, cx, cy, r, true, lilac, 19);
        if (empty)
        {
            Label(g, "NEXT FOUR DAYS", 322, 102, lilac, 21);
            Label(g, "No visible pass", 320, 153, Color.White, 35);
            return;
        }
        var path = pass.Track.Select(pt => Polar(cx, cy, r * (1 - pt.Elevation / 90), -pt.Azimuth)).ToArray();
        var white = Hex(0xFFF7EC);
        using (var cap = new AdjustableArrowCap(3.2f, 3.2f, true))
        using (var pen = new Pen(white, 4.5f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, CustomEndCap = cap })
            g.DrawLines(pen, path);
        int peak = Array.IndexOf(pass.Track, pass.Track.MaxBy(p => p.Elevation));
        var rise = Hex(0xFFB547);
        var high = Hex(0x7FE0D0);
        Dot(g, path[peak].X, path[peak].Y, 5.5f, high);
        Dot(g, path[0].X, path[0].Y, 7, rise);
        var caption = Hex(0xA898C9);
        (string Name, string Value, Color Color)[] rows =
        [
            ("START", $"{pass.Track[0].Azimuth:0}° {Ephemeris.Bearing(pass.Track[0].Azimuth)}", rise),
            ("PEAK", $"{pass.Track[peak].Elevation:0}° up", high),
            ("END", $"{pass.Track[^1].Azimuth:0}° {Ephemeris.Bearing(pass.Track[^1].Azimuth)}", caption)
        ];
        for (int i = 0; i < rows.Length; i++)
        {
            float y = 62 + 86 * i;
            Dot(g, 330, y - 17, 5.5f, rows[i].Color);
            Label(g, rows[i].Name, 344, y - 17, caption, 19);
            Label(g, rows[i].Value, 324, y + 14, white, 32);
        }
    }
}
