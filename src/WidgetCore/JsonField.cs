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
        if (data.ValueKind is not (JsonValueKind.Number or JsonValueKind.String or JsonValueKind.True or JsonValueKind.False))
            return Snapshot.Failure("Expected a short text or numeric value.");
        string text = data.ToString();
        if (text.Length is 0 or > 80 || text.Contains("://") || text.Any(char.IsControl))
            return Snapshot.Failure("Expected a short text or numeric value.");
        if (format is "durationSeconds" or "arrivalFromSeconds")
        {
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds))
                return Snapshot.Failure("Expected travel time in whole, non-negative seconds.");
            if (format == "arrivalFromSeconds")
            {
                var start = now.ToLocalTime();
                var arrival = now.AddSeconds(seconds).ToLocalTime();
                return new(arrival.ToString(start.Date == arrival.Date ? "t" : "g", CultureInfo.CurrentCulture), now);
            }
            int minutes = seconds / 60 + (seconds % 60 == 0 ? 0 : 1);
            text = minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60} min";
        }
        return new(text, now);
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
