using System.Text.Json;
using CosineKitty;
using static CosineKitty.Astronomy;

namespace WidgetCore;

internal static class SkyChart
{
    private static readonly (Spherical Position, string Name, double Magnitude)[] Stars;
    private static readonly (int A, int B)[] Lines;

    static SkyChart()
    {
        using var file = typeof(SkyChart).Assembly.GetManifestResourceStream("Sky.json")
            ?? throw new InvalidDataException("Missing sky catalog.");
        using var catalog = JsonDocument.Parse(file);
        Stars = catalog.RootElement.GetProperty("stars").EnumerateArray().Select(row =>
            (new Spherical(row[1].GetDouble(), row[0].GetDouble(), 1), row[3].GetString()!, row[2].GetDouble())).ToArray();
        Lines = catalog.RootElement.GetProperty("lines").EnumerateArray().SelectMany(path =>
            Enumerable.Range(1, path.GetArrayLength() - 1).Select(i => (path[i - 1].GetInt32(), path[i].GetInt32()))).ToArray();
    }

    internal static ScienceReading Calculate(AstroTime time, Observer observer)
    {
        var rotation = Rotation_EQJ_HOR(time, observer);
        var objects = new List<SkyObject>(Stars.Length + 6);
        foreach (var star in Stars)
        {
            var hor = HorizonFromVector(RotateVector(rotation, VectorFromSphere(star.Position, time)), Refraction.None);
            objects.Add(new(star.Name, hor.lon, hor.lat, star.Magnitude));
        }
        Body[] bodies = [Body.Mercury, Body.Venus, Body.Mars, Body.Jupiter, Body.Saturn, Body.Moon];
        foreach (var body in bodies)
        {
            var hor = Ephemeris.Horizontal(body, time, observer);
            if (hor.altitude >= 0) objects.Add(new(body.ToString(), hor.azimuth, hor.altitude, -1, true));
        }
        var zenith = EquatorFromVector(RotateVector(Rotation_HOR_EQJ(time, observer), new AstroVector(0, 0, 1, time)));
        var constellation = Constellation(zenith.ra, zenith.dec);
        var targets = objects.Where(o => o.Planet).OrderByDescending(o => o.Altitude).Take(3)
            .Select(o => $"{o.Name} {Ephemeris.Bearing(o.Azimuth)}").ToArray();
        string sky = Ephemeris.Horizontal(Body.Sun, time, observer).altitude switch
        {
            >= 0 => "Daylight", >= -18 => "Twilight", _ => "Night"
        };
        return new($"{constellation.Name} overhead", targets.Length > 0 ? $"{sky} · {string.Join(", ", targets)}" : $"{sky} · North up, east left",
            new SciencePlot.Sky(objects.ToArray(), Lines));
    }
}
