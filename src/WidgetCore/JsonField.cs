using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WidgetCore;

internal static class JsonField
{
    private const int MaxItems = 1024;
    private const string Segment = @"(?<part>[\w-]+|\[[\w-]+=[\w.-]+\])";

    public static CaptureCollection? Parse(string? field)
    {
        if (field is not { Length: > 0 and <= 100 }) return null;
        // Dots inside an exact-match selector belong to its value (e.g. a sensor entity ID).
        var match = Regex.Match(field, @"\A" + Segment + @"(?:\." + Segment + @"){0,7}\z");
        return match.Success ? match.Groups["part"].Captures : null;
    }

    public static Snapshot Read(JsonElement data, string field, DateTimeOffset now, string? format)
        => Select(data, field, value => Scalar(value, now, format));

    internal static Snapshot Select(JsonElement data, string field, Func<JsonElement, Snapshot> project)
    {
        var parts = Parse(field);
        if (parts == null) return Snapshot.Failure("Invalid JSON field.");
        foreach (Capture segment in parts)
        {
            string part = segment.Value;
            if (data.ValueKind == JsonValueKind.Array)
            {
                if (data.GetArrayLength() > MaxItems) return Snapshot.Failure("JSON array exceeds 1024 items.");
                if (part[0] == '[')
                {
                    int split = part.IndexOf('=');
                    string key = part[1..split], value = part[(split + 1)..^1];
                    JsonElement? selected = null;
                    foreach (var row in data.EnumerateArray())
                    {
                        if (!Property(row, key, out var id) || id.ValueKind != JsonValueKind.String)
                            return Snapshot.Failure("Expected a unique text key on each array item.");
                        if (!id.ValueEquals(value)) continue;
                        if (selected != null) return Snapshot.Failure("Multiple JSON items matched.");
                        selected = row;
                    }
                    if (selected == null) return Snapshot.Failure("No matching JSON item.");
                    data = selected.Value;
                }
                else
                {
                    if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
                        part.Length > 1 && part[0] == '0' || index >= MaxItems)
                        return Snapshot.Failure("Invalid JSON array index.");
                    if (index >= data.GetArrayLength()) return Snapshot.Failure("JSON array index not found.");
                    data = data[index];
                }
            }
            else if (part[0] == '[' || !Property(data, part, out data))
                return Snapshot.Failure("JSON field missing or ambiguous.");
        }
        return project(data);
    }

    internal static Snapshot Scalar(JsonElement data, DateTimeOffset now, string? format)
    {
        if (data.ValueKind is not (JsonValueKind.Number or JsonValueKind.String or JsonValueKind.True or JsonValueKind.False))
            return Snapshot.Failure("Expected a short text or numeric value.");
        string text = data.ToString();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 80 || text.Contains("://") || text.Any(char.IsControl))
            return Snapshot.Failure("Expected a short text or numeric value.");
        if (format == "arrivalTime")
        {
            // Without an offset the provider's local time could be mistaken for the PC's.
            if (data.ValueKind != JsonValueKind.String || !Regex.IsMatch(text, @"T.*(?:Z|[+-][0-9]{2}:[0-9]{2})\z")
                || !data.TryGetDateTimeOffset(out var arrival))
                return Snapshot.Failure("Expected an ISO 8601 arrival time with Z or a UTC offset.");
            if (arrival < now) return Snapshot.Failure("The route's arrival time has passed. Check the source.");
            return Arrival(arrival, now);
        }
        if (format is "durationSeconds" or "arrivalFromSeconds")
        {
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds))
                return Snapshot.Failure("Expected travel time in whole, non-negative seconds.");
            if (format == "arrivalFromSeconds")
            {
                if ((DateTimeOffset.MaxValue - now).TotalSeconds < seconds)
                    return Snapshot.Failure("Travel time is outside the supported date range.");
                return Arrival(now.AddSeconds(seconds), now);
            }
            int minutes = seconds / 60 + (seconds % 60 == 0 ? 0 : 1);
            text = minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60} min";
        }
        return new(text, now);
    }

    private static Snapshot Arrival(DateTimeOffset arrival, DateTimeOffset now)
    {
        var local = arrival.ToLocalTime();
        return new(local.ToString(local.Date == now.ToLocalTime().Date ? "t" : "g", CultureInfo.CurrentCulture), now);
    }

    // TryGetProperty silently takes the last of several properties with the same name.
    private static bool Property(JsonElement item, string key, out JsonElement value)
    {
        value = default;
        if (item.ValueKind != JsonValueKind.Object) return false;
        foreach (var property in item.EnumerateObject())
        {
            if (!property.NameEquals(key)) continue;
            if (value.ValueKind != JsonValueKind.Undefined) return false;
            value = property.Value;
        }
        return value.ValueKind != JsonValueKind.Undefined;
    }
}
