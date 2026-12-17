using System.Globalization;
using System.Text.Json.Serialization;

namespace WidgetCore;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(EverydayPlan.Call), "call")]
[JsonDerivedType(typeof(EverydayPlan.Runway), "runway")]
[JsonDerivedType(typeof(EverydayPlan.Build), "build")]
[JsonDerivedType(typeof(EverydayPlan.Mouse), "mouse")]
[JsonDerivedType(typeof(EverydayPlan.Sound), "sound")]
[JsonDerivedType(typeof(EverydayPlan.Sun), "sun")]
[JsonDerivedType(typeof(EverydayPlan.Laundry), "laundry")]
[JsonDerivedType(typeof(EverydayPlan.Dinner), "dinner")]
[JsonDerivedType(typeof(EverydayPlan.Print), "print")]
[JsonDerivedType(typeof(EverydayPlan.Flakes), "flakes")]
[JsonDerivedType(typeof(EverydayPlan.Docks), "docks")]
[JsonDerivedType(typeof(EverydayPlan.Pool), "pool")]
public record EverydayPlan
{
    public sealed record Hours(string Name, string TimeZone, string Start, string End);
    public sealed record Call(Hours First, Hours Second) : EverydayPlan;
    public sealed record Runway(string Drive, int Mbps, [property: JsonRequired] int ReserveGB) : EverydayPlan;
    public sealed record Build(double BudgetMB) : EverydayPlan;
    public sealed record Mouse : EverydayPlan;
    public sealed record Sound : EverydayPlan;
    public sealed record Sun(ScienceLocation Site, [property: JsonRequired] int Bearing, int HalfAngle) : EverydayPlan;
    public sealed record Change(string At, [property: JsonRequired] int Value);
    public sealed record Laundry(int Minutes, Change[] CentsPerKwh) : EverydayPlan;
    public sealed record Dish(string Name, int Minutes);
    public sealed record Dinner(string Serve, Dish[] Dishes) : EverydayPlan;
    public sealed record Print : EverydayPlan;
    public sealed record Flakes(string Test) : EverydayPlan;
    public sealed record Docks(string StationId, string Name) : EverydayPlan;
    public sealed record Pool(int Lanes, Change[] Schedule) : EverydayPlan;

    [JsonIgnore] public bool DesktopOnly => this is Mouse or Sound or Runway or Build or Print or Flakes;
    [JsonIgnore] public bool Editable => this is Call or Runway or Build or Sun or Laundry or Dinner or Flakes or Docks or Pool;

    internal static int Minute(string time)
    {
        if (!TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            throw new InvalidDataException("Use 24-hour times such as 08:30 or 17:00.");
        return parsed.Hour * 60 + parsed.Minute;
    }

    private static bool Label(string? name, int length = 20) => !string.IsNullOrWhiteSpace(name) &&
        name.Length <= length && !name.Any(char.IsControl) && !name.Contains("://") && !name.Contains("${") &&
        !name.Contains("](") && !name.Contains('<');

    private static bool Valid(Hours? h) => h != null && Label(h.Name, 12) && Minute(h.Start) != Minute(h.End) &&
        Label(h.TimeZone, 80) && TimeZoneInfo.TryConvertIanaIdToWindowsId(h.TimeZone, out _) &&
        TimeZoneInfo.TryFindSystemTimeZoneById(h.TimeZone, out _);

    private static bool Ordered(Change[]? entries, int max)
    {
        if (entries is not { Length: >= 1 and <= 24 } || entries[0]?.At != "00:00") return false;
        int previous = -1;
        foreach (var item in entries)
        {
            if (item == null || item.Value < 0 || item.Value > max || Minute(item.At) <= previous) return false;
            previous = Minute(item.At);
        }
        return true;
    }

    internal void Validate(Recipe recipe)
    {
        bool feed = this is Build or Print or Flakes or Docks;
        if (recipe.Version != 2 || recipe.Kind != (feed ? "json" : "everyday") ||
            recipe.Chart != null || recipe.Latitude != null || recipe.Longitude != null ||
            !feed && (recipe.Source != null || recipe.Field != null) ||
            recipe.Format != (this is Print ? "arrivalTime" : null))
            throw new InvalidDataException("Use a local everyday plan or a matching JSON report, without a chart.");

        string? error = this switch
        {
            Call c => Valid(c.First) && Valid(c.Second) ? null : "Give both schedules a short name, IANA zone and distinct hours.",
            Runway r => r.Drive is { Length: 1 } && char.IsAsciiLetter(r.Drive[0]) && r.Mbps is >= 1 and <= 10000 &&
                r.ReserveGB is >= 0 and <= 100000 ? null : "Use a fixed drive letter, 1–10000 Mbps and 0–100000 GB reserve.",
            Build b => b.BudgetMB is > 0 and <= 1000000 ? null : "Set a positive budget in MB (up to 1000000).",
            Mouse or Sound or Print => null,
            Sun s => s.Site != null && s.Bearing is >= 0 and < 360 && s.HalfAngle is > 0 and <= 90 ? null :
                "Set the public site, compass bearing 0–359° and half-angle 1–90°.",
            Laundry l => l.Minutes is >= 1 and <= 720 && Ordered(l.CentsPerKwh, 10000) ? null :
                "Set a 1–720 minute cycle and ordered prices (0–10000 cents/kWh) beginning at 00:00.",
            Dinner d => Minute(d.Serve) >= 0 && d.Dishes is { Length: >= 1 and <= 5 } &&
                d.Dishes.All(i => i != null && Label(i.Name, 16) && i.Minutes is >= 1 and <= 720) ? null :
                "Set serving time and 1–5 named dishes with 1–720 minutes each.",
            Flakes f => Label(f.Test, 32) ? null : "Give the test a short, public label.",
            Docks d => Label(d.Name) && Label(d.StationId, 64) ? null : "Give the station a short name and public ID.",
            Pool p => p.Lanes is >= 1 and <= 16 && Ordered(p.Schedule, p.Lanes) ? null :
                "Use 1–16 lanes and ordered lap-lane counts beginning at 00:00.",
            _ => "Choose a supported plan type."
        };
        if (error != null) throw new InvalidDataException(error);
        if (this is Sun sun) sun.Site.Validate("sun-path");
    }
}

// Only the host turns these measurements into pixels. No drawing commands come from a feed.
public abstract record EverydayPlot
{
    public sealed record Row(string Label, int[] Levels, string Caption);
    public sealed record Timeline(Row[] Rows, double Marker, string Start, string End) : EverydayPlot;
    public sealed record Storage(double Hours, int Mbps) : EverydayPlot;
    public sealed record Budget(double Limit, double Margin) : EverydayPlot;
    public sealed record Displays(System.Drawing.Rectangle[] Screens, System.Drawing.Point? Pointer) : EverydayPlot;
    public sealed record Audio(bool? MicMuted, bool? OutputMuted) : EverydayPlot;
    public sealed record Sunlight(double[] Altitudes, bool[] Exposed, double Now) : EverydayPlot;
    public sealed record Finish(DateTimeOffset Checked, DateTimeOffset Estimate) : EverydayPlot;
    public sealed record Runs(int[] Retries) : EverydayPlot;
    public sealed record Rack(int Free, int Occupied, int Disabled) : EverydayPlot;
    public sealed record Lanes(int Total, int Scheduled, int Next, string Change) : EverydayPlot;
}
