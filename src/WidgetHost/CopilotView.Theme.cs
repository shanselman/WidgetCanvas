using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using WidgetCore;
using Windows.System;

namespace WidgetHost;

public sealed partial class CopilotView
{
    private Dictionary<string, uint>[] usual = []; // The XAML's own colors, light and dark.
    private AppTheme app = new();
    private Action? repaint;

    // Null follows the app.
    internal string? Palette { get; private set; }
    internal bool? Dark { get; private set; }
    internal event Action? Rethemed;

    private IEnumerable<ResourceDictionary> Modes => new[] { "Light", "Dark" }.Select(mode => (ResourceDictionary)Resources.ThemeDictionaries[mode]);

    private void InitializeTheme()
    {
        static uint Number(Windows.UI.Color c) => (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B);
        usual = [.. Modes.Select(brushes => brushes.ToDictionary(b => (string)b.Key, b => Number(((SolidColorBrush)b.Value).Color)))];
        if (live) app = sidebar.Theme();
        ActualThemeChanged += (_, _) => repaint?.Invoke();
        Paint();
    }

    internal void SetMenu(MenuFlyout menu)
    {
        menu.MenuFlyoutPresenterStyle = (Style)Resources["Items"];
        Watch(menu);
    }

    private void Follow(AppTheme next)
    {
        if (app == next) return;
        app = next;
        Paint();
    }

    private void Choose(string? palette, bool? dark)
    {
        (Palette, Dark) = (palette, dark);
        Paint();
        Rethemed?.Invoke();
    }

    private static Windows.UI.Color Color(uint c) => Microsoft.UI.ColorHelper.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);

    private IReadOnlyDictionary<string, uint> Colors(string? palette, bool dark) => CopilotPalette.Colors(palette, dark, app, usual[dark ? 1 : 0]);

    // Everything on screen shares these brushes, so changing their colors is enough.
    private void Paint()
    {
        foreach (var (brushes, dark) in Modes.Zip(new[] { false, true }))
            foreach (var (key, color) in Colors(Palette ?? app.Palette, dark)) ((SolidColorBrush)brushes[key]).Color = Color(color);
        RequestedTheme = (Dark ?? app.Dark) switch { true => ElementTheme.Dark, false => ElementTheme.Light, _ => ElementTheme.Default };
        repaint?.Invoke();
    }

    private static RadioButton? Chosen(Grid group) => group.Children.OfType<RadioButton>().FirstOrDefault(o => o.IsChecked == true);

    // In a grid, arrow keys leave a group of radio buttons, so move between them here.
    private static Grid Group(string name, int columns)
    {
        var group = new Grid { TabFocusNavigation = KeyboardNavigationMode.Once };
        AutomationProperties.SetName(group, name);
        int Place(UIElement option) => Grid.GetRow((FrameworkElement)option) * columns + Grid.GetColumn((FrameworkElement)option);
        group.GettingFocus += (_, e) =>
        {
            if (e.Direction is FocusNavigationDirection.Next or FocusNavigationDirection.Previous && Chosen(group) is { } chosen) e.TrySetNewFocusedElement(chosen);
        };
        group.PreviewKeyDown += (_, e) =>
        {
            int step = e.Key switch { VirtualKey.Left => -1, VirtualKey.Right => 1, VirtualKey.Up => -columns, VirtualKey.Down => columns, _ => 0 };
            if (step == 0 || e.OriginalSource is not RadioButton from) return;
            e.Handled = true;
            var ahead = group.Children.Cast<RadioButton>().Where(o => (Place(o) - Place(from)) * step > 0).ToArray();
            var next = ahead.Where(o => (Place(o) - Place(from)) % step == 0).MinBy(o => Math.Abs(Place(o) - Place(from))) ?? ahead.FirstOrDefault();
            next?.Focus(FocusState.Keyboard);
            if (next != null) next.IsChecked = true;
        };
        return group;
    }

    internal void OpenTheme()
    {
        CloseCard();
        const double width = 312;
        var modes = Group("Light or dark", 1);
        var tiles = Group("Palette", 2);
        tiles.ColumnSpacing = tiles.RowSpacing = 6;
        var painting = new List<Action>();

        RadioButton Option(Grid group, string name, FrameworkElement content, bool chosen, Action choose)
        {
            var option = new RadioButton { Style = (Style)Resources[group == modes ? "Segment" : "Option"], Content = content, IsChecked = chosen };
            AutomationProperties.SetName(option, name);
            option.Checked += (_, _) => choose();
            group.Children.Add(option);
            return option;
        }

        foreach (var (name, dark) in new (string, bool?)[] { ("Automatic", null), ("Light", false), ("Dark", true) })
        {
            var label = Text(name, "Fact", new Thickness(0, 5, 0, 6));
            label.HorizontalAlignment = HorizontalAlignment.Center;
            modes.ColumnDefinitions.Add(new());
            Grid.SetColumn(Option(modes, name, label, Dark == dark, () => Choose(Palette, dark)), modes.Children.Count - 1);
        }

        tiles.ColumnDefinitions.Add(new());
        tiles.ColumnDefinitions.Add(new());
        const string same = $"Same as the {CopilotNames.App}";
        var source = Text("", "Quiet");
        source.TextTrimming = TextTrimming.CharacterEllipsis;
        source.TextWrapping = TextWrapping.NoWrap;
        var words = new StackPanel { Padding = new Thickness(11, 7, 11, 8), Children = { Text(same, "Fact"), source } };
        var follow = Option(tiles, same, new Border { Style = (Style)Resources["Well"], Child = words }, Palette == null, () => Choose(null, Dark));
        Grid.SetColumnSpan(follow, 2);
        painting.Add(() =>
        {
            source.Text = CopilotPalette.Names.Contains(app.Palette) ? app.Palette : CopilotPalette.Usual;
            AutomationProperties.SetHelpText(follow, source.Text);
        });

        var names = CopilotPalette.Names;
        for (int i = 0; i < names.Length; i++)
        {
            string name = names[i];
            var label = Text(name, "Fact");
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.TextWrapping = TextWrapping.NoWrap;
            var dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(0, 5, 0, 0) };
            var tile = new Border { Padding = new Thickness(11, 7, 8, 9), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = new StackPanel { Children = { label, dots } } };
            var signals = new[] { "AttentionBrush", "UnreadBrush", "OpenBrush", "ClosedBrush", "MergedBrush" };
            foreach (var _ in signals) dots.Children.Add(new Ellipse { Width = 7, Height = 7 });
            painting.Add(() =>
            {
                var colors = Colors(name, ActualTheme == ElementTheme.Dark);
                SolidColorBrush Brush(string key) => new(Color(colors[key]));
                (tile.Background, tile.BorderBrush, label.Foreground) = (Brush("SurfaceBrush"), Brush("EdgeBrush"), Brush("TextBrush"));
                foreach (var (dot, signal) in dots.Children.Zip(signals)) ((Ellipse)dot).Fill = Brush(signal);
            });
            var option = Option(tiles, name, tile, Palette == name, () => Choose(name, Dark));
            Grid.SetRow(option, i / 2 + 1);
            Grid.SetColumn(option, i % 2);
        }
        for (int row = 0; row <= names.Length / 2 + 1; row++) tiles.RowDefinitions.Add(new() { Height = GridLength.Auto });

        var panel = new StackPanel
        {
            Width = width, Spacing = 8, Children =
            {
                new Border { Style = (Style)Resources["Well"], Padding = new Thickness(3), Child = modes },
                new ScrollViewer { Content = tiles, MaxHeight = 446, Padding = new Thickness(0, 0, 8, 0), Margin = new Thickness(0, 0, -8, 0) }
            }
        };
        var menu = new Flyout { Content = panel, FlyoutPresenterStyle = (Style)Resources["Menu"], ShouldConstrainToRootBounds = false };
        repaint = () =>
        {
            painting.ForEach(paint => paint());
            // An open flyout doesn't follow a theme change.
            for (DependencyObject? above = panel; above != null; above = VisualTreeHelper.GetParent(above))
                if (above is FlyoutPresenter presenter) presenter.RequestedTheme = ActualTheme;
        };
        menu.Opened += (_, _) =>
        {
            Chosen(modes)?.Focus(FocusState.Programmatic);
            Chosen(tiles)?.StartBringIntoView(new() { AnimationDesired = false });
        };
        menu.Closed += (_, _) => repaint = null;
        Watch(menu);
        repaint();
        menu.ShowAt(Surface, new() { Placement = CardsOnLeft ? FlyoutPlacementMode.LeftEdgeAlignedTop : FlyoutPlacementMode.RightEdgeAlignedTop });
    }
}
