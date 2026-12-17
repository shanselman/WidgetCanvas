using CosineKitty;
using SGPdotNET.CoordinateSystem;
using SGPdotNET.Observation;
using SGPdotNET.Propagation.Bodies;
using SGPdotNET.Util;

namespace WidgetCore;

internal static class IssPass
{
    internal static ScienceReading Find(string elements, ScienceLocation site, DateTimeOffset now, CancellationToken token)
    {
        var lines = elements.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length is not (2 or 3) || !lines[^2].StartsWith("1 25544", StringComparison.Ordinal) ||
            !lines[^1].StartsWith("2 25544", StringComparison.Ordinal) || !Checksum(lines[^2]) || !Checksum(lines[^1]))
            throw new InvalidDataException("No ISS orbital elements.");
        var satellite = new Satellite(lines[^2], lines[^1]);
        var epoch = new DateTimeOffset(DateTime.SpecifyKind(satellite.Tle.Epoch, DateTimeKind.Utc));
        if (now - epoch > TimeSpan.FromDays(3) || epoch - now > TimeSpan.FromDays(1))
            throw new InvalidDataException("ISS orbital elements are out of date.");
        var station = new GroundStation(new GeodeticCoordinate(Angle.FromDegrees(site.Latitude), Angle.FromDegrees(site.Longitude), 0));
        var observer = new Observer(site.Latitude, site.Longitude, 0);
        var start = now.UtcDateTime;
        for (int day = 0; day < 4; day++)
        {
            token.ThrowIfCancellationRequested();
            var passes = station.Observe(satellite, start.AddDays(day), start.AddDays(day + 1), TimeSpan.FromSeconds(30),
                Angle.FromDegrees(10), resolution: 0);
            foreach (var pass in passes)
            {
                var path = new List<(double Azimuth, double Elevation)>();
                var first = pass.Start;
                for (var time = pass.Start; time <= pass.End; time = time.AddSeconds(10))
                {
                    token.ThrowIfCancellationRequested();
                    if (time < start || Ephemeris.Horizontal(Body.Sun, new AstroTime(time), observer).altitude > -6 ||
                        !Sunlit(satellite.Predict(time).Position, Sun.Predict(time).Position))
                    {
                        if (path.Count >= 3) break;
                        path.Clear();
                        continue;
                    }
                    if (path.Count == 0) first = time;
                    var point = station.Observe(satellite, time);
                    path.Add((point.Azimuth.Degrees, point.Elevation.Degrees));
                }
                if (path.Count < 3) continue;
                var local = site.Local(new DateTimeOffset(DateTime.SpecifyKind(first, DateTimeKind.Utc)));
                string directions = $"{Ephemeris.Bearing(path[0].Azimuth)} to {Ephemeris.Bearing(path[^1].Azimuth)}";
                return new($"Possible pass · {local:ddd HH:mm}",
                    $"{directions} · Peak {path.Max(x => x.Elevation):0}° · {Ephemeris.Duration((path.Count - 1) * 10)}",
                    new SciencePlot.Pass(path.ToArray()), "CelesTrak TLE", epoch);
            }
        }
        return new("No pass in 4 days", "Sunlit ISS above 10° with the Sun below -6°",
            new SciencePlot.Pass([]), "CelesTrak TLE", epoch);
    }

    private static bool Checksum(string line)
    {
        if (line.Length != 69) return false;
        int sum = 0;
        foreach (char c in line.AsSpan(0, 68))
            sum += char.IsAsciiDigit(c) ? c - '0' : c == '-' ? 1 : 0;
        return line[68] - '0' == sum % 10;
    }

    // Cylindrical Earth shadow approximation. Both vectors are Earth-centered in km.
    private static bool Sunlit(Vector3 station, Vector3 sun)
    {
        double alongSun = (station.X * sun.X + station.Y * sun.Y + station.Z * sun.Z) / sun.Length;
        return alongSun >= 0 || station.Length * station.Length - alongSun * alongSun > 6378d * 6378;
    }
}
