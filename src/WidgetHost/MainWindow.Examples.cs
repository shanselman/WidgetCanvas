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
    private sealed record Section(string Category, FrameworkElement Root, MenuFlyoutItem Jump, TextBlock Count, ItemsRepeater Cards);
    private readonly List<Section> sections = [];
    private readonly Dictionary<GalleryCard, (AdaptiveCardView View, long Minute)> previews = [];
    private readonly Dictionary<Button, Viewbox> realizedCards = [];
    private bool galleryClosed;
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
        var template = (DataTemplate)ExampleScroll.Resources["GallerySection"];
        // Lead with the most visual collections, but keep the jump menu alphabetical.
        var categories = examples.Select(e => e.Category).Append("Personal").Distinct().OrderBy(c => c switch
        {
            "Astronomy" or "Maps and cameras" => 0,
            "Desktop Classics" => 1,
            "Earth sciences" => 2,
            "Gallery" or "Starter templates" => 4,
            "Personal" => 5,
            _ => 3
        }).ThenBy(c => c);
        foreach (var category in categories)
        {
            var root = (FrameworkElement)template.LoadContent();
            var title = (TextBlock)root.FindName("CategoryTitle");
            title.Text = category == "Gallery" ? "Feeds & more" : category;
            var jump = new MenuFlyoutItem { Text = title.Text };
            jump.Click += (_, _) =>
            {
                var top = root.TransformToVisual(ExampleSections).TransformPoint(default).Y;
                ExampleScroll.ChangeView(null, Math.Min(top, ExampleScroll.ScrollableHeight), null, disableAnimation: true);
            };
            sections.Add(new(category, root, jump, (TextBlock)root.FindName("CategoryCount"), (ItemsRepeater)root.FindName("ExampleCards")));
            ExampleSections.Children.Add(root);
        }
        var menu = new MenuFlyout();
        foreach (var section in sections.OrderBy(s => s.Jump.Text)) menu.Items.Add(section.Jump);
        JumpToCategory.Flyout = menu;
        searchDelay.Tick += (_, _) => FilterGallery();
        ExampleSearch.TextChanged += (_, _) =>
        {
            searchDelay.Stop();
            searchDelay.Start();
        };
        Closed += (_, _) =>
        {
            galleryClosed = true;
            searchDelay.Stop();
            SetPreviewsVisible(false);
            realizedCards.Clear();
            foreach (var preview in previews.Values) preview.View.Dispose();
            previews.Clear();
        };
        SavedOnly.Click += (_, _) => FilterGallery();
    }

    private void SetPreviewsVisible(bool visible)
    {
        foreach (var (button, body) in realizedCards)
        {
            if (visible) LoadPreview(button, body);
            else (button.Tag as CancellationTokenSource)?.Cancel();
        }
    }

    private void UpdateGallery(Shelf shelf)
    {
        gallery = GalleryCard.Combine(examples, shelf);
        foreach (var removed in previews.Keys.Except(gallery).ToArray())
            if (previews.Remove(removed, out var preview)) preview.View.Dispose();
        SavedOnly.Content = $"Saved ({shelf.Widgets.Count})";
        FilterGallery(resetScroll: false);
    }

    private void FilterGallery(bool resetScroll = true)
    {
        searchDelay.Stop();
        string query = ExampleSearch.Text.Trim();
        bool saved = SavedOnly.IsChecked == true;
        int total = 0, visibleSections = 0;
        bool desktopOnly = true;
        foreach (var section in sections)
        {
            string text = section.Jump.Text.Contains(query, StringComparison.OrdinalIgnoreCase) ? "" : query;
            var matches = gallery.Where(c => c.Matches(text, section.Category, saved)).ToArray();
            if (section.Cards.ItemsSource is not GalleryCard[] current || !current.SequenceEqual(matches))
                section.Cards.ItemsSource = matches;
            section.Jump.Visibility = section.Root.Visibility = matches.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (matches.Length == 0) continue;
            visibleSections++;
            bool desktop = matches.All(c => c.Design.DesktopOnly);
            section.Count.Text = desktop ? $"{matches.Length} · Desktop only" : matches.Length.ToString();
            desktopOnly &= desktop;
            total += matches.Length;
        }
        JumpToCategory.IsEnabled = visibleSections > 1;
        BoardHint.Visibility = total > 0 && desktopOnly ? Visibility.Collapsed : Visibility.Visible;
        ExampleCount.Text = total == 0 ? "No matching widgets. Try a different search or filter." :
            $"{total} {(total == 1 ? "widget" : "widgets")} · Select a card to preview or manage it.";
        if (resetScroll) ExampleScroll.ChangeView(null, 0, null, disableAnimation: true);
    }

    private async void PrepareExample(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        var tile = (Grid)args.Element;
        var button = (Button)tile.FindName("CardButton");
        var card = (GalleryCard)sender.ItemsSourceView.GetAt(args.Index);
        button.CommandParameter = card;
        // UniformGridLayout borrows and immediately recycles the first tile of
        // offscreen sections during measure. Only build cards that survived layout.
        await Task.Yield();
        if (galleryClosed || !ReferenceEquals(button.CommandParameter, card) || button.Content != null) return;

        var options = (Button)tile.FindName("CardOptions");
        var recipe = card.Design;
        var item = card.Example;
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
            string detail = recipe.Kind == "classic" ? " · Desktop only" : card.Private ? " · Private" : card.Demo ? " · Sample data" : "";
            string actionHint = card.CanShowDirectly ? "Add to desktop" : "Manage widget";
            ToolTipService.SetToolTip(button, $"{actionHint}\n{source}{detail} · {recipe.Id}");
        }
        actions.Children.Add(new FontIcon { Glyph = card.Shown ? "\uE712" : "\uE710", FontSize = 14 });
        var body = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, IsHitTestVisible = false };
        Grid.SetRow(body, 1);
        var panel = new Grid { RowSpacing = 8, Children = { header, body } };
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new());
        button.Content = panel;
        realizedCards.Add(button, body);
        if (AppWindow.IsVisible) LoadPreview(button, body);
    }

    private async void LoadPreview(Button button, Viewbox body)
    {
        if (button.Tag is CancellationTokenSource { IsCancellationRequested: false }) return;
        var card = (GalleryCard)button.CommandParameter;
        if (card.Design.Kind == "copilot")
        {
            body.Child ??= CopilotView.Preview(card.Title, small: true);
            return;
        }
        // Schedules, sample timestamps and saved observing sites depend on the current minute.
        long minute = card.Design.Kind is "everyday" or "json" or "rss" or "status" or "glucose" ||
            (card.Saved && card.Design.Kind == "science") ? DateTimeOffset.UtcNow.Ticks / TimeSpan.TicksPerMinute : 0;
        if (previews.TryGetValue(card, out var cached) && cached.Minute == minute)
        {
            if (body.Child != cached.View.Root) body.Child = cached.View.Root;
            return;
        }

        using var loading = new CancellationTokenSource();
        button.Tag = loading;
        AdaptiveCardView? pending = null;
        try
        {
            var payload = await Task.Run(() => PreviewPayload(card, loading.Token), loading.Token);
            if (loading.IsCancellationRequested || !ReferenceEquals(button.Tag, loading)) return;
            pending = new AdaptiveCardView(true);
            pending.Root.Width = 284;
            pending.Render(payload);
            body.Child = pending.Root;
            if (previews.Remove(card, out var expired)) expired.View.Dispose();
            previews.Add(card, (pending, minute));
            pending = null;
        }
        catch (OperationCanceledException) when (loading.IsCancellationRequested) { }
        catch (Exception e) when (ExchangeError(e))
        {
            if (loading.IsCancellationRequested) return;
            var error = Ui.Label($"Could not preview this card. {e.Message}", "Caption");
            error.MaxWidth = 284;
            body.Child = error;
        }
        finally
        {
            pending?.Dispose();
            if (ReferenceEquals(button.Tag, loading)) button.Tag = null;
        }
    }

    private static async Task<string> PreviewPayload(GalleryCard card, CancellationToken token)
    {
        // Prepare images and bind JSON off the UI thread, never using a saved connection.
        var recipe = card.Design;
        var item = card.Example;
        var entry = Entry.New(recipe);
        Snapshot sample;
        if (recipe.Kind == "system")
            sample = PcMonitor.Sample(recipe.Chart == "cpu-gpu-ram");
        else if (recipe.Kind == "science" && item != null && !card.Saved)
        {
            var image = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Assets", "Science", $"{recipe.Topic}.png"), token);
            string footer = item.Credit == null ? recipe.Site.Name : $"{item.Credit} · {recipe.Site.Name}";
            if (string.IsNullOrWhiteSpace(item.Value) || string.IsNullOrWhiteSpace(item.Detail))
                throw new InvalidDataException("Missing science sample.");
            sample = new Snapshot(item.Value, Image: image, Detail: item.Detail, Footer: footer);
        }
        else
        {
            sample = await WidgetData.Load(entry, token);
            if (item?.Value != null && recipe.Kind != "science") sample = sample with { Value = item.Value };
        }
        token.ThrowIfCancellationRequested();
        return Cards.Render(entry, sample, "medium", DateTimeOffset.UtcNow, desktop: true).Template;
    }

    private void ReleaseExample(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args)
    {
        var tile = (Grid)args.Element;
        var button = (Button)tile.FindName("CardButton");
        var card = (GalleryCard)button.CommandParameter;
        button.CommandParameter = null;
        if (!realizedCards.Remove(button, out var body)) return;
        (button.Tag as CancellationTokenSource)?.Cancel();
        var options = (Button)tile.FindName("CardOptions");
        options.CommandParameter = null;
        options.Visibility = Visibility.Collapsed;
        body.Child = null;
        // Only retain the finite built-in catalog, not an unbounded personal library.
        if (card.Example == null && previews.Remove(card, out var preview)) preview.View.Dispose();
        ToolTipService.SetToolTip(button, null);
        button.Tag = button.Content = null;
    }

    private Task AddExample(WidgetExample example) =>
        Import(() => Task.FromResult<(string, string)?>((example.Design.GetRawText(), example.Title)), fromGallery: true);

    private async void ChooseCard(object sender, RoutedEventArgs args)
    {
        var card = (GalleryCard)((Button)sender).CommandParameter;
        if (card.CanShowDirectly) Change(s => s.Show(card.Design.Id));
        else if (card.Shown) ManageCard(sender, args);
        else await AddExample(card.Example!);
    }

    private async Task Rename(string id)
    {
        var recipe = store.Read().Find(id).Recipe;
        var name = new TextBox { Header = "Widget name", Text = recipe.Title, MaxLength = 64 };
        AutomationProperties.SetAutomationId(name, "RenameTitle");
        name.Loaded += (_, _) => name.SelectAll();
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot, Title = "Rename widget", Content = new StackPanel { Spacing = 10, MinWidth = 300, Children = { name, error } },
            PrimaryButtonText = "Save", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            try { (recipe with { Title = name.Text.Trim() }).Validate(); }
            catch (InvalidDataException e)
            {
                args.Cancel = true;
                error.Message = e.Message;
                error.IsOpen = true;
            }
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        Change(s => s.Apply(s.Find(id).Recipe with { Title = name.Text.Trim() }));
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
        if (card.Design.Kind is not ("timer" or "note" or "system" or "science" or "everyday" or "classic" or "copilot"))
            Add("Source", "Source", async () => await Configure(store.Read().Find(id)));
        Add("Rename", "Rename", async () => await Rename(id));
        Add("Export", "Export", async () => await ExportWidget(id));
        if (card.Example is { } original)
            Add("Add another from template", "AddCopy", async () => await AddExample(original));
        menu.ShowAt(button);
    }
}
