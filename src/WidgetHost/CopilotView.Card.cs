using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using WidgetCore;

namespace WidgetHost;

// A tooltip would close before the pointer could reach the card's button.
public sealed partial class CopilotView
{
    private const double CardWidth = 320, CardGap = 10, NearlyFull = 80;
    private readonly DispatcherTimer hover = new();
    private Popup? card;
    private Border? cardFacts;
    private Button? cardButton;
    private FrameworkElement? cardRow, nextRow;
    private string? cardId, nextId, cardShown;
    private bool onCard;
    private double filled;

    private void Explain(FrameworkElement row, CopilotSession session)
    {
        row.PointerEntered += (_, _) => Aim(row, session.Id);
        row.PointerExited += (_, _) => { if (nextRow == row) Aim(null, null); };
        row.GotFocus += (_, e) => { if (e.OriginalSource is Control { FocusState: FocusState.Keyboard }) Aim(row, session.Id); };
        row.LostFocus += (_, _) => { if (nextRow == row) Aim(null, null); };
        row.Unloaded += (_, _) => { if (!row.IsLoaded && (cardRow == row || nextRow == row) && !onCard) Aim(null, null); };
    }

    // The delays let the pointer cross other rows on its way to the card.
    private void Aim(FrameworkElement? row, string? id)
    {
        hover.Stop();
        if (open != null)
        {
            (nextRow, nextId) = (null, null);
            return;
        }
        (nextRow, nextId) = (row, id);
        bool hasCard = cardId != null;
        if (id == null ? !hasCard : hasCard && id == cardId && row == cardRow) return;
        hover.Interval = TimeSpan.FromMilliseconds(id == null ? 350 : hasCard ? 250 : 450);
        hover.Start();
    }

    private void Turn()
    {
        hover.Stop();
        if (open != null) return;
        if (nextRow is { IsLoaded: true } row && report?.Sessions.FirstOrDefault(s => s.Id == nextId) is { } session) OpenCard(row, session);
        else CloseCard();
    }

    private void CloseCard(bool atOnce = false)
    {
        hover.Stop();
        if (card is { IsOpen: true, Child: var surface })
        {
            surface.IsHitTestVisible = false;
            if (atOnce) card.IsOpen = false;
            else Fade(surface, 0, FadeIn, () => card.IsOpen = false);
        }
        (cardRow, cardId, cardShown, onCard, filled) = (null, null, null, false, 0);
    }

    private void OpenCard(FrameworkElement row, CopilotSession session)
    {
        if (card == null) MakeCard();
        (cardRow, cardId, cardShown) = (row, session.Id, null);
        FillCard(session);
        var surface = card!.Child;
        surface.IsHitTestVisible = true;
        if (!card.IsOpen) surface.Opacity = 0;
        Fade(surface, 1, FadeIn);
        card!.IsOpen = true;
        PlaceCard();
    }

    private void MakeCard()
    {
        cardFacts = new Border();
        cardButton = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 18, 0, 0), Padding = new Thickness(12, 7, 12, 8), CornerRadius = new CornerRadius(8),
            Visibility = live ? Visibility.Visible : Visibility.Collapsed, IsTabStop = false
        };
        cardButton.Click += async (_, _) =>
        {
            if (cardId is not { } id) return;
            CloseCard();
            await GoTo(id);
        };
        var surface = new Border
        {
            Width = CardWidth, Padding = new Thickness(18, 16, 18, 18), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            Child = new StackPanel { Children = { cardFacts, cardButton } }, Shadow = new ThemeShadow(), Translation = new(0, 0, 32)
        };
        surface.PointerEntered += (_, _) => { onCard = true; hover.Stop(); };
        surface.PointerExited += (_, _) => { onCard = false; Aim(null, null); };
        surface.SizeChanged += (_, _) => PlaceCard();
        card = new Popup { Child = surface, ShouldConstrainToRootBounds = false };
        ((Grid)Content).Children.Add(card);
        Unloaded += (_, _) => CloseCard(atOnce: true);
        KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Escape) CloseCard(); };
    }

    private void RefreshCard()
    {
        if (cardId == null) return;
        if (report?.Sessions.FirstOrDefault(s => s.Id == cardId) is { } session) FillCard(session);
        else CloseCard();
    }

    private void FillCard(CopilotSession session)
    {
        var now = DateTimeOffset.UtcNow;
        string key = $"{Key(session)} {session.Facts} {session.Running} {session.Hint} {session.Scheduled(now)} {session.Summary(now)} {Coordinator(session)?.Name} {report?.Workers(session.Id)} {Theme}";
        if (key == cardShown) return;
        cardShown = key;
        cardFacts!.Child = Details(session, now);
        var surface = (Border)card!.Child;
        surface.Background = Themed("CardBrush");
        surface.BorderBrush = Themed("EdgeBrush");
        var label = Text(session.Action, "Action");
        var arrow = Icon("arrow-up-right", session.NeedsInput ? "OnAccent" : "Icon", SmallIcon);
        label.Margin = new Thickness(0, 0, IconGap - Blank(arrow).Left, 0);
        cardButton!.Style = (Style)Application.Current.Resources[session.NeedsInput ? "AccentButtonStyle" : "DefaultButtonStyle"];
        cardButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, arrow } };
        AutomationProperties.SetName(cardButton, $"{session.Action}: {session.Name}");
    }

    private void PlaceCard()
    {
        if (card is not { IsOpen: true, Child: FrameworkElement surface } || cardRow is not { IsLoaded: true } row) return;
        var widget = Backdrop.TransformToVisual(this).TransformBounds(new(0, 0, Backdrop.ActualWidth, Backdrop.ActualHeight));
        card.HorizontalOffset = CardsOnLeft ? widget.Left - CardGap - CardWidth : widget.Right + CardGap;
        double top = row.TransformToVisual(this).TransformPoint(default).Y;
        if (XamlRoot?.CoordinateConverter is { } screen)
        {
            var at = screen.ConvertLocalToScreen(TransformToVisual(null).TransformPoint(default));
            var work = DisplayArea.GetFromPoint(at, DisplayAreaFallback.Nearest).WorkArea;
            double scale = XamlRoot.RasterizationScale;
            double highest = (work.Y - at.Y) / scale + CardGap, lowest = (work.Y + work.Height - at.Y) / scale - CardGap - surface.ActualHeight;
            top = Math.Max(highest, Math.Min(top, lowest));
        }
        card.VerticalOffset = top;
    }

    private Grid Meter(double percent)
    {
        const double thick = 6;
        var track = new Border { Background = Themed("TrackBrush"), CornerRadius = new CornerRadius(thick / 2) };
        var fill = new Border
        {
            Background = Themed(percent >= NearlyFull ? "AttentionBrush" : "UnreadBrush"), CornerRadius = new CornerRadius(thick / 2), HorizontalAlignment = HorizontalAlignment.Left
        };
        var meter = new Grid { Height = thick, Margin = new Thickness(0, 10, 0, 0), Children = { track, fill } };
        double inside = CardWidth - 38; // The card's padding and border.
        double Width(double level) => level <= 0 ? 0 : Math.Max(thick, inside * Math.Min(level, 100) / 100);
        double from = Width(filled), to = Width(percent);
        filled = percent;
        fill.Width = to;
        if (!Moves || Math.Abs(from - to) < 1) return meter;
        var grow = new DoubleAnimation
        {
            From = from, To = to, Duration = TimeSpan.FromMilliseconds(500), EnableDependentAnimation = true, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(grow, fill);
        Storyboard.SetTargetProperty(grow, "Width");
        var motion = new Storyboard { Children = { grow } };
        fill.Width = from;
        fill.Loaded += (_, _) => motion.Begin();
        return meter;
    }
}
