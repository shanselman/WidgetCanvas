namespace WidgetCore;

public sealed record PcUsage(double Cpu, double? Gpu, ulong TotalBytes, ulong AvailableBytes)
{
    public double Ram => 100d * (TotalBytes - AvailableBytes) / TotalBytes;

    public static double ProcessorLoad(long idle, long kernel, long user)
    {
        // GetSystemTimes includes idle time in kernel time.
        if (idle < 0 || kernel < idle || user < 0 || kernel + user <= 0)
            throw new InvalidDataException("No current CPU measurement.");
        return 100d * (kernel - idle + user) / (kernel + user);
    }

    public static double? BusiestGpuEngine(IEnumerable<(string Instance, double Usage)> samples)
    {
        // Windows reports each process separately. Sum by adapter and engine, then
        // use the busiest engine, not a sum across unrelated parallel engines.
        var engines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (instance, usage) in samples)
        {
            int start = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            int end = instance.IndexOf("_engtype_", StringComparison.OrdinalIgnoreCase);
            if (start < 0 || end <= start || !double.IsFinite(usage) || usage < 0) continue;
            string engine = instance[start..end];
            engines[engine] = engines.GetValueOrDefault(engine) + usage;
        }
        return engines.Count == 0 ? null : Math.Min(100, engines.Values.Max());
    }

    public Snapshot Reading(bool includeGpu, DateTimeOffset? at, byte[]? image)
    {
        const double gib = 1024d * 1024 * 1024;
        string gpu = !includeGpu ? "" : Gpu is double percent ? $"GPU {percent:0}% · " : "GPU unavailable · ";
        string time = at == null ? "Sample" : $"{at.Value.ToLocalTime():HH:mm:ss}";
        return new Snapshot($"CPU {Cpu:0}% · {gpu}RAM {Ram:0}%", at, Image: image,
            Footer: $"{(TotalBytes - AvailableBytes) / gib:0.0} of {TotalBytes / gib:0.#} GiB used · {time}") { Usage = this };
    }
}
