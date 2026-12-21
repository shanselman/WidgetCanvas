namespace WidgetCore;

public readonly record struct MediaProgress(double Elapsed, double Length, double Rate)
{
    // Windows players may publish a new timeline only when playing, pausing or seeking.
    public static MediaProgress At(TimeSpan start, TimeSpan end, TimeSpan position, DateTimeOffset updated,
        DateTimeOffset now, double rate)
    {
        double elapsed = position.TotalSeconds - start.TotalSeconds;
        double length = Math.Max(0, end.TotalSeconds - start.TotalSeconds);
        if (!double.IsFinite(rate) || updated <= DateTimeOffset.UnixEpoch) rate = 0;
        elapsed += Math.Max(0, (now - updated).TotalSeconds) * rate;
        return new(Math.Clamp(elapsed, 0, length > 0 ? length : double.MaxValue), length, rate);
    }

    // Arm a one-shot seek only in the final playback interval. Never seek after a track has ended.
    public TimeSpan? RestartDelay
    {
        get
        {
            if (Rate <= 0 || Length <= 0) return null;
            double remaining = (Length - Elapsed) / Rate;
            return remaining is > 0 and <= 1.5 ? TimeSpan.FromSeconds(Math.Max(.001, remaining - .15)) : null;
        }
    }
}
