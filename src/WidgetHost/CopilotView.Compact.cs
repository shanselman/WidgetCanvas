using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WidgetCore;

namespace WidgetHost;

public sealed partial class CopilotView
{
    internal const int CompactWidth = 370, CompactHeight = 102;
    private const int Most = 3;

    internal bool Compact { get; private set; }
    internal event Action? Switched;

    private void SwitchSize(object sender, RoutedEventArgs args) => SetCompact(!Compact);

    // The window moves a moment before its new content is drawn, so fade the old content out first.
    private void SetCompact(bool on)
    {
        CloseCard();
        Fade(Scroller, 0, 80, () =>
        {
            if (Compact != on)
            {
                Compact = on;
                Rows.Children.Clear();
                lines.Clear();
                ApplySize();
                Show(DateTimeOffset.UtcNow);
                Switched?.Invoke();
                HeaderChanged?.Invoke();
            }
            Fade(Scroller, 1, FadeIn);
        });
    }

    private void ApplySize()
    {
        Body.Padding = Compact ? new Thickness(18, 10, 18, 10) : new Thickness(24, 16, 24, 16);
        Header.Margin = Compact ? new Thickness(0, 0, -8, 0) : new Thickness(0, 0, -10, 2);
        Rows.Margin = new Thickness(0, Compact ? 4 : 12, 0, 0);
        Toast.Margin = new Thickness(Surface.Margin.Left + (Compact ? 4 : 12));
        Caption.Visibility = Compact ? Visibility.Collapsed : Visibility.Visible;
        var (from, to) = Compact ? (Status, Header) : (Header, Status);
        if (from.Children.Remove(Headline)) to.Children.Insert(0, Headline);
        Headline.VerticalAlignment = Compact ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        Headline.MaxLines = Compact ? 2 : 0;
        Headline.TextTrimming = Compact ? TextTrimming.CharacterEllipsis : TextTrimming.None;
        CompactButton.Content = Icon(Compact ? "maximize-2" : "minimize-2");
        string label = Compact ? "Full view" : "Compact view";
        AutomationProperties.SetName(CompactButton, label);
        ToolTipService.SetToolTip(CompactButton, label);
    }

    private IEnumerable<Wanted> Brief(CopilotReport current, DateTimeOffset now)
    {
        var pressing = current.Pressing();
        int count = pressing.Length <= Most + 1 ? pressing.Length : Most;
        foreach (var session in pressing.Take(count)) yield return Row(session, now, new(0, new(0, false, false), 0));
        if (pressing.Length > count) yield return new($"more {pressing.Length - count}", () => RestRow(pressing.Length - count));
    }

    private Line RestRow(int count)
    {
        var button = new Button
        {
            Style = (Style)Resources["Row"], Padding = new Thickness(TextStart + 11, 7, 12, 7), Content = Text($"{count} more", "Quiet"), HorizontalContentAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetName(button, $"{count} more. Full view");
        button.Click += (_, _) => SetCompact(false);
        return new(button);
    }

    internal double HeightAt(double width)
    {
        if (!Compact && chosen is { } height) return height;
        Body.Measure(new(width - Frame, double.PositiveInfinity));
        double needed = Body.DesiredSize.Height;
        Body.InvalidateMeasure();
        return Math.Min(Tallest, needed) + Frame;
    }
}
