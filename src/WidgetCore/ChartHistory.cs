using System.Globalization;

namespace WidgetCore;

// History belongs to one open view. It is never persisted, exported, or seeded with demo data.
public sealed class ChartHistory
{
    public const int Capacity = 32;
    private readonly Queue<double> values = new();
    private (string Id, string? Address, string? Field, string? Chart, string? Healthy)? source;

    public double[] Observe(Entry entry, Snapshot snapshot)
    {
        // A Board refresh can overlap the previous request while cancellation takes effect.
        lock (values) return Record(entry, snapshot);
    }

    private double[] Record(Entry entry, Snapshot snapshot)
    {
        var r = entry.Recipe;
        var key = (r.Id, entry.ProtectedAddress, r.Field, r.Chart, r.HealthyValue);
        if (source != key)
        {
            source = key;
            values.Clear();
        }
        if (r.Chart == null) return [];
        if (snapshot.Error != null)
        {
            if (r.Chart == "checks") Append(-1);
            if (r.Chart == "sparkline") values.Clear();
            return [];
        }
        if (r.Chart == "checks")
        {
            if (entry.IsDemo) return Enumerable.Range(0, Capacity).Select(i => i is 7 or 8 or 23 ? 0d : 1d).ToArray();
            bool ok = r.Kind == "status" ? snapshot.Value.StartsWith("HTTP 2", StringComparison.Ordinal)
                : snapshot.Value == r.HealthyValue;
            return Append(ok ? 1 : 0);
        }
        if (!double.TryParse(snapshot.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            || !double.IsFinite(value))
        {
            values.Clear();
            throw new InvalidDataException("The chart requires a finite numeric value.");
        }
        if (r.Chart == "sparkline")
        {
            if (!entry.IsDemo) return Append(value);
            return [0.911, 0.913, 0.912, 0.917, 0.916, 0.914, 0.915, 0.914, 0.918, 0.921,
                0.919, 0.918, 0.917, 0.922, 0.921, 0.925, 0.926, 0.923, 0.922, value];
        }
        if (value < 0 || r.Chart == "battery" && value > 100 || r.Chart == "storm" && (value > 5 || value % 1 != 0))
            throw new InvalidDataException("The reading is outside the chart's range.");
        return [value];
    }

    private double[] Append(double value)
    {
        if (values.Count == Capacity) values.Dequeue();
        values.Enqueue(value);
        return values.ToArray();
    }
}
