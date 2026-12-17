using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace WidgetCore;

public sealed record ScienceLocation(string Name, [property: JsonRequired] double Latitude,
    [property: JsonRequired] double Longitude, string TimeZone, string? Station = null)
{
    public static readonly ScienceLocation Redmond = new("Redmond, WA", 47.674, -122.122, "America/Los_Angeles");

    [JsonIgnore]
    public TimeZoneInfo Zone => TimeZoneInfo.FindSystemTimeZoneById(TimeZone);

    public DateTimeOffset Local(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, Zone);

    internal void Validate(string topic)
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 40 || Name.Any(char.IsControl) ||
            Name.Contains("://") || Name.Contains("${") || Name.Contains("](") || Name.Contains('<'))
            throw new InvalidDataException("Use a short, plain location name.");
        if (Latitude is not (>= -90 and <= 90) || Longitude is not (>= -180 and <= 180))
            throw new InvalidDataException("Latitude must be -90 to 90 and longitude -180 to 180.");
        if (string.IsNullOrWhiteSpace(TimeZone) || TimeZone.Length > 80 ||
            !TimeZoneInfo.TryConvertIanaIdToWindowsId(TimeZone, out _) || !TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out _))
            throw new InvalidDataException("Use an IANA time zone such as America/Los_Angeles or Europe/London.");
        if (Station != null && (topic != "tides" || !Regex.IsMatch(Station, @"\A[0-9]{7}\z")))
            throw new InvalidDataException("Only tides accepts a seven-digit NOAA station ID.");
    }
}

public sealed record ScienceTopic(string Topic, string Title, string Group, string Icon, int Minutes, string Description,
    string? Provider = null, string? Disclosure = null, ScienceLocation? Location = null, bool Featured = false)
{
    public static IReadOnlyList<ScienceTopic> All { get; } = Load();

    private static ScienceTopic[] Load()
    {
        using var file = typeof(ScienceTopic).Assembly.GetManifestResourceStream("Science.json")
            ?? throw new InvalidDataException("Missing science catalog.");
        return JsonSerializer.Deserialize<ScienceTopic[]>(file, Recipe.Json) ?? throw new InvalidDataException("Empty science catalog.");
    }

    public static ScienceTopic Find(string? topic) => All.FirstOrDefault(t => t.Topic == topic)
        ?? throw new InvalidDataException("Choose a topic from the science catalog.");

    public Recipe Create() => Recipe.Example("science") with { Id = $"science-{Topic}", Title = Title, Topic = Topic };
}

public sealed record ScienceReading(string Value, string Detail, SciencePlot Plot, string? Source = null,
    DateTimeOffset? Observed = null);

// Data, not drawing commands from a feed. The native renderer owns all drawing and colors.
public abstract record SciencePlot
{
    public sealed record Moon(double Phase, double Fraction, double Longitude, double Latitude,
        (double X, double Y)[]? Path = null) : SciencePlot;
    public sealed record Sky(SkyObject[] Objects, (int A, int B)[] Lines) : SciencePlot;
    public sealed record Jupiter((string Name, double X, double Y, bool Behind)[] Moons) : SciencePlot;
    public sealed record Orbits((string Name, double Longitude)[] Planets) : SciencePlot;
    public sealed record Dial(double Angle, string Label, double? Length = null) : SciencePlot;
    public sealed record Bars((string Name, double Amount, string Label)[] Items) : SciencePlot;
    public sealed record Curve(double[] Values, double Marker, string Start, string End, double[]? Reference = null) : SciencePlot;
    public sealed record World(double Latitude, double Longitude, double? SunLatitude = null, double? SunLongitude = null,
        (double Lat, double Lon, double Magnitude)[]? Quakes = null) : SciencePlot;
    public sealed record Events((string Name, string When)[] Items) : SciencePlot;
    public sealed record Solar(byte[] Image) : SciencePlot;
    public sealed record Pass((double Azimuth, double Elevation)[] Track) : SciencePlot;
}

public sealed record SkyObject(string Name, double Azimuth, double Altitude, double Magnitude, bool Planet = false);
