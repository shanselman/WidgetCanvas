using System.Text.Json;
using static WidgetCore.EverydayPlan;
using static WidgetCore.EverydayPlot;

namespace WidgetCore;

internal static class EverydayReport
{
    private sealed record Run(string Id, string Test, int? Retries, int? LostSeconds);
    private sealed record Station(string Id, string ReportedAt, bool? Returning, int? Capacity, int? Free, int? Occupied, int? Disabled);

    // Use the same projections for synthetic previews and real sources. Never infer history
    // from polling, or ask the user to grant a connection just to see the design.
    internal static Snapshot Sample(Recipe recipe, DateTimeOffset now)
    {
        object value = recipe.Plan switch
        {
            Build b => Math.Round(b.BudgetMB * .082, 2),
            Print => now.AddMinutes(113),
            Flakes f => new[] { 0, 1, 0, 0, 0, 2, 0, 1 }.Select((n, i) => new Run($"run-{i}", f.Test, n, n * 47)),
            Docks d => new Station(d.StationId, now.AddMinutes(-2).ToString("O"), true, 18, 6, 10, 2),
            _ => throw new InvalidDataException("Unsupported report.")
        };
        return Read(recipe with { Field = "sample" }, JsonSerializer.SerializeToElement(new { sample = value }, Recipe.Json), now);
    }

    internal static Snapshot Read(Recipe recipe, JsonElement data, DateTimeOffset now)
    {
        try
        {
            return JsonField.Select(data, recipe.Field!, value => recipe.Plan switch
            {
                Build b => Margin(b, value, now),
                Print => Printer(value, now),
                Flakes f => Retries(f, value, now),
                Docks d => Bike(d, value, now),
                _ => Snapshot.Failure("Unsupported report.")
            });
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        {
            return Snapshot.Failure("Check the JSON report format.");
        }
    }

    private static Snapshot Margin(Build plan, JsonElement value, DateTimeOffset now)
    {
        if (!value.TryGetDouble(out double margin) || !double.IsFinite(margin) || margin > plan.BudgetMB || margin < -1000000)
            return Snapshot.Failure("Expected the budget minus the build size in MB.");
        string answer = margin == 0 ? "At budget" : $"{Math.Abs(margin):0.##} MB {(margin > 0 ? "under" : "over")} budget";
        return new(answer, now, Detail: $"{plan.BudgetMB - margin:0.##} of {plan.BudgetMB:0.##} MB · latest report")
        { Diagram = new Budget(plan.BudgetMB, margin) };
    }

    private static Snapshot Printer(JsonElement value, DateTimeOffset now)
    {
        var eta = JsonField.Scalar(value, now, "arrivalTime");
        if (eta.Error != null) return Snapshot.Failure("Expected a future printer estimate with Z or a UTC offset.");
        var finish = value.GetDateTimeOffset();
        return eta with { Value = $"Est. finish {eta.Value}", Detail = "Printer estimate · local time",
            Diagram = new Finish(now.ToLocalTime(), finish.ToLocalTime()) };
    }

    private static Snapshot Retries(Flakes plan, JsonElement value, DateTimeOffset now)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() is < 1 or > 32)
            return Snapshot.Failure("Expected 1–32 distinct CI runs.");
        var runs = value.Deserialize<Run[]>(Recipe.Json)!;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var run in runs)
            if (run == null || string.IsNullOrWhiteSpace(run.Id) || run.Id.Length > 100 || !ids.Add(run.Id) ||
                run.Test != plan.Test || run.Retries is not (>= 0 and <= 1000) || run.LostSeconds is not (>= 0 and <= 86400) ||
                run.Retries == 0 && run.LostSeconds != 0)
                return Snapshot.Failure("Check the test name, unique run IDs, retries and time lost.");
        int count = runs.Sum(r => r.Retries!.Value), seconds = runs.Sum(r => r.LostSeconds!.Value);
        return new($"{plan.Test} · {count} {(count == 1 ? "retry" : "retries")}", now,
            Detail: $"{runs.Length} runs · {seconds / 60}m {seconds % 60}s lost")
        { Diagram = new Runs(runs.Select(r => r.Retries!.Value).ToArray()) };
    }

    private static Snapshot Bike(Docks plan, JsonElement value, DateTimeOffset now)
    {
        var s = value.Deserialize<Station>(Recipe.Json);
        if (s == null || s.Id != plan.StationId || s.Returning == null || s.Capacity is not (>= 1 and <= 200) ||
            s.Free is not (>= 0 and <= 200) || s.Occupied is not (>= 0 and <= 200) || s.Disabled is not (>= 0 and <= 200) ||
            s.Free + s.Occupied + s.Disabled != s.Capacity)
            return Snapshot.Failure("Check the station ID, return status and dock counts.");
        if (s.ReportedAt == null || !s.ReportedAt.Contains('T') ||
            !(s.ReportedAt.EndsWith('Z') || s.ReportedAt.Length > 6 && s.ReportedAt[^6] is '+' or '-') ||
            !value.GetProperty("reportedAt").TryGetDateTimeOffset(out var at) || at > now)
            return Snapshot.Failure("Expected a station timestamp with Z or an offset, not in the future.");
        if (now - at > TimeSpan.FromMinutes(10)) return Snapshot.Failure($"Stale · station report {at.ToLocalTime():g}");
        string answer = s.Returning.Value ? $"{s.Free} free {(s.Free == 1 ? "dock" : "docks")}" : "Returns closed";
        return new($"{plan.Name} · {answer}", now, Detail: $"{s.Occupied} occupied · {s.Disabled} out of service",
            Footer: $"Station report {at.ToLocalTime():t} · checked {now.ToLocalTime():t}")
        { Diagram = s.Returning.Value ? new Rack(s.Free.Value, s.Occupied.Value, s.Disabled.Value) : null };
    }
}
