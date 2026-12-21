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

    public static Task<string> Protect(string address) => ProtectText(Feeds.Address(address).AbsoluteUri);

    public static async Task<string> ProtectText(string text)
    {
        var buffer = CryptographicBuffer.ConvertStringToBinary(text, BinaryStringEncoding.Utf8);
        return CryptographicBuffer.EncodeToBase64String(await new DataProtectionProvider("LOCAL=user").ProtectAsync(buffer));
    }

    private static async Task<string> Unprotect(string protectedAddress)
    {
        var buffer = CryptographicBuffer.DecodeFromBase64String(protectedAddress);
        var plain = await new DataProtectionProvider().UnprotectAsync(buffer);
        return CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8, plain);
    }

    public static async Task<PublicFeed?> ExportableFeed(Entry entry)
    {
        try { return await PublicFeed.ForExport(entry, Unprotect); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or FormatException
            or ArgumentException or InvalidDataException or System.Security.Cryptography.CryptographicException)
        {
            // A stale or unreadable connection must not prevent a design-only export.
            System.Diagnostics.Trace.TraceWarning("Feed unavailable for export: {0:X8}", e.HResult);
            return null;
        }
    }

    public static async Task<Snapshot> Load(Entry entry, CancellationToken token, ChartHistory? history = null, bool board = false,
        bool small = false, bool preview = true, bool locate = false)
    {
        var r = entry.Recipe;
        if (board && entry.IsPrivate) return Snapshot.Failure("Private source.");
        if (r.Classic is { } classic)
            return classic.Key == "meter" && !preview && !board ? await PcMonitor.Read(false, false, token) : new("");
        if (r.Kind == "system")
            return await PcMonitor.Read(r.Chart == "cpu-gpu-ram", !small && CardTemplate.ShowsImage(entry), token);
        var now = DateTimeOffset.UtcNow;
        if (r.Kind == "everyday")
        {
            return await Task.Run(() =>
            {
                try
                {
                    var reading = EverydayDevices.Read(r.Plan!, DateTimeOffset.UtcNow, preview, locate);
                    return EverydayImage.Render(reading, entry, small);
                }
                catch (InvalidDataException e) { return Snapshot.Failure(e.Message); }
                catch (Exception e) when (e is ExternalException or ArgumentException or UnauthorizedAccessException or IOException or InvalidCastException)
                { return Snapshot.Failure("Windows could not read this device. Check its settings."); }
            }, token);
        }
        if (r.Kind == "science")
        {
            try
            {
                return await Task.Run(async () =>
                {
                    bool image = !small && CardTemplate.ShowsImage(entry);
                    var reading = await ScienceData.Default.Read(entry, now, token, image);
                    token.ThrowIfCancellationRequested();
                    var site = r.Site;
                    var stamp = site.Local(reading.Observed ?? now);
                    string time = reading.Observed != null ? $"{stamp:MMM d HH:mm}" : $"{stamp:HH:mm}";
                    string place = entry.IsDemo ? "Illustration" : $"{site.Name} · {time} {stamp:zzz}";
                    string footer = reading.Source is string source ? $"{source} · {place}" : place;
                    return new Snapshot(reading.Value, now, Image: image ? ScienceImage.Draw(reading.Plot, board) : null,
                        Detail: reading.Detail, Footer: footer);
                }, token);
            }
            catch (InvalidDataException e) { return Snapshot.Failure(e.Message); }
            catch (Exception e) when (e is ArgumentException or ExternalException or IOException)
            {
                System.Diagnostics.Trace.TraceWarning("Science rendering failed: {0:X8}", e.HResult);
                return Snapshot.Failure("Could not display the science reading.");
            }
        }
        Snapshot snap;
        if (entry.ProtectedAddress == null)
        {
            snap = Snapshot.Sample(r, now);
            if (r.Kind == "map" && snap.Image == null)
                snap = snap with { Image = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Map.png")) };
        }
        else
        {
            try
            {
                var protectedText = entry.IsAuthenticated ? entry.ProtectedAddress[Feeds.BearerPrefix.Length..] : entry.ProtectedAddress;
                snap = await Feeds.Load(entry, await Unprotect(protectedText), token);
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException or FormatException or InvalidDataException
                or ArgumentException or System.Security.Cryptography.CryptographicException)
            {
                return Snapshot.Failure("Can't open this source. Reconnect it in Widget Canvas.");
            }
        }
        token.ThrowIfCancellationRequested();
        if (r.Plan != null) return EverydayImage.Render(snap, entry, small);
        if (r.Chart != null)
        {
            try
            {
                var points = (history ?? new ChartHistory()).Observe(entry, snap);
                return snap.Error == null ? snap with { Image = ChartImage.Draw(r.Chart, points) } : snap;
            }
            catch (InvalidDataException e) { return Snapshot.Failure(e.Message); }
        }
        if (snap.Series != null) return snap with { Image = Plot(snap.Series, now, r) };
        if (snap.Image != null && (!entry.IsDemo || r.ImageView is { Zoom: > 1 }))
        {
            try
            {
                using var stream = new MemoryStream(snap.Image);
                using var image = Image.FromStream(stream);
                if (image.Width > ImageView.MaxSourceDimension || image.Height > ImageView.MaxSourceDimension)
                    return Snapshot.Failure("Map image is too large.");
                return snap with { Image = Thumbnail(image, r.ImageView, board) };
            }
            catch (ArgumentException) { return Snapshot.Failure("Invalid map image."); }
        }
        return snap;
    }

    private static byte[] Thumbnail(Image image, ImageView? view, bool board)
    {
        var source = view?.SourceRectangle(image.Width, image.Height) ?? new Rectangle(0, 0, image.Width, image.Height);
        double scale = Math.Min(1, Math.Min(640d / source.Width, 480d / source.Height));
        // Keep the original desktop resolution unless zooming. Win+W always needs its smaller payload.
        int budget = board ? Cards.MaxImageBytes : view is { Zoom: > 1 } ? 192_000 : int.MaxValue;
        for (;; scale *= 0.75)
        {
            var size = new Size(Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)));
            using var thumbnail = new Bitmap(size.Width, size.Height);
            using (var g = Graphics.FromImage(thumbnail))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(image, new Rectangle(Point.Empty, size), source, GraphicsUnit.Pixel);
            }
            var bytes = Png(thumbnail);
            if (bytes.Length <= budget) return bytes;
        }
    }

    public static TimeSpan RefreshAfter(Recipe recipe, int failures, bool board = false)
    {
        if (recipe.Kind == "everyday") return TimeSpan.FromSeconds(failures > 0 ? 60 : recipe.Plan switch
        {
            EverydayPlan.Sound => 5, EverydayPlan.Runway => 30, EverydayPlan.Sun => 300, _ => 60
        });
        if (recipe.Kind == "system" || recipe.Classic?.Key == "meter")
            return TimeSpan.FromSeconds(failures > 0 ? 30 : board ? 14 : 2);
        if (recipe.Kind == "science")
        {
            int minutes = ScienceTopic.Find(recipe.Topic).Minutes;
            return TimeSpan.FromMinutes(failures == 0 ? minutes : Math.Min(minutes * (1 << Math.Min(failures, 4)), 1440));
        }
        return TimeSpan.FromSeconds(Math.Min(1800, (recipe.Kind == "status" ? 60 : 300) * (1 << Math.Min(failures, 5))));
    }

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
