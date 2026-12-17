using CosineKitty;
using static WidgetCore.EverydayPlan;
using static WidgetCore.EverydayPlot;

namespace WidgetCore;

public static class Everyday
{
    public static Snapshot Calculate(EverydayPlan plan, DateTimeOffset now, TimeZoneInfo? local = null)
    {
        local ??= TimeZoneInfo.Local;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute));
        return plan switch
        {
            Call c => Overlap(c, now),
            Laundry l => Wash(l, now, local),
            Dinner d => Cook(d, now, local),
            Pool p => Swim(p, now, local),
            Sun s => Window(s, now),
            _ => throw new InvalidDataException("This widget needs a Windows device or JSON report.")
        };
    }

    private static int WallMinute(DateTimeOffset at) => at.Hour * 60 + at.Minute;
    private static string When(DateTimeOffset at, DateTimeOffset today) =>
        at.ToString(at.Date == today.Date ? "HH:mm" : "ddd HH:mm");

    // Sample real instants, not 24-hour wall-clock arithmetic: missing and repeated minutes
    // then follow each city's time-zone rules, including weeks when only one has changed.
    private static Snapshot Overlap(Call plan, DateTimeOffset now)
    {
        const int before = 360, day = 1440;
        var start = now.AddMinutes(-before);
        Row Ribbon(Hours hours)
        {
            int from = Minute(hours.Start), to = Minute(hours.End);
            var zone = TimeZoneInfo.FindSystemTimeZoneById(hours.TimeZone);
            int Level(int i)
            {
                int minute = WallMinute(TimeZoneInfo.ConvertTime(start.AddMinutes(i), zone));
                bool open = from < to ? minute >= from && minute < to : minute >= from || minute < to;
                return open ? 2 : minute is >= 360 and < 1080 ? 1 : 0;
            }
            return new(hours.Name, Enumerable.Range(0, before + 2 * day + 1).Select(Level).ToArray(),
                $"{TimeZoneInfo.ConvertTime(now, zone):HH:mm}");
        }
        var a = Ribbon(plan.First);
        var b = Ribbon(plan.Second);
        var firstZone = TimeZoneInfo.FindSystemTimeZoneById(plan.First.TimeZone);
        DateTimeOffset At(int i) => TimeZoneInfo.ConvertTime(start.AddMinutes(i), firstZone);
        bool Open(int i) => a.Levels[i] == 2 && b.Levels[i] == 2;
        int next = before;
        while (next < a.Levels.Length && Open(next) == Open(before)) next++;
        string answer = next == a.Levels.Length ? Open(before) ? "Overlap for 48 h+" : "No overlap in 48 h" :
            Open(before) ? $"{next - before} min of overlap left" : $"Next overlap {When(At(next), At(before))}";
        int span = next < a.Levels.Length ? Math.Clamp(next + 120, day, a.Levels.Length) : day;
        Row Slice(Row row) => row with { Levels = row.Levels[..span] };
        return new(answer, now, Detail: $"{plan.First.Name} {a.Caption} · {plan.Second.Name} {b.Caption}",
            Footer: $"Hours only · axis: {plan.First.Name}")
        {
            Diagram = new Timeline([Slice(a), Slice(b)], before / (double)span,
                At(0).ToString("ddd HH:mm"), At(span).ToString("ddd HH:mm"))
        };
    }

    private static int[] Schedule(Change[] changes, DateTimeOffset start, TimeZoneInfo zone, int length)
    {
        var day = new int[1440];
        for (int i = 0; i < changes.Length; i++)
        {
            int from = Minute(changes[i].At);
            int to = i + 1 == changes.Length ? day.Length : Minute(changes[i + 1].At);
            Array.Fill(day, changes[i].Value, from, to - from);
        }
        return Enumerable.Range(0, length).Select(i => day[WallMinute(TimeZoneInfo.ConvertTime(start.AddMinutes(i), zone))]).ToArray();
    }

    private static Snapshot Wash(Laundry plan, DateTimeOffset now, TimeZoneInfo zone)
    {
        const int day = 1440;
        int minutes = plan.Minutes;
        var rates = Schedule(plan.CentsPerKwh, now, zone, day + minutes);
        int sum = rates.Take(minutes).Sum(), lowest = sum, best = 0;
        for (int i = 1; i < day; i++)
        {
            sum += rates[i + minutes - 1] - rates[i - 1];
            if (sum < lowest) (lowest, best) = (sum, i);
        }
        DateTimeOffset At(int i) => TimeZoneInfo.ConvertTime(now.AddMinutes(i), zone);
        int min = rates.Min(), max = rates.Max();
        var prices = rates.Select(rate => rate == min ? 2 : rate == max ? 3 : 1).ToArray();
        var cycle = new int[rates.Length];
        Array.Fill(cycle, 2, best, minutes);
        return new(best == 0 ? "Start now" : $"Start {When(At(best), At(0))}", now,
            Detail: $"{minutes} min · ends {When(At(best + minutes), At(0))}",
            Footer: $"Manual rates · {lowest / (double)minutes:0.##}¢/kWh avg")
        {
            Diagram = new Timeline([new("Tariff", prices, $"{min}–{max}¢"), new("Cycle", cycle, $"{minutes}m")],
                best / (double)rates.Length, At(0).ToString("HH:mm"), At(rates.Length).ToString("ddd HH:mm"))
        };
    }

    private static Snapshot Cook(Dinner plan, DateTimeOffset now, TimeZoneInfo zone)
    {
        int serve = Minute(plan.Serve);
        DateTimeOffset At(int i) => TimeZoneInfo.ConvertTime(now.AddMinutes(i), zone);
        int left = 0;
        while (left < 3000 && WallMinute(At(left)) != serve) left++;
        if (left == 3000) return Snapshot.Failure("Check the serving time.");
        var dishes = plan.Dishes.OrderByDescending(d => d.Minutes).ToArray();
        int span = dishes[0].Minutes;
        var rows = dishes.Select(d =>
        {
            var line = new int[span];
            Array.Fill(line, 2, span - d.Minutes, d.Minutes);
            return new Row(d.Name, line, At(left - d.Minutes).ToString("HH:mm"));
        }).ToArray();
        var next = dishes.FirstOrDefault(d => d.Minutes <= left);
        string answer = next == null ? $"Serve {When(At(left), At(0))}" :
            $"{next.Name} · {When(At(left - next.Minutes), At(0))}";
        return new(answer, now, Detail: $"Serve {When(At(left), At(0))} · {dishes.Length} dishes",
            Footer: "Start times · no alarms")
        {
            Diagram = new Timeline(rows, 1 - left / (double)span, At(left - span).ToString("HH:mm"), plan.Serve)
        };
    }

    private static Snapshot Swim(Pool plan, DateTimeOffset now, TimeZoneInfo zone)
    {
        var counts = Schedule(plan.Schedule, now, zone, 3000);
        int next = Array.FindIndex(counts, n => n != counts[0]);
        string change = next == -1 ? "No change" :
            When(TimeZoneInfo.ConvertTime(now.AddMinutes(next), zone), TimeZoneInfo.ConvertTime(now, zone));
        int after = next == -1 ? counts[0] : counts[next];
        string lanes = counts[0] == 1 ? "1 lap lane" : $"{counts[0]} lap lanes";
        return new(lanes + (next >= 0 ? $" until {change}" : ""), now,
            Detail: next == -1 ? "Same schedule all day" : $"Then {after} of {plan.Lanes} lanes",
            Footer: "Schedule · not occupancy")
        { Diagram = new Lanes(plan.Lanes, counts[0], after, change) };
    }

    private static Snapshot Window(Sun plan, DateTimeOffset now)
    {
        const int step = 5;
        var site = plan.Site;
        var zone = site.Zone;
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var start = now;
        while (TimeZoneInfo.ConvertTime(start.AddMinutes(-1), zone).Date == local.Date) start = start.AddMinutes(-1);
        var observer = new Observer(site.Latitude, site.Longitude, 0);
        var altitude = new List<double>();
        var exposed = new List<bool>();
        DateTimeOffset At(int i) => TimeZoneInfo.ConvertTime(start.AddMinutes(step * i), zone);
        for (int i = 0; At(i).Date == local.Date; i++)
        {
            var sun = Ephemeris.Horizontal(Body.Sun, new AstroTime(At(i).UtcDateTime), observer);
            altitude.Add(sun.altitude);
            exposed.Add(sun.altitude > 0 && Math.Abs(Math.IEEERemainder(sun.azimuth - plan.Bearing, 360)) <= plan.HalfAngle);
        }
        double position = (now - start).TotalMinutes / step;
        int first = exposed.IndexOf(true, (int)position);
        string answer = "No more sun expected";
        if (first >= 0)
        {
            while (first > 0 && exposed[first - 1]) first--;
            int end = exposed.IndexOf(false, first);
            answer = $"Possible {At(first):HH:mm}–{At(end < 0 ? exposed.Count : end):HH:mm}";
        }
        return new(answer, now, Detail: $"{site.Name} · {plan.Bearing}° ± {plan.HalfAngle}°", Footer: $"Geometry only · {local:HH:mm zzz}")
        { Diagram = new Sunlight(altitude.ToArray(), exposed.ToArray(), position / exposed.Count) };
    }

    public static Snapshot Recording(Runway plan, long freeBytes, DateTimeOffset now)
    {
        double free = freeBytes / 1e9;
        double hours = Math.Max(0, free - plan.ReserveGB) * 8000 / plan.Mbps / 3600;
        long minutes = (long)(hours * 60);
        string answer = hours == 0 ? "No space above reserve" : minutes == 0 ? "Under a minute" :
            minutes >= 1440 ? $"≈ {hours / 24:0.#} days" : $"≈ {minutes / 60} h {minutes % 60} min";
        return new($"{answer} · {plan.Mbps} Mbps", now,
            Detail: $"{plan.Drive}: {free:0.#} GB free · {plan.ReserveGB} GB reserve", Footer: $"Estimate · {now.ToLocalTime():t}")
        { Diagram = new Storage(hours, plan.Mbps) };
    }
}
