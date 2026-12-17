using System.Globalization;
using System.Text;
using System.Text.Json;
using SGPdotNET.Exception;

namespace WidgetCore;

public sealed class ScienceData
{
    public static readonly ScienceData Default = new(new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false
    }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1024 * 1024 });

    private readonly HttpClient client;
    private readonly Dictionary<string, (DateTimeOffset Until, byte[] Bytes)> cache = [];
    private readonly Dictionary<string, Dictionary<(int Month, int Day), double>> rainfallNormals = [];
    private readonly SemaphoreSlim requests = new(1);
    private readonly List<string> pending = [];

    internal ScienceData(HttpClient client) => this.client = client;

    public async Task<ScienceReading> Read(Entry entry, DateTimeOffset now, CancellationToken token, bool includeImage = true)
    {
        var recipe = entry.Recipe;
        if (recipe.Kind != "science") throw new InvalidDataException("Expected a science widget.");
        var topic = ScienceTopic.Find(recipe.Topic);
        var site = recipe.Site;
        site.Validate(topic.Topic);
        token.ThrowIfCancellationRequested();
        try
        {
            if (topic.Provider == null) return Ephemeris.Calculate(topic.Topic, site, now);
            if (!entry.ScienceOnline) return Sample(topic.Topic);
            await requests.WaitAsync(token);
            try
            {
                var result = topic.Topic switch
                {
                    "voyager" => await Voyager(now, token),
                    "iss" => IssPass.Find(await Text("https://celestrak.org/NORAD/elements/gp.php?CATNR=25544&FORMAT=TLE", 150, token), site, now, token),
                    "tides" when site.Station != null => await StationTides(site, now, token),
                    "tides" or "currents" => await Marine(topic.Topic, site, now, token),
                    "earthquakes" => Earthquakes(await Json("https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/2.5_day.geojson", 10, token), site, now),
                    "solar" => await Solar(now, token, includeImage),
                    "rainfall" => await Rainfall(site, now, token),
                    _ => throw new InvalidDataException("Unknown science provider.")
                };
                pending.Clear();
                return result;
            }
            finally
            {
                // An HTTP 200 can still be invalid. Don't keep a failed reading until its cache expiry.
                foreach (var key in pending) cache.Remove(key);
                pending.Clear();
                requests.Release();
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidDataException("Science data request timed out.");
        }
        catch (HttpRequestException e)
        {
            throw new InvalidDataException(e.StatusCode is { } code ? $"Provider returned HTTP {(int)code}." : "Science provider unavailable.");
        }
        catch (CosineKitty.InternalError e)
        {
            throw new InvalidDataException("No astronomical result for this date and location.", e);
        }
        catch (Exception e) when (e is JsonException or FormatException or KeyNotFoundException or
            InvalidOperationException or ArgumentException or OverflowException or TleException or SatellitePropagationException or DecayedException)
        {
            throw new InvalidDataException(topic.Provider == null ? "Cannot calculate this science reading." :
                "Unexpected data from the science provider.", e);
        }
    }

    // Only fixed providers in this class can issue requests. Serialize downloads (including JPL),
    // reuse results across active views and never persist queries containing a location.
    private async Task<byte[]> Get(string address, int minutes, CancellationToken token)
    {
        pending.Add(address);
        if (cache.TryGetValue(address, out var hit) && hit.Until > DateTimeOffset.UtcNow) return hit.Bytes;
        var bytes = await Download(address, token);
        if (cache.Count >= 32) cache.Remove(cache.MinBy(item => item.Value.Until).Key);
        cache[address] = (DateTimeOffset.UtcNow.AddMinutes(minutes), bytes);
        return bytes;
    }

    private async Task<byte[]> Download(string address, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.UserAgent.ParseAdd($"WidgetCanvas/{typeof(ScienceData).Assembly.GetName().Version} (+https://github.com/shanselman/WidgetCanvas/issues)");
        using var response = await client.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(token);
        if (bytes.Length == 0) throw new InvalidDataException("The science provider returned no data.");
        return bytes;
    }

    private async Task<JsonElement> Json(string url, int minutes, CancellationToken token) =>
        JsonSerializer.Deserialize<JsonElement>(await Get(url, minutes, token));

    private async Task<string> Text(string url, int minutes, CancellationToken token) =>
        Encoding.ASCII.GetString(await Get(url, minutes, token));

    private static double Number(JsonElement e)
    {
        double n = e.ValueKind == JsonValueKind.String
            ? double.Parse(e.GetString()!, CultureInfo.InvariantCulture) : e.GetDouble();
        return double.IsFinite(n) ? n : throw new InvalidDataException("Invalid science measurement.");
    }

    private static DateTimeOffset Utc(string? s) => DateTimeOffset.Parse(s!, CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private static void CheckTime(DateTimeOffset at, DateTimeOffset now, TimeSpan maxAge)
    {
        if (now - at > maxAge || at - now > TimeSpan.FromMinutes(10))
            throw new InvalidDataException("No recent data from this provider.");
    }

    private async Task<ScienceReading> Voyager(DateTimeOffset now, CancellationToken token)
    {
        var hour = new DateTimeOffset(now.UtcDateTime.Date.AddHours(now.UtcDateTime.Hour), TimeSpan.Zero);
        string when = Uri.EscapeDataString(hour.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        async Task<(double Au, double Seconds)> Range(int target)
        {
            var data = await Json($"https://ssd.jpl.nasa.gov/api/horizons.api?format=json&COMMAND=%27-{target}%27" +
                $"&MAKE_EPHEM=%27YES%27&OBJ_DATA=%27NO%27&EPHEM_TYPE=%27OBSERVER%27&CENTER=%27500%40399%27&TLIST=%27{when}%27" +
                "&QUANTITIES=%2720,21%27&CSV_FORMAT=%27YES%27", 60, token);
            if (data.TryGetProperty("error", out _) || data.GetProperty("signature").GetProperty("version").GetString() is not ("1.2" or "1.3"))
                throw new InvalidDataException("Unsupported JPL Horizons response.");
            var lines = data.GetProperty("result").GetString()?.Split('\n') ?? [];
            int marker = Array.FindIndex(lines, line => line.Trim() == "$$SOE");
            if (marker < 0 || marker + 2 >= lines.Length || lines[marker + 2].Trim() != "$$EOE")
                throw new InvalidDataException("JPL returned no spacecraft range.");
            var row = lines[marker + 1].Split(',');
            if (row.Length < 6 || !double.TryParse(row[3], CultureInfo.InvariantCulture, out var au) ||
                !double.TryParse(row[5], CultureInfo.InvariantCulture, out var minutes) ||
                au is not (> 0 and < 10000) || minutes is not (> 0 and < 100000))
                throw new InvalidDataException("Invalid JPL range or light time.");
            return (au, minutes * 60);
        }
        var one = await Range(31);
        var two = await Range(32);
        return VoyagerReading(one, two, hour);
    }

    private static ScienceReading VoyagerReading((double Au, double Seconds) a, (double Au, double Seconds) b,
        DateTimeOffset? hour = null) => new($"V1 {a.Au:0.0} AU · V2 {b.Au:0.0} AU",
        $"One way: {Ephemeris.Duration(a.Seconds)} / {Ephemeris.Duration(b.Seconds)}",
        new SciencePlot.Bars([("Voyager 1", a.Au, $"{a.Au:0.0} AU"), ("Voyager 2", b.Au, $"{b.Au:0.0} AU")]),
        "JPL Horizons", hour);

    internal static ScienceReading Earthquakes(JsonElement response, ScienceLocation site, DateTimeOffset now)
    {
        var metadata = response.GetProperty("metadata");
        var at = DateTimeOffset.FromUnixTimeMilliseconds(metadata.GetProperty("generated").GetInt64());
        CheckTime(at, now, TimeSpan.FromHours(2));
        var features = response.GetProperty("features");
        if (features.GetArrayLength() != metadata.GetProperty("count").GetInt32())
            throw new InvalidDataException("Incomplete USGS catalog.");
        // The USGS feed includes other seismic events and rounds some sub-2.5 magnitudes up.
        var events = features.EnumerateArray().Where(f => f.GetProperty("properties").GetProperty("type").ValueEquals("earthquake"))
            .Select(feature =>
        {
            var properties = feature.GetProperty("properties");
            var instant = DateTimeOffset.FromUnixTimeMilliseconds(properties.GetProperty("time").GetInt64());
            CheckTime(instant, at, TimeSpan.FromDays(1));
            var p = feature.GetProperty("geometry").GetProperty("coordinates");
            if (p.GetArrayLength() < 3) throw new InvalidDataException("USGS event has no depth.");
            return (Lat: Number(p[1]), Lon: Number(p[0]), Depth: Number(p[2]),
                Mag: Number(properties.GetProperty("mag")));
        }).Where(e => e.Mag >= 2.5).ToArray();
        if (events.Any(e => Math.Abs(e.Lat) > 90 || Math.Abs(e.Lon) > 180 || e.Mag > 12))
            throw new InvalidDataException("Invalid USGS earthquake location or magnitude.");
        var world = new SciencePlot.World(site.Latitude, site.Longitude,
            Quakes: events.Select(e => (e.Lat, e.Lon, e.Mag)).ToArray());
        if (events.Length == 0) return new("No M2.5+ events", "Worldwide · Past 24 hours", world, "USGS", at);
        double Distance(double lat, double lon)
        {
            double rad = Math.PI / 180;
            double h = Math.Pow(Math.Sin((lat - site.Latitude) * rad / 2), 2) +
                Math.Cos(lat * rad) * Math.Cos(site.Latitude * rad) * Math.Pow(Math.Sin((lon - site.Longitude) * rad / 2), 2);
            return 12742 * Math.Asin(Math.Sqrt(Math.Clamp(h, 0, 1)));
        }
        var nearest = events.MinBy(q => Distance(q.Lat, q.Lon));
        string depth = nearest.Depth < 0 ? $"{-nearest.Depth:0.0} km above datum" : $"Depth {nearest.Depth:0.0} km";
        return new($"{events.Length} M2.5+ · 24 hours",
            $"Nearest M{nearest.Mag:0.0} · {Distance(nearest.Lat, nearest.Lon):N0} km away · {depth}", world, "USGS", at);
    }

    private async Task<ScienceReading> Solar(DateTimeOffset now, CancellationToken token, bool includeImage)
    {
        const string root = "https://services.swpc.noaa.gov/";
        var regions = (await Json(root + "json/solar_regions.json", 120, token)).EnumerateArray()
            .GroupBy(r => Utc(r.GetProperty("observed_date").GetString())).MaxBy(g => g.Key)
            ?? throw new InvalidDataException("No sunspot report.");
        CheckTime(regions.Key, now, TimeSpan.FromDays(2));
        int spots = regions.Sum(r => r.GetProperty("number_spots").GetInt32());
        var kp = (await Json(root + "products/noaa-planetary-k-index.json", 15, token)).EnumerateArray()
            .OrderBy(k => Utc(k.GetProperty("time_tag").GetString())).Last();
        var at = Utc(kp.GetProperty("time_tag").GetString());
        CheckTime(at, now, TimeSpan.FromHours(9));
        var flare = (await Json(root + "json/goes/primary/xray-flares-latest.json", 10, token)).EnumerateArray().First();
        var peak = flare.GetProperty("max_class").GetString();
        var peakTime = Utc(flare.GetProperty("max_time").GetString());
        if (string.IsNullOrEmpty(peak) || peak.Length > 8 || !peak.All(c => char.IsAsciiLetterOrDigit(c) || c == '.'))
            throw new InvalidDataException("Unknown flare classification.");
        byte[] sun = includeImage ? await Get(root + "images/animations/suvi/primary/195/latest.png", 15, token) : [];
        if (includeImage) ImageView.ValidateSample(sun);
        string channel = includeImage ? " · SUVI 195 Å" : "";
        return new($"{spots} spots · Kp {Number(kp.GetProperty("Kp")):0.##}",
            $"Latest flare {peak} · {peakTime:MMM d HH:mm} UTC{channel}", new SciencePlot.Solar(sun), "NOAA SWPC · Kp", at);
    }

    private async Task<ScienceReading> StationTides(ScienceLocation site, DateTimeOffset now, CancellationToken token)
    {
        string url = $"https://api.tidesandcurrents.noaa.gov/api/prod/datagetter?station={site.Station}" +
            "&datum=MLLW&time_zone=gmt&units=metric&application=WidgetCanvas&format=json";
        var observed = await Json(url + "&product=water_level&date=latest", 10, token);
        if (!observed.TryGetProperty("data", out var points) || points.GetArrayLength() == 0 ||
            !observed.GetProperty("metadata").GetProperty("id").ValueEquals(site.Station))
            throw new InvalidDataException("No current level. Choose an active NOAA water-level station.");
        var current = points[points.GetArrayLength() - 1];
        var at = Utc(current.GetProperty("t").GetString());
        CheckTime(at, now, TimeSpan.FromHours(2));
        string dates = FormattableString.Invariant($"&begin_date={now.UtcDateTime:yyyyMMdd}&end_date={now.UtcDateTime.AddDays(2):yyyyMMdd}");
        var forecast = await Json(url + "&product=predictions&interval=6" + dates, 360, token);
        var levels = forecast.GetProperty("predictions").EnumerateArray()
            .Select(p => (Time: Utc(p.GetProperty("t").GetString()), Level: Number(p.GetProperty("v")))).ToArray();
        return Tides(levels, site, now, Number(current.GetProperty("v")), at);
    }

    internal static ScienceReading Tides((DateTimeOffset Time, double Level)[] levels, ScienceLocation site,
        DateTimeOffset now, double current, DateTimeOffset at)
    {
        if (levels.Length < 3 || levels[0].Time > now || levels[^1].Time < now.AddHours(24))
            throw new InvalidDataException("No tide predictions for the next day.");
        var step = levels[1].Time - levels[0].Time;
        if (step <= TimeSpan.Zero || step > TimeSpan.FromHours(1) ||
            levels.Zip(levels.Skip(1)).Any(p => p.Second.Time - p.First.Time != step))
            throw new InvalidDataException("Incomplete tide prediction series.");
        var extremes = Enumerable.Range(1, levels.Length - 2).Where(i => levels[i].Time > now);
        string Next(bool high)
        {
            foreach (var i in extremes)
            {
                double a = levels[i - 1].Level, b = levels[i].Level, c = levels[i + 1].Level;
                if (high ? b >= a && b > c : b <= a && b < c)
                    return $"{site.Local(levels[i].Time):ddd HH:mm}";
            }
            return "n/a";
        }
        var day = levels.Where(s => s.Time >= now - step && s.Time <= now.AddHours(24)).ToArray();
        bool station = site.Station != null;
        return new($"{current:0.00} m · {(station ? "observed MLLW" : "modeled MSL")}",
            $"Predicted high {Next(true)} · Low {Next(false)}",
            new SciencePlot.Curve(day.Select(s => s.Level).ToArray(), (now - day[0].Time) / (day[^1].Time - day[0].Time), "Now", "+24 h"),
            station ? $"NOAA {site.Station}" : "Open-Meteo / CMEMS", at);
    }

    private async Task<ScienceReading> Marine(string topic, ScienceLocation site, DateTimeOffset now, CancellationToken token)
    {
        var url = FormattableString.Invariant($"https://marine-api.open-meteo.com/v1/marine?latitude={site.Latitude:F4}&longitude={site.Longitude:F4}") +
            "&hourly=sea_surface_temperature,ocean_current_velocity,ocean_current_direction,sea_level_height_msl" +
            "&timeformat=unixtime&cell_selection=sea&past_days=1&forecast_days=3";
        var hourly = (await Json(url, 60, token)).GetProperty("hourly");
        var times = hourly.GetProperty("time").EnumerateArray().Select(n => DateTimeOffset.FromUnixTimeSeconds(n.GetInt64())).ToArray();
        int i = Array.FindLastIndex(times, time => time <= now);
        if (i < 0) throw new InvalidDataException("No current marine forecast.");
        CheckTime(times[i], now, TimeSpan.FromHours(2));
        double At(string key, int index)
        {
            var values = hourly.GetProperty(key);
            if (index >= values.GetArrayLength() || values[index].ValueKind == JsonValueKind.Null)
                throw new InvalidDataException("No marine data here. Choose an offshore location.");
            return Number(values[index]);
        }
        if (topic == "tides")
        {
            var levels = times.Select((t, n) => (t, At("sea_level_height_msl", n))).ToArray();
            return Tides(levels, site, now, levels[i].Item2, times[i]);
        }
        double angle = At("ocean_current_direction", i);
        if (angle is < 0 or > 360) throw new InvalidDataException("Invalid ocean current bearing.");
        return new($"{At("sea_surface_temperature", i):0.0} °C · Sea surface",
            $"Model: {At("ocean_current_velocity", i):0.0} km/h toward {Ephemeris.Bearing(angle)} ({angle:0}°)",
            new SciencePlot.Dial(angle, "CURRENT"), "Open-Meteo / CMEMS", times[i]);
    }

    private async Task<ScienceReading> Rainfall(ScienceLocation site, DateTimeOffset now, CancellationToken token)
    {
        var args = FormattableString.Invariant($"latitude={site.Latitude:F4}&longitude={site.Longitude:F4}&daily=rain_sum") +
            $"&timezone={Uri.EscapeDataString(site.TimeZone)}";
        var last = DateOnly.FromDateTime(site.Local(now).Date).AddDays(-1);
        string dates = FormattableString.Invariant($"start_date={last.AddDays(-29):yyyy-MM-dd}&end_date={last:yyyy-MM-dd}");
        var recent = await Json($"https://api.open-meteo.com/v1/forecast?{args}&{dates}", 180, token);
        static (DateOnly Day, double Rain)[] Values(JsonElement body)
        {
            var daily = body.GetProperty("daily");
            var days = daily.GetProperty("time");
            var rain = daily.GetProperty("rain_sum");
            if (days.GetArrayLength() != rain.GetArrayLength()) throw new InvalidDataException("Incomplete rainfall series.");
            return days.EnumerateArray().Select((d, i) =>
                (DateOnly.ParseExact(d.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture), Number(rain[i]))).ToArray();
        }
        var days = Values(recent);
        if (days.Length != 30 || days.Where((d, i) => d.Day != last.AddDays(i - 29) || d.Rain < 0).Any())
            throw new InvalidDataException("No up-to-date 30-day rain series.");
        // Keep only the validated daily means, independent of the changing forecast cache.
        if (!rainfallNormals.TryGetValue(args, out var means))
        {
            var url = $"https://archive-api.open-meteo.com/v1/archive?{args}&start_date=1991-01-01&end_date=2020-12-31&models=era5";
            var normalDays = Values(JsonSerializer.Deserialize<JsonElement>(await Download(url, token)));
            var first = new DateOnly(1991, 1, 1);
            if (normalDays.Length != new DateOnly(2021, 1, 1).DayNumber - first.DayNumber ||
                normalDays.Where((d, i) => d.Day != first.AddDays(i) || d.Rain < 0).Any())
                throw new InvalidDataException("Incomplete 1991-2020 rainfall baseline.");
            means = normalDays.GroupBy(d => (d.Day.Month, d.Day.Day)).ToDictionary(g => g.Key, g => g.Average(d => d.Rain));
            if (rainfallNormals.Count >= 32) rainfallNormals.Remove(rainfallNormals.Keys.First());
            rainfallNormals.Add(args, means);
        }
        double rain = 0, baseline = 0;
        var cumulative = days.Select(d => rain += d.Rain).ToArray();
        var reference = days.Select(d => baseline += means[(d.Day.Month, d.Day.Day)]).ToArray();
        double week = days[^7..].Sum(d => d.Rain), prior = days[^14..^7].Sum(d => d.Rain);
        return new($"{rain:0.0} mm · 30 days", $"{rain - baseline:+0.0;-0.0;0} mm vs 1991-2020 · Week {week:0.#} vs {prior:0.#} mm prior",
            new SciencePlot.Curve(cumulative, 1, "Model rain", "1991-2020", reference), "Open-Meteo / ERA5");
    }

    private static ScienceReading Sample(string topic) => topic switch
    {
        "voyager" => VoyagerReading((170, 84830), (142, 70860)),
        "iss" => new("Pass · 20:32", "SW to E · Peak 58° · 4m 30s", new SciencePlot.Pass([(225, 10), (190, 38), (145, 58), (110, 36), (90, 10)])),
        "solar" => new("42 spots · Kp 2", "Latest flare C2.1 · Sample illustration", new SciencePlot.Solar([])),
        "earthquakes" => new("5 M2.5+ · 24 hours", "Nearest M3.1 · 48 km away · Depth 8 km",
            new SciencePlot.World(47.674, -122.122, Quakes: [(47.3, -122.45, 3.1), (36, 141, 4.9), (-12, -77, 5.9), (-6, 110, 4.8), (61, -152, 4)])),
        "currents" => new("14.3 °C · Sea surface", "Model: 1.2 km/h toward SW (225°)", new SciencePlot.Dial(225, "CURRENT")),
        "tides" => new("1.60 m · Predicted", "High 06:00 · Low 12:00",
            new SciencePlot.Curve(Enumerable.Range(0, 97).Select(i => 1.6 - Math.Cos(i * Math.PI / 24)).ToArray(), 0, "Now", "+24 h")),
        "rainfall" => new("68 mm · 30 days", "+12 mm vs 1991-2020", new SciencePlot.Curve(
            [0, 4, 4, 12, 13, 17, 28, 35, 48, 48, 54, 62, 62, 68], 1, "Model rain", "1991-2020", [0, 12, 24, 34, 44, 56])),
        _ => throw new InvalidDataException("Missing science sample.")
    };
}
