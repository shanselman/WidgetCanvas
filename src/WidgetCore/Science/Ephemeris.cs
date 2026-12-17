using CosineKitty;
using static CosineKitty.Astronomy;

namespace WidgetCore;

public static class Ephemeris
{
    private static readonly Body[] Planets =
        [Body.Mercury, Body.Venus, Body.Earth, Body.Mars, Body.Jupiter, Body.Saturn, Body.Uranus, Body.Neptune];

    public static ScienceReading Calculate(string topic, ScienceLocation site, DateTimeOffset now)
    {
        var t = new AstroTime(now.UtcDateTime);
        var observer = new Observer(site.Latitude, site.Longitude, 0);
        return topic switch
        {
            "moon" or "libration" => Moon(t, site, topic == "libration"),
            "sky" => SkyChart.Calculate(t, observer),
            "jupiter" => Jupiter(t),
            "planets" => PlanetMap(t),
            "mars" => Mars(t),
            "meteors" => Meteors(t, site, observer),
            "terminator" => Daylight(t, observer),
            "sun-path" or "sundial" => Sun(t, site, observer, topic == "sundial"),
            "calendar" => Calendar(t, site),
            "light-time" => LightTimes(t),
            _ => throw new InvalidDataException("This topic requires a science provider.")
        };
    }

    internal static Topocentric Horizontal(Body body, AstroTime t, Observer observer)
    {
        var eq = Equator(body, t, observer, EquatorEpoch.OfDate, Aberration.Corrected);
        return Horizon(t, observer, eq.ra, eq.dec, Refraction.None);
    }

    public static string Bearing(double angle)
    {
        string[] points = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
        return points[(int)Math.Floor(((angle % 360 + 360) % 360 + 22.5) / 45) % 8];
    }

    private static string When(AstroTime time, ScienceLocation site) => $"{site.Local(time.ToUtcDateTime()):MMM d, HH:mm}";

    private static ScienceReading Moon(AstroTime t, ScienceLocation site, bool wobble)
    {
        double phase = MoonPhase(t);
        double lit = Illumination(Body.Moon, t).phase_fraction;
        var lib = Libration(t);
        var disk = new SciencePlot.Moon(phase, lit, lib.elon, lib.elat);
        if (wobble)
        {
            var path = Enumerable.Range(-56, 113).Select(i =>
            {
                var p = Libration(t.AddDays(i / 4d));
                return (p.elon, p.elat);
            }).ToArray();
            return new($"Lon {lib.elon:+0.0;-0.0;0}° · Lat {lib.elat:+0.0;-0.0;0}°",
                $"{lib.dist_km:N0} km away · Apparent diameter {lib.diam_deg * 60:0.0}′",
                disk with { Path = path }, "NASA / GSFC");
        }
        string name = phase switch
        {
            < 1 or >= 359 => "New moon",
            < 89 => "Waxing crescent",
            < 91 => "First quarter",
            < 179 => "Waxing gibbous",
            < 181 => "Full moon",
            < 269 => "Waning gibbous",
            < 271 => "Last quarter",
            _ => "Waning crescent"
        };
        double age = t.ut - SearchMoonPhase(0, t, -32).ut;
        var next = SearchMoonPhase(180, t, 32);
        return new($"{name} · {lit:P0}", $"Age {age:0.0} days · Next full moon {When(next, site)}", disk, "NASA / GSFC");
    }

    private static ScienceReading Jupiter(AstroTime t)
    {
        var j = GeoVector(Body.Jupiter, t, Aberration.None);
        var moons = JupiterMoons(t.AddDays(-j.Length() / C_AUDAY));
        // Project geocentric J2000 vectors on the local sky plane, east to the right.
        double ra = Math.Atan2(j.y, j.x), dec = Math.Asin(j.z / j.Length());
        (string, double, double, bool) Project(string name, StateVector m)
        {
            double east = m.y * Math.Cos(ra) - m.x * Math.Sin(ra);
            double north = m.z * Math.Cos(dec) - (m.x * Math.Cos(ra) + m.y * Math.Sin(ra)) * Math.Sin(dec);
            double scale = KM_PER_AU / JUPITER_EQUATORIAL_RADIUS_KM;
            return (name, east * scale, north * scale, m.x * j.x + m.y * j.y + m.z * j.z > 0);
        }
        var disk = new SciencePlot.Jupiter([Project("Io", moons.io), Project("Europa", moons.europa),
            Project("Ganymede", moons.ganymede), Project("Callisto", moons.callisto)]);
        return new("Galilean moons", "West to east: " + string.Join(", ", disk.Moons.OrderBy(m => m.X).Select(m => m.Name)), disk);
    }

    private static ScienceReading PlanetMap(AstroTime t)
    {
        var planets = Planets.Select(b => (b.ToString(), EclipticLongitude(b, t))).ToArray();
        var closest = Planets.Where(b => b != Body.Earth).MinBy(b => GeoVector(b, t, Aberration.None).Length());
        return new($"{closest} is nearest", $"{GeoVector(closest, t, Aberration.None).Length():0.00} AU from Earth · Orbit spacing not to scale",
            new SciencePlot.Orbits(planets));
    }

    private static ScienceReading Mars(AstroTime t)
    {
        // NASA Mars24, AM2000 equation 22. Airy-0 is the Martian prime meridian.
        double sol = (t.tt - 4.5) / 1.0274912517 + 44796 - 0.0009626;
        var clock = TimeSpan.FromDays(sol - Math.Floor(sol));
        double km = GeoVector(Body.Mars, t, Aberration.None).Length() * KM_PER_AU;
        return new($"{clock:hh\\:mm} MTC · Sol {Math.Floor(sol):0}",
            $"Mean time at Airy-0 · {km / 1e6:0.0} million km from Earth",
            new SciencePlot.Dial(clock.TotalHours * 15, "MARS  /  24 H"));
    }

    internal static string Duration(double seconds)
    {
        var d = TimeSpan.FromSeconds(Math.Round(seconds));
        return d.TotalHours >= 1 ? $"{(int)d.TotalHours}h {d.Minutes:00}m" : $"{d.Minutes}m {d.Seconds:00}s";
    }

    private static ScienceReading LightTimes(AstroTime t)
    {
        var times = Planets.Prepend(Body.Sun).Where(body => body != Body.Earth).Select(body =>
        {
            double seconds = GeoVector(body, t, Aberration.None).Length() * 86400 / C_AUDAY;
            return (body.ToString(), seconds, Duration(seconds));
        }).ToArray();
        return new($"Sun to Earth · {times[0].Item3}", "One-way light time at the current distance",
            new SciencePlot.Bars(times));
    }

    private static ScienceReading Daylight(AstroTime t, Observer observer)
    {
        var sun = EquatorFromVector(RotateVector(Rotation_EQJ_EQD(t), GeoVector(Body.Sun, t, Aberration.Corrected)));
        double lon = (sun.ra - SiderealTime(t)) * 15;
        lon = (lon + 540) % 360 - 180;
        double alt = Horizontal(Body.Sun, t, observer).altitude;
        string sky = alt switch { >= 0 => "Daylight", >= -6 => "Civil twilight", >= -12 => "Nautical twilight",
            >= -18 => "Astronomical twilight", _ => "Night" };
        return new($"{sky} · Sun {alt:0.0}°", $"Subsolar point {Math.Abs(sun.dec):0.0}°{(sun.dec >= 0 ? "N" : "S")}, " +
            $"{Math.Abs(lon):0.0}°{(lon >= 0 ? "E" : "W")}",
            new SciencePlot.World(observer.latitude, observer.longitude, sun.dec, lon));
    }

    private static AstroTime Midnight(DateTime day, ScienceLocation site)
    {
        var zone = site.Zone;
        // Some time zones advance their clocks at midnight.
        while (zone.IsInvalidTime(day)) day = day.AddMinutes(1);
        return new AstroTime(TimeZoneInfo.ConvertTimeToUtc(day, zone));
    }

    private static ScienceReading Sun(AstroTime t, ScienceLocation site, Observer observer, bool shadow)
    {
        var sun = Horizontal(Body.Sun, t, observer);
        if (shadow)
        {
            double azimuth = (sun.azimuth + 180) % 360;
            if (sun.altitude <= 0)
            {
                var next = SearchRiseSet(Body.Sun, observer, Direction.Rise, t, 370);
                return new("No daylight shadow", next == null ? "Sun below horizon" : $"Next sunrise {When(next, site)}",
                    new SciencePlot.Dial(azimuth, "NIGHT"));
            }
            double length = 1 / Math.Tan(sun.altitude * DEG2RAD);
            return new($"{length:0.00} m · {Bearing(azimuth)}", $"1 m vertical rod · Shadow bearing {azimuth:0}°",
                new SciencePlot.Dial(azimuth, "SHADOW", length));
        }
        var date = site.Local(t.ToUtcDateTime()).Date;
        var start = Midnight(date, site);
        double span = Midnight(date.AddDays(1), site).ut - start.ut;
        var rise = SearchRiseSet(Body.Sun, observer, Direction.Rise, start, span);
        var set = SearchRiseSet(Body.Sun, observer, Direction.Set, start, span);
        var morning = SearchAltitude(Body.Sun, observer, Direction.Rise, start, span, 6);
        var evening = SearchAltitude(Body.Sun, observer, Direction.Set, start, span, 6);
        string At(AstroTime? time) => time == null ? "none" : $"{site.Local(time.ToUtcDateTime()):HH:mm}";
        double[] path = Enumerable.Range(0, 97).Select(i => Horizontal(Body.Sun, start.AddDays(i * span / 96), observer).altitude).ToArray();
        string light = morning != null && evening != null ? $" · Golden to {At(morning)} / from {At(evening)}" : "";
        return new($"Sun {sun.altitude:0.0}° · {Bearing(sun.azimuth)}", $"Rise {At(rise)} · Set {At(set)}{light}",
            new SciencePlot.Curve(path, (t.ut - start.ut) / span, "00:00", "24:00"));
    }

    private static ScienceReading Meteors(AstroTime t, ScienceLocation site, Observer observer)
    {
        // Annual approximate peak solar longitudes and radiant RA/Dec, not an outburst forecast.
        (string Name, double Peak, double Ra, double Dec)[] showers =
        [
            ("Quadrantids", 283.15, 230, 49), ("Lyrids", 32.32, 271, 34), ("Eta Aquariids", 45.5, 338, -1),
            ("S. Delta Aquariids", 127, 340, -16), ("Perseids", 140, 48, 58), ("Orionids", 208, 95, 16),
            ("Leonids", 235.27, 152, 22), ("Geminids", 262.2, 112, 33), ("Ursids", 270.7, 217, 76)
        ];
        double sun = SunPosition(t).elon;
        var peaks = showers.OrderBy(s => (s.Peak - sun + 360) % 360).Take(3).Select(s =>
        {
            var estimate = t.AddDays((s.Peak - sun + 360) % 360 * 365.2422 / 360);
            var peak = SearchSunLongitude(s.Peak, estimate.AddDays(-5), 10);
            var local = site.Local(peak.ToUtcDateTime());
            var night = Midnight(local.Date.AddDays(local.Hour >= 12 ? 1 : 0), site);
            double best = Enumerable.Range(-6, 13).Select(i => night.AddDays(i / 24d))
                .Where(at => Horizontal(Body.Sun, at, observer).altitude < -12)
                .Select(at => Horizon(at, observer, s.Ra / 15, s.Dec, Refraction.None).altitude)
                .DefaultIfEmpty(-90).Max();
            var moon = Illumination(Body.Moon, peak).phase_fraction;
            return (s.Name, Date: $"{local:MMM d}", Moon: moon, Altitude: best);
        }).ToArray();
        var first = peaks[0];
        string visibility = first.Altitude > 0 ? $"Radiant up to {first.Altitude:0}° in darkness" : "No dark viewing window here";
        return new($"{first.Name} · about {first.Date}", $"{visibility} · Moon {first.Moon:P0}",
            new SciencePlot.Events(peaks.Select(p => (p.Name, $"{p.Date}    {p.Moon:P0} lit")).ToArray()));
    }

    private static ScienceReading Calendar(AstroTime t, ScienceLocation site)
    {
        var solar = SearchGlobalSolarEclipse(t);
        var lunar = SearchLunarEclipse(t);
        int quarter = ((int)(SunPosition(t).elon / 90) + 1) % 4;
        var season = SearchSunLongitude(quarter * 90, t, 100);
        var events = new List<(string Name, AstroTime Time)>
        {
            ($"{solar.kind} solar eclipse", solar.peak), ($"{lunar.kind} lunar eclipse", lunar.peak),
            (quarter % 2 == 0 ? "Equinox" : "Solstice", season)
        };
        var full = SearchMoonPhase(180, t, 32);
        for (int i = 0; i < 18; i++)
        {
            if (GeoMoon(full).Length() * KM_PER_AU < 360000)
            {
                events.Add(("Close full moon", full));
                break;
            }
            full = SearchMoonPhase(180, full.AddDays(1), 32);
        }
        // The Moon gains on Jupiter throughout each synodic month.
        var a = t;
        for (int i = 0; i < 31; i++)
        {
            var b = a.AddDays(1);
            if (PairLongitude(Body.Moon, Body.Jupiter, b) < PairLongitude(Body.Moon, Body.Jupiter, a))
            {
                for (int step = 0; step < 14; step++)
                {
                    var mid = a.AddDays((b.ut - a.ut) / 2);
                    if (PairLongitude(Body.Moon, Body.Jupiter, mid) < 180) b = mid;
                    else a = mid;
                }
                events.Add(("Moon meets Jupiter", b));
                break;
            }
            a = b;
        }
        var ordered = events.OrderBy(e => e.Time.ut).ToArray();
        return new(ordered[0].Name, $"{When(ordered[0].Time, site)} · Global events, not local visibility",
            new SciencePlot.Events(ordered.Select(e => (e.Name, $"{site.Local(e.Time.ToUtcDateTime()):MMM d, yyyy}")).ToArray()));
    }
}
