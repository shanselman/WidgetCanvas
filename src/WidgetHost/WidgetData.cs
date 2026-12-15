using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;
using WidgetCore;

namespace WidgetHost;

internal static class WidgetData
{
    public static readonly Store Store = new(Windows.Storage.ApplicationData.Current.LocalFolder.Path);

    public static void Seed()
    {
        if (File.Exists(Store.FileName)) return;
        Store.Change(shelf =>
        {
            if (shelf.Widgets.Count != 0) return;
            foreach (var name in new[] { "glucose", "map", "status", "timer" })
                shelf.Apply(Recipe.Example(name));
        });
    }

    public static async Task<string> Protect(string address)
    {
        var buffer = CryptographicBuffer.ConvertStringToBinary(Feeds.Address(address).AbsoluteUri, BinaryStringEncoding.Utf8);
        return CryptographicBuffer.EncodeToBase64String(await new DataProtectionProvider("LOCAL=user").ProtectAsync(buffer));
    }

    public static async Task<Snapshot> Load(Entry entry, CancellationToken token)
    {
        var r = entry.Recipe;
        var now = DateTimeOffset.UtcNow;
        Snapshot snap;
        if (entry.ProtectedAddress == null)
        {
            snap = Snapshot.Sample(r, now);
            if (r.Kind == "map")
                snap = snap with { Image = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Map.png")) };
        }
        else
        {
            try
            {
                var buffer = CryptographicBuffer.DecodeFromBase64String(entry.ProtectedAddress);
                var plain = await new DataProtectionProvider().UnprotectAsync(buffer);
                var uri = Feeds.Address(CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8, plain));
                snap = await Feeds.Load(r, uri, token);
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException or FormatException or InvalidDataException)
            {
                return Snapshot.Failure("Can't open this source. Reconnect it in Widget Canvas.");
            }
        }
        if (snap.Series != null) return snap with { Image = Plot(snap.Series, now, r) };
        if (snap.Image != null && !entry.IsDemo)
        {
            try
            {
                using var stream = new MemoryStream(snap.Image);
                using var image = Image.FromStream(stream);
                if (image.Width > 4096 || image.Height > 4096) return Snapshot.Failure("Map image is too large.");
                using var thumbnail = new Bitmap(image, 640, Math.Clamp(640 * image.Height / image.Width, 100, 480));
                return snap with { Image = Png(thumbnail) };
            }
            catch (ArgumentException) { return Snapshot.Failure("Invalid map image."); }
        }
        return snap;
    }

    public static TimeSpan RefreshAfter(Recipe recipe, int failures) =>
        TimeSpan.FromSeconds(Math.Min(1800, (recipe.Kind == "status" ? 60 : 300) * (1 << Math.Min(failures, 5))));

    private static byte[] Png(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    private static byte[] Plot(Reading[] series, DateTimeOffset now, Recipe recipe)
    {
        using var chart = new Bitmap(720, 240);
        using var g = Graphics.FromImage(chart);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var ink = new SolidBrush(Color.FromArgb(36, 139, 211));
        using var line = new Pen(ink, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var grid = new Pen(Color.FromArgb(75, 128, 136, 155), 2);
        if (recipe.Grid)
            for (int y = 20; y <= 220; y += 50) g.DrawLine(grid, 10, y, 710, y);
        int low = series.Min(p => p.Value) - 5, high = series.Max(p => p.Value) + 5;
        PointF previous = default;
        for (int i = 0; i < series.Length; i++)
        {
            var p = series[i];
            var point = new PointF(710 - (float)(700 * (now - p.At).TotalHours / recipe.Hours),
                220 - 200f * (p.Value - low) / (high - low));
            if (i > 0 && p.At - series[i - 1].At <= TimeSpan.FromMinutes(10))
                g.DrawLine(line, previous, point);
            int radius = i == series.Length - 1 ? 9 : 2;
            g.FillEllipse(ink, point.X - radius, point.Y - radius, 2 * radius, 2 * radius);
            previous = point;
        }
        return Png(chart);
    }
}
