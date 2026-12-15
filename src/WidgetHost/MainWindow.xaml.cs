using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Widgets.Providers;
using WidgetCore;
using Windows.Graphics;

namespace WidgetHost;

public sealed partial class MainWindow : Window
{
    private readonly Dictionary<Guid, DesktopWindow> windows = [];
    private readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Store store = WidgetData.Store;
    private readonly EventWaitHandle openRequested = new(false, EventResetMode.AutoReset, @"Local\WidgetShelf.Open");
    private readonly EventWaitHandle previewRequested = new(false, EventResetMode.AutoReset, @"Local\WidgetShelf.Preview");
    private DesktopWindow? preview;
    private DateTime changed;
    private string? libraryKey;
    private bool quitting;

    public MainWindow()
    {
        InitializeComponent();
        WidgetRequest.Text = prompt.Example;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        var scale = DesktopWindow.Scale(this);
        AppWindow.ResizeClient(new SizeInt32((int)(660 * scale), (int)(660 * scale)));
        AppWindow.Closing += (_, e) =>
        {
            if (quitting || windows.Count == 0) return;
            e.Cancel = true;
            AppWindow.Hide();
        };
        pulse.Tick += (_, _) =>
        {
            if (openRequested.WaitOne(0)) Open();
            if (previewRequested.WaitOne(0)) Preview();
            if (File.GetLastWriteTimeUtc(store.FileName) != changed) Sync();
            foreach (var window in windows.Values.ToArray()) window.Tick();
        };
        try
        {
            WidgetData.Seed();
            Sync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            Report("Cannot open saved widgets. " + e.Message);
        }
        pulse.Start();
        _ = WatchReleases(updateLifetime.Token);
    }

    private void Preview()
    {
        var file = Path.Combine(Path.GetDirectoryName(store.FileName)!, "preview.json");
        try
        {
            var recipe = Recipe.Parse(File.ReadAllText(file));
            File.Delete(file);
            var sample = new Shelf();
            sample.Apply(recipe);
            preview?.Dismiss();
            preview = new DesktopWindow(null, sample.Show(recipe.Id), sample);
            preview.Closed += (_, _) => preview = null;
            preview.Activate();
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            Report("Cannot load the offline preview. " + e.Message);
        }
    }

    internal void Open()
    {
        AppWindow.Show();
        Activate();
    }

    private void Quit(object sender, RoutedEventArgs args)
    {
        quitting = true;
        updateLifetime.Cancel();
        pulse.Stop();
        preview?.Dismiss();
        openRequested.Dispose();
        previewRequested.Dispose();
        foreach (var window in windows.Values.ToArray()) window.Dismiss();
        Close();
    }

    internal void Report(string message)
    {
        Problem.Severity = InfoBarSeverity.Error;
        Problem.Message = message;
        Problem.IsOpen = true;
        Open();
    }

    internal void Change(Action<Shelf> change, string? confirmation = null)
    {
        try
        {
            store.Change(change);
            if (confirmation != null) Success(confirmation);
            Sync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
            or InvalidDataException or TimeoutException or JsonException)
        {
            Report("Could not update Widget Canvas. " + e.Message);
        }
    }

    private void Sync()
    {
        changed = File.GetLastWriteTimeUtc(store.FileName);
        Shelf shelf;
        try { shelf = store.Read(); }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException)
        {
            Report("Cannot read saved widgets. The previous layout is still open.");
            return;
        }
        foreach (var key in windows.Keys.Except(shelf.Groups.Select(g => g.Key)).ToArray())
        {
            windows[key].Dismiss();
            windows.Remove(key);
        }
        foreach (var group in shelf.Groups)
        {
            if (windows.TryGetValue(group.Key, out var window)) window.Apply(group, shelf);
            else
            {
                windows[group.Key] = window = new DesktopWindow(this, group, shelf);
                window.Reveal();
            }
        }
        if (windows.Count == 0 && !AppWindow.IsVisible) Open();

        var keyNow = JsonSerializer.Serialize(shelf.Widgets.Select(w => new
        {
            w.Recipe.Id, w.Recipe.Title, w.Recipe.Source, w.IsDemo, w.ShareReading, w.IsAuthenticated,
            shown = shelf.Groups.Any(g => g.Items.Contains(w.Recipe.Id))
        }));
        if (keyNow == libraryKey) return;
        libraryKey = keyNow;
        Library.Children.Clear();
        foreach (var widget in shelf.Widgets)
        {
            var recipe = widget.Recipe;
            string id = recipe.Id;
            bool shown = shelf.Groups.Any(g => g.Items.Contains(id));
            var row = new Grid { Padding = new Thickness(16), ColumnSpacing = 8, CornerRadius = new CornerRadius(8),
                Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] };
            row.ColumnDefinitions.Add(new());
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var labels = new StackPanel { Spacing = 4 };
            labels.Children.Add(Ui.Label(recipe.Title, "BodyStrong"));
            var detail = widget.IsDemo ? $"{recipe.Source} · Sample data" : recipe.Source ?? recipe.Kind;
            if (widget.IsPrivate) detail += " · Private";
            labels.Children.Add(Ui.Label($"{detail}  /  {id}", "Caption"));
            row.Children.Add(labels);
            if (recipe.Kind is not ("timer" or "note"))
            {
                var settings = Ui.Button("Source", "Source-" + id, async () => await Configure(store.Read().Find(id)));
                Grid.SetColumn(settings, 1);
                row.Children.Add(settings);
            }
            var show = Ui.Button(shown ? "Hide" : "Float", "Float-" + id,
                () => Change(s => s.Arrange(id, shown ? "hide" : "show")));
            if (!shown) show.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            Grid.SetColumn(show, 2);
            row.Children.Add(show);
            var export = Ui.Button("Export", "Export-" + id, async () => await ExportWidget(id));
            AutomationProperties.SetName(export, "Export " + recipe.Title);
            Grid.SetColumn(export, 3);
            row.Children.Add(export);
            Library.Children.Add(row);
        }
    }

    private async void SetUpBoard(object sender, RoutedEventArgs args)
    {
        var button = (Button)sender;
        button.IsEnabled = false;
        try
        {
            var pins = await Task.Run(() => WidgetManager.GetDefault().GetWidgetInfos()
                .Select(info => (Id: info.WidgetContext.Id, Binding: info.CustomState ?? "")).ToArray());
            if (pins.Length == 0)
            {
                Problem.Severity = InfoBarSeverity.Informational;
                Problem.Message = "First press Win+W and select +. Find Canvas Widgets under C (or Widget Canvas under W), choose My Widget and select Add widget. Then return here to set it up.";
                Problem.IsOpen = true;
                return;
            }
            var shelf = store.Read();
            var recipes = shelf.Widgets.Where(w => !w.IsPrivate).Select(w => w.Recipe).ToArray();
            if (recipes.Length == 0)
            {
                Report("Add a non-private widget to your library first. Private readings stay on your desktop.");
                return;
            }

            var pin = new ComboBox { Header = "Win+W pin", PlaceholderText = "Choose a pin", HorizontalAlignment = HorizontalAlignment.Stretch };
            var card = new ComboBox { Header = "Saved widget", PlaceholderText = "Choose a widget", HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(pin, "BoardPin");
            AutomationProperties.SetAutomationId(card, "BoardCard");
            foreach (var (id, binding) in pins)
            {
                var title = shelf.Widgets.Find(w => w.Recipe.Id == binding)?.Recipe.Title;
                pin.Items.Add($"{Cards.PinCode(id)} · {title ?? "Not set up"}");
            }
            foreach (var recipe in recipes) card.Items.Add($"{recipe.Title} ({recipe.Id})");
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(Ui.Label("Match the code on My Widget in Win+W. To see it again, choose … → Customize widget."));
            panel.Children.Add(pin);
            panel.Children.Add(card);
            panel.Children.Add(Ui.Label("Private widgets aren't listed. Windows may cache widgets shown on the board.", "Caption"));
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot, Title = "Set up Win+W", Content = new ScrollViewer { Content = panel },
                PrimaryButtonText = "Save", CloseButtonText = "Cancel", IsPrimaryButtonEnabled = false
            };
            card.IsEnabled = false;
            card.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = card.SelectedIndex >= 0;
            pin.SelectionChanged += (_, _) =>
            {
                card.IsEnabled = pin.SelectedIndex >= 0;
                card.SelectedIndex = card.IsEnabled ? Array.FindIndex(recipes, r => r.Id == pins[pin.SelectedIndex].Binding) : -1;
            };
            if (pins.Length == 1) pin.SelectedIndex = 0;
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var selected = pins[pin.SelectedIndex];
            var recipeId = recipes[card.SelectedIndex].Id;
            await Task.Run(() => BoardProvider.Configure(selected.Id, selected.Binding, recipeId));
            Success("Saved. Open Win+W to see your widget.");
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or NotSupportedException)
        {
            System.Diagnostics.Trace.TraceWarning("Windows Widgets setup failed: {0:X8}", e.HResult);
            Report("Can't reach Windows Widgets. Open Win+W and try again.");
        }
        catch (Exception e) when (ExchangeError(e)) { Report("Could not set up Win+W. " + e.Message); }
        finally { button.IsEnabled = true; }
    }

    private async Task Configure(Entry old)
    {
        var r = old.Recipe;
        var address = new PasswordBox { Header = "HTTPS address", PlaceholderText = old.IsDemo ?
            "Paste the private address here" : "Leave blank to keep current address", PasswordRevealMode = PasswordRevealMode.Hidden };
        AutomationProperties.SetAutomationId(address, "Connection");
        var consent = new CheckBox { Content = "Also share readings with Windows Widgets", IsChecked = old.ShareReading };
        AutomationProperties.SetAutomationId(consent, "BoardConsent");
        var authenticated = new CheckBox { Content = "Use a bearer token (desktop only)", IsChecked = old.IsAuthenticated };
        var bearer = new PasswordBox { Header = "Bearer token", PlaceholderText = "Token only, without “Bearer”",
            PasswordRevealMode = PasswordRevealMode.Hidden };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Ui.Label(r.Kind switch
        {
            "glucose" => "Nightscout entries.json · read every five minutes while displayed. The address is encrypted for your Windows user.",
            "map" => "Use a public map or camera image you have permission to display. The snapshot refreshes every five minutes.",
            "rss" => "Read the first headline from a public RSS or Atom feed. Headlines may appear in Windows Widgets.",
            "json" => $"Read {r.Field} by HTTPS GET every five minutes while displayed.",
            _ => "Check one web address every minute while displayed. The response status may appear in Windows Widgets."
        }));
        panel.Children.Add(address);
        if (r.Kind == "json")
        {
            AutomationProperties.SetAutomationId(authenticated, "UseBearer");
            AutomationProperties.SetAutomationId(bearer, "BearerToken");
            panel.Children.Add(authenticated);
            panel.Children.Add(bearer);
            var notice = Ui.Label("", "Caption");
            panel.Children.Add(notice);
            void UpdateMode()
            {
                bool useToken = authenticated.IsChecked == true;
                bearer.Visibility = useToken ? Visibility.Visible : Visibility.Collapsed;
                bearer.Password = "";
                address.PlaceholderText = old.IsDemo || old.IsAuthenticated || useToken
                    ? "Enter the full HTTPS address" : "Leave blank to keep current address";
                notice.Text = useToken
                    ? "Enter both address and token to save. Use a trusted read-only endpoint. Both are encrypted for your Windows user. Readings stay off Windows Widgets."
                    : "Use public data only. Windows Widgets may display and cache this value.";
            }
            address.PasswordChanged += (_, _) => bearer.Password = "";
            authenticated.Click += (_, _) => UpdateMode();
            UpdateMode();
        }
        if (r.Kind == "glucose")
        {
            panel.Children.Add(consent);
            panel.Children.Add(Ui.Label("Windows can cache cards and may show them on other surfaces. Turning sharing off requests replacement, but cannot erase copies already cached.", "Caption"));
        }
        var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = r.Source, Content = new ScrollViewer { Content = panel },
            PrimaryButtonText = "Save", SecondaryButtonText = old.IsDemo ? "" : "Disconnect", CloseButtonText = "Cancel" };
        if (r.Kind == "json")
        {
            var validation = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
            AutomationProperties.SetAutomationId(validation, "SourceValidation");
            panel.Children.Add(validation);
            dialog.PrimaryButtonClick += (_, args) =>
            {
                try
                {
                    if (authenticated.IsChecked == true) Feeds.AuthenticatedAddress(address.Password, bearer.Password);
                    else if (address.Password.Length > 0 || old.IsDemo || old.IsAuthenticated) Feeds.Address(address.Password);
                }
                catch (InvalidDataException e)
                {
                    args.Cancel = true;
                    validation.Message = e.Message;
                    validation.IsOpen = true;
                }
            };
        }
        try
        {
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.None) return;
            string? protectedUri = result == ContentDialogResult.Secondary ? null :
                r.Kind == "json" ? await Feeds.ProtectJson(old, address.Password,
                    authenticated.IsChecked == true ? bearer.Password : null, WidgetData.ProtectText) :
                address.Password.Length == 0 && old.ProtectedAddress != null ? old.ProtectedAddress :
                await WidgetData.Protect(address.Password);
            bool share = protectedUri != null && r.Kind == "glucose" && consent.IsChecked == true;
            Change(s =>
            {
                var current = s.Find(r.Id);
                if (current.Recipe.Kind != r.Kind || current.Recipe.Source != r.Source || current.Recipe.Field != r.Field ||
                    current.ProtectedAddress != old.ProtectedAddress)
                    throw new InvalidOperationException("The source changed. Please reopen Source.");
                s.Replace(current with { ProtectedAddress = protectedUri, ShareReading = share });
            });
            if (r.Kind == "glucose" && old.ShareReading && (!share || old.ProtectedAddress != protectedUri))
                await Task.Run(() => BoardProvider.ClearReading(r.Id));
        }
        catch (InvalidDataException e) { Report(e.Message); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException)
        {
            Report("Windows could not complete the source or Board update. Check the saved source and remove any old pin.");
        }
        finally { bearer.Password = address.Password = ""; }
    }
}

internal static class Ui
{
    internal static TextBlock Label(string text, string style = "Body") => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources[style + "TextBlockStyle"]
    };

    internal static Button Button(string title, string id, Action run)
    {
        var button = new Button { Content = title };
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) => run();
        return button;
    }
}
