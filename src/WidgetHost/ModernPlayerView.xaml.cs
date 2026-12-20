using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WidgetHost;

public sealed partial class ModernPlayerView : UserControl
{
    private readonly DispatcherTimer seekDelay = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private bool updating;
    internal event Action<double>? Seek;

    public ModernPlayerView()
    {
        InitializeComponent();
        Timeline.ValueChanged += (_, args) =>
        {
            if (updating || !Timeline.IsEnabled) return;
            Position.Text = Time(args.NewValue);
            seekDelay.Stop();
            seekDelay.Start();
        };
        seekDelay.Tick += (_, _) =>
        {
            seekDelay.Stop();
            Seek?.Invoke(Timeline.Value);
        };
        Unloaded += (_, _) => seekDelay.Stop();
    }

    internal static string Time(double seconds) => $"{(long)seconds / 60}:{(long)seconds % 60:00}";

    internal void CancelSeek() => seekDelay.Stop();

    internal void UpdateTimeline(double elapsed, double length, bool seekable)
    {
        if (seekDelay.IsEnabled && seekable) return;
        seekDelay.Stop();
        updating = true;
        try
        {
            Timeline.IsEnabled = seekable && length > 0;
            Timeline.Maximum = Math.Max(1, length);
            Timeline.Value = length > 0 ? elapsed : 0;
            Position.Text = Time(elapsed);
            Duration.Text = length > 0 ? Time(length) : "-:--";
        }
        finally { updating = false; }
    }
}
