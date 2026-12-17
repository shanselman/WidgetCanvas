using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WidgetCore;

namespace WidgetHost;

public sealed partial class MainWindow
{
    private WidgetExample[] examples = [];
    private GalleryCard[] gallery = [];
    private readonly DispatcherTimer searchDelay = new() { Interval = TimeSpan.FromMilliseconds(200) };

    private void LoadExamples()
    {
        try
        {
            using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Assets", "Examples.json"));
            var items = JsonSerializer.Deserialize<WidgetExample[]>(file, Recipe.Json);
            if (items is not { Length: > 0 }) throw new InvalidDataException("The example catalog is empty.");
            examples = items;
        }
        catch (Exception e) when (ExchangeError(e)) { Report("Cannot open the widget gallery. " + e.Message); }
        ExampleCategory.Items.Add("All categories");
        foreach (var category in examples.Select(e => e.Category).Distinct().Order())
            ExampleCategory.Items.Add(category);
        ExampleCategory.SelectedIndex = 0;
        ExampleCategory.SelectionChanged += (_, _) => FilterGallery();
        searchDelay.Tick += (_, _) => FilterGallery();
        ExampleSearch.TextChanged += (_, _) =>
        {
            searchDelay.Stop();
            searchDelay.Start();
        };
        Closed += (_, _) => searchDelay.Stop();
        SavedOnly.Click += (_, _) => FilterGallery();
    }

    private void UpdateGallery(Shelf shelf)
    {
        gallery = GalleryCard.Combine(examples, shelf);
        SavedOnly.Content = $"Saved ({shelf.Widgets.Count})";
        if (gallery.Any(c => c.Example == null) && !ExampleCategory.Items.Contains("Personal"))
            ExampleCategory.Items.Add("Personal");
        FilterGallery(resetScroll: false);
    }

    private void FilterGallery(bool resetScroll = true)
    {
        searchDelay.Stop();
        string? category = ExampleCategory.SelectedIndex > 0 ? (string)ExampleCategory.SelectedItem : null;
        string query = ExampleSearch.Text;
        bool saved = SavedOnly.IsChecked == true;
        var matches = gallery.Where(c => c.Matches(query, category, saved)).ToArray();
        ExampleCount.Text = matches.Length == 0 ? "No matching widgets. Try a different search or filter." :
            $"{matches.Length} {(matches.Length == 1 ? "widget" : "widgets")} · Sample previews. Select a card to add or manage it.";
        if (ExampleCards.ItemsSource is not GalleryCard[] current || !current.SequenceEqual(matches))
            ExampleCards.ItemsSource = matches;
        if (resetScroll) ExampleScroll.ChangeView(null, 0, null, disableAnimation: true);
    }

    private async void PrepareExample(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        var tile = (Grid)args.Element;
        var button = (Button)tile.FindName("CardButton");
        var options = (Button)tile.FindName("CardOptions");
        var card = (GalleryCard)sender.ItemsSourceView.GetAt(args.Index);
        var recipe = card.Design;
        var item = card.Example;
        button.CommandParameter = card;
        AutomationProperties.SetAutomationId(button, card.Saved ? $"Saved-{recipe.Id}" : $"Example-{item!.Key}");
        AutomationProperties.SetName(button, card.CanShowDirectly ? $"Add {card.Title} to desktop" :
            $"{(card.Shown ? "Manage" : "Preview")} {card.Title}");
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new());
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.Children.Add(Ui.Label(card.Title, "BodyStrong"));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            VerticalAlignment = VerticalAlignment.Top, MinHeight = 20 };
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        options.Visibility = card.CanShowDirectly ? Visibility.Visible : Visibility.Collapsed;
        if (card.CanShowDirectly)
        {
            options.CommandParameter = card;
            AutomationProperties.SetName(options, $"Manage {card.Title}");
            AutomationProperties.SetAutomationId(options, $"Options-{recipe.Id}");
            header.Margin = new Thickness(0, 0, options.Width, 0);
        }
        if (card.Saved)
        {
            var status = Ui.Label(card.Shown ? "On desktop" : "Saved", "Caption");
            status.VerticalAlignment = VerticalAlignment.Center;
            status.Foreground = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"];
            actions.Children.Add(status);
            string source = recipe.Kind == "science" ? recipe.Site.Name : recipe.Source ?? recipe.Kind;
            string detail = card.Private ? " · Private" : card.Demo ? " · Sample data" : "";
            string actionHint = card.CanShowDirectly ? "Add to desktop" : "Manage widget";
            ToolTipService.SetToolTip(button, $"{actionHint}\n{source}{detail} · {recipe.Id}");
        }
        actions.Children.Add(new FontIcon { Glyph = card.Shown ? "\uE712" : "\uE710", FontSize = 14 });
        var panel = new Grid { RowSpacing = 8, Children = { header } };
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new());
        button.Content = panel;
        using var loading = new CancellationTokenSource();
        tile.Tag = loading;
        try
        {
            // Render only the design, never a saved connection, even for private cards.
            var entry = Entry.New(recipe);
            Snapshot sample;
            if (recipe.Kind == "system")
                sample = PcMonitor.Sample(recipe.Chart == "cpu-gpu-ram");
            else if (recipe.Kind == "science" && item != null && !card.Saved)
            {
                var image = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Assets", "Science", $"{recipe.Topic}.png"), loading.Token);
                string footer = item.Credit == null ? recipe.Site.Name : $"{item.Credit} · {recipe.Site.Name}";
                if (string.IsNullOrWhiteSpace(item.Value) || string.IsNullOrWhiteSpace(item.Detail))
                    throw new InvalidDataException("Missing science sample.");
                sample = new Snapshot(item.Value, Image: image, Detail: item.Detail, Footer: footer);
            }
            else
            {
                sample = await WidgetData.Load(entry, loading.Token);
                if (item?.Value != null && recipe.Kind != "science") sample = sample with { Value = item.Value };
            }
            // A recycled tile may already represent a different design after a search or scroll.
            if (!ReferenceEquals(button.Content, panel)) return;
            var view = new AdaptiveCardView(true);
            button.Tag = view;
            view.Root.Width = 284;
            view.Render(Cards.Render(entry, sample, "medium", DateTimeOffset.UtcNow, desktop: true).Template);
            var body = new Viewbox { Child = view.Root, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                IsHitTestVisible = false };
            Grid.SetRow(body, 1);
            panel.Children.Add(body);
        }
        catch (OperationCanceledException) when (loading.IsCancellationRequested) { }
        catch (Exception e) when (ExchangeError(e))
        {
            var error = Ui.Label($"Could not preview this card. {e.Message}", "Caption");
            Grid.SetRow(error, 1);
            panel.Children.Add(error);
        }
        finally
        {
            if (ReferenceEquals(tile.Tag, loading)) tile.Tag = null;
        }
    }

    private void ReleaseExample(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args)
    {
        var tile = (Grid)args.Element;
        (tile.Tag as CancellationTokenSource)?.Cancel();
        tile.Tag = null;
        var button = (Button)tile.FindName("CardButton");
        ((Button)tile.FindName("CardOptions")).CommandParameter = null;
        (button.Tag as AdaptiveCardView)?.Dispose();
        ToolTipService.SetToolTip(button, null);
        button.Tag = button.CommandParameter = button.Content = null;
    }

    private Task AddExample(WidgetExample example) =>
        Import(() => Task.FromResult<(string, string)?>((example.Design.GetRawText(), example.Title)));

    private async void ChooseCard(object sender, RoutedEventArgs args)
    {
        var card = (GalleryCard)((Button)sender).CommandParameter;
        if (card.CanShowDirectly) Change(s => s.Show(card.Design.Id));
        else if (card.Shown) ManageCard(sender, args);
        else await AddExample(card.Example!);
    }

    private void ManageCard(object sender, RoutedEventArgs args)
    {
        var button = (Button)sender;
        var card = (GalleryCard)button.CommandParameter;
        string id = card.Design.Id;
        var menu = new MenuFlyout();
        void Add(string label, string action, Action run)
        {
            var option = new MenuFlyoutItem { Text = label };
            AutomationProperties.SetAutomationId(option, $"{action}-{id}");
            option.Click += (_, _) => run();
            menu.Items.Add(option);
        }
        Add(card.Shown ? "Hide" : "Float", "Float", () => Change(s => s.Arrange(id, card.Shown ? "hide" : "show")));
        if (card.Design.Kind == "science")
            Add("Settings", "Science", async () => await ConfigureScience(store.Read().Find(id)));
        else if (card.Design.Plan?.Editable == true)
            Add("Settings", "Plan", async () => await ConfigurePlan(store.Read().Find(id)));
        if (card.Design.Kind is not ("timer" or "note" or "system" or "science" or "everyday"))
            Add("Source", "Source", async () => await Configure(store.Read().Find(id)));
        Add("Export", "Export", async () => await ExportWidget(id));
        if (card.Example is { } original)
            Add("Add another from template", "AddCopy", async () => await AddExample(original));
        menu.ShowAt(button);
    }
}
