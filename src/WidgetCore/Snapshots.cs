using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace WidgetCore;

public sealed record Reading(DateTimeOffset At, int Value, string Direction);

public sealed record Snapshot(string Value, DateTimeOffset? At = null, string? Trend = null,
    Reading[]? Series = null, byte[]? Image = null, string? Error = null, string? Detail = null, string? Footer = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public EverydayPlot? Diagram { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public PcUsage? Usage { get; init; }

    public static Snapshot Failure(string error) => new("Unavailable", Error: error);

    public string TimeLabel(DateTimeOffset now)
    {
        if (At == null) return "No reading";
        var age = now - At.Value;
        string prefix = Series == null ? "Checked" : age >= TimeSpan.FromMinutes(15) ? "Stale · reading" : "Reading";
        return $"{prefix} at {At.Value.ToLocalTime():t}";
    }

    public static Snapshot Sample(Recipe recipe, DateTimeOffset now) => recipe.Kind switch
    {
        "glucose" => FromReadings(Enumerable.Range(0, recipe.Hours * 12 + 1)
            .Where(i => i is not (23 or 24 or 25))
            .Select(i => new Reading(now.AddMinutes(-5 * i), 108 + (int)(18 * Math.Sin(i * .21)
                + 9 * Math.Sin(i * .48) + 4 * Math.Sin(i * 1.7)), "Flat")), now, recipe.Hours),
        "status" => new("HTTP 200", now),
        "json" when recipe.Plan != null => EverydayReport.Sample(recipe, now),
        "json" when recipe.Format == "durationSeconds" => new("24 min", now),
        "json" when recipe.Format is "arrivalFromSeconds" or "arrivalTime" => new("4:17 PM", now),
        "json" => new(recipe.Chart switch
        {
            "checks" => recipe.HealthyValue!,
            "battery" => "78", "aqi" => "64", "storm" => "3", "sparkline" => "0.9241",
            _ => "42"
        }, now),
        "rss" => new("A new telescope brings the night sky into focus", now),
        "map" when recipe.SampleImage != null => new("", Image: CardTemplate.ReadImage(recipe.SampleImage)),
        _ => new("")
    };

    public static Snapshot Glucose(JsonElement data, DateTimeOffset now, int hours)
    {
        if (data.ValueKind != JsonValueKind.Array) return Failure("Expected an array of readings.");
        var readings = new List<Reading>();
        foreach (var item in data.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                (item.TryGetProperty("type", out var type) && type.ToString() != "sgv") ||
                !item.TryGetProperty("sgv", out var value) || !int.TryParse(value.ToString(), out int sgv) ||
                sgv is < 39 or > 600) continue;
            DateTimeOffset at;
            if (item.TryGetProperty("date", out var date) && long.TryParse(date.ToString(), out long ms)
                && ms is >= 0 and <= 253402300799999)
                at = DateTimeOffset.FromUnixTimeMilliseconds(ms);
            else if (!item.TryGetProperty("dateString", out var stamp) ||
                !DateTimeOffset.TryParse(stamp.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out at))
                continue;
            readings.Add(new(at, sgv, item.TryGetProperty("direction", out var d) ? d.ToString() : ""));
        }
        return FromReadings(readings, now, hours);
    }

    private static Snapshot FromReadings(IEnumerable<Reading> readings, DateTimeOffset now, int hours)
    {
        var points = readings.Where(p => p.At >= now.AddHours(-hours) && p.At <= now)
            .DistinctBy(p => p.At).OrderBy(p => p.At).ToArray();
        if (points.Length == 0) return Failure("No recent readings.");
        var latest = points[^1];
        var direction = latest.Direction switch
        {
            "DoubleUp" => "↑↑ Rising quickly", "SingleUp" => "↑ Rising", "FortyFiveUp" => "↗ Rising slowly",
            "Flat" => "→ Flat", "FortyFiveDown" => "↘ Falling slowly", "SingleDown" => "↓ Falling",
            "DoubleDown" => "↓↓ Falling quickly", _ => "Trend unavailable"
        };
        return new($"{latest.Value} mg/dL", latest.At, direction, points);
    }

    public static Snapshot Headline(byte[] bytes, DateTimeOffset now)
    {
        using var stream = new MemoryStream(bytes);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024
        });
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName is not ("item" or "entry")) continue;
            using var item = reader.ReadSubtree();
            while (item.Read())
            {
                if (item.Depth != 1 || item.NodeType != XmlNodeType.Element || item.LocalName != "title") continue;
                var text = string.Join(' ', item.ReadElementContentAsString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (text.Length is > 0 and <= 300 && !text.Contains("://") && !text.Contains('<') && !text.Contains("]("))
                    return new(text, now);
                break;
            }
        }
        return Failure("No plain-text headline found.");
    }

    public static Snapshot Metric(JsonElement data, string field, DateTimeOffset now, string? format = null)
    {
        // JsonDocument can defer invalid Unicode errors until a property or value is read.
        try { return JsonField.Read(data, field, now, format); }
        catch (InvalidOperationException) { return Failure("Invalid JSON text."); }
    }
}

public static class Feeds
{
    // A colon cannot occur in the base64 of a legacy protected address.
    public const string BearerPrefix = "bearer:";

    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1024 * 1024
    };

    public static Uri Address(string text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps ||
            address.UserInfo.Length != 0 || address.Fragment.Length != 0)
            throw new InvalidDataException("Enter an HTTPS address without embedded login or fragment.");
        return address;
    }

    public static Uri Query(Recipe recipe, Uri address, DateTimeOffset now)
    {
        if (recipe.Kind != "glucose") return address;
        var start = now.AddHours(-recipe.Hours).ToUnixTimeMilliseconds();
        var end = now.ToUnixTimeMilliseconds();
        var query = address.Query.TrimStart('?');
        return new UriBuilder(address)
        {
            Query = (query.Length == 0 ? "" : query + "&") +
                $"find%5Bdate%5D%5B%24gte%5D={start}&find%5Bdate%5D%5B%24lte%5D={end}&count={recipe.Hours * 60 + 1}"
        }.Uri;
    }

    private static bool ValidBearer(string value) =>
        value.Length is > 0 and <= 4096 && Regex.IsMatch(value, @"\A[A-Za-z0-9._~+/-]+=*\z");

    private static string? Projection(Recipe recipe) => recipe.Plan == null ? recipe.Field :
        recipe.Field + ":" + JsonSerializer.Serialize(recipe.Plan, Recipe.Json);

    public static async Task<string> ProtectJson(Entry old, string address, string? bearer, Func<string, Task<string>> protect)
    {
        var r = old.Recipe;
        if (r.Kind != "json") throw new InvalidDataException("Expected a JSON source.");
        if (bearer == null)
        {
            if (address.Length == 0 && !old.IsAuthenticated && old.ProtectedAddress != null)
                return old.ProtectedAddress;
            return await protect(Address(address).AbsoluteUri);
        }
        var endpoint = AuthenticatedAddress(address, bearer);
        // Protect the endpoint, token and allowed projection together; never retarget a saved token.
        var payload = JsonSerializer.Serialize(new[] { r.Id, r.Source, Projection(r), endpoint.AbsoluteUri, bearer });
        return BearerPrefix + await protect(payload);
    }

    public static Uri AuthenticatedAddress(string address, string bearer)
    {
        if (!ValidBearer(bearer) || address.Length == 0)
            throw new InvalidDataException("Enter both the HTTPS address and a bearer token without the Bearer prefix.");
        return Address(address);
    }

    public static Task<Snapshot> Load(Entry entry, string connection, CancellationToken token) =>
        Load(entry, connection, token, Client);

    internal static Task<Snapshot> Load(Entry entry, string connection, CancellationToken token, HttpClient client)
    {
        var r = entry.Recipe;
        if (!entry.IsAuthenticated) return Request(r, Address(connection), null, token, client);
        try
        {
            if (r.Kind == "json" && JsonSerializer.Deserialize<string[]>(connection) is [var id, var source, var field, string address, string bearer]
                && id == r.Id && source == r.Source && field == Projection(r) && ValidBearer(bearer))
                return Request(r, Address(address), bearer, token, client);
        }
        catch (JsonException) { return Task.FromResult(Snapshot.Failure("Invalid saved connection. Reconnect it in Widget Canvas.")); }
        return Task.FromResult(Snapshot.Failure("Can't open this source. Reconnect it in Widget Canvas."));
    }

    public static Task<Snapshot> Load(Recipe recipe, Uri address, CancellationToken token) =>
        Request(recipe, address, null, token, Client);

    private static async Task<Snapshot> Request(Recipe recipe, Uri address, string? bearer, CancellationToken token, HttpClient client)
    {
        var now = DateTimeOffset.UtcNow;
        try
        {
            bool status = recipe.Kind == "status";
            using var request = new HttpRequestMessage(HttpMethod.Get, Query(recipe, address, now));
            if (bearer != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            using var response = await client.SendAsync(request,
                status ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead, token);
            string code = $"HTTP {(int)response.StatusCode}";
            if (status) return new(code, now);
            if (bearer != null && response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                return Snapshot.Failure($"{code}. Check the token and its read permissions in Source.");
            if (!response.IsSuccessStatusCode) return Snapshot.Failure(code);
            var bytes = await response.Content.ReadAsByteArrayAsync(token);
            if (recipe.Kind == "map") return new("", now, Image: bytes);
            if (recipe.Kind == "rss") return Snapshot.Headline(bytes, now);
            using var json = JsonDocument.Parse(bytes);
            if (recipe.Kind == "glucose") return Snapshot.Glucose(json.RootElement, now, recipe.Hours);
            var result = recipe.Plan == null ? Snapshot.Metric(json.RootElement, recipe.Field!, now, recipe.Format)
                : EverydayReport.Read(recipe, json.RootElement, DateTimeOffset.UtcNow);
            if (bearer != null && result.Value is "unknown" or "unavailable" &&
                (recipe.Field == "state" || recipe.Field!.EndsWith(".state", StringComparison.Ordinal)))
                return Snapshot.Failure("The sensor has no current reading.");
            return bearer != null && result.Value.Contains(bearer, StringComparison.Ordinal)
                ? Snapshot.Failure("Unexpected response from this source.") : result;
        }
        catch (JsonException) { return Snapshot.Failure("Invalid JSON response."); }
        catch (XmlException) { return Snapshot.Failure("Invalid RSS or Atom response."); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Snapshot.Failure("Request timed out."); }
        catch (HttpRequestException) { return Snapshot.Failure("Offline or request failed."); }
    }
}
