using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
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
    private TrayIcon? tray;
    private readonly Windows.Storage.ApplicationDataContainer settings = Windows.Storage.ApplicationData.Current.LocalSettings;

    public MainWindow()
    {
        InitializeComponent();
        WidgetRequest.Text = prompt.Example;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        var scale = DesktopWindow.Scale(this);
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.ResizeClient(new SizeInt32(Math.Min((int)(1080 * scale), work.Width - (int)(32 * scale)),
            Math.Min((int)(800 * scale), work.Height - (int)(56 * scale))));
        AppWindow.Move(new PointInt32(work.X + (work.Width - AppWindow.Size.Width) / 2,
            work.Y + (work.Height - AppWindow.Size.Height) / 2));
        AppWindow.Closing += (_, e) =>
        {
            if (quitting || (windows.Count == 0 && tray == null)) return;
            e.Cancel = true;
            SetPreviewsVisible(false);
            AppWindow.Hide();
        };
        if (settings.Values["TrayOnly"] is true) SetTrayOnly(true);
        pulse.Tick += (_, _) =>
        {
            if (openRequested.WaitOne(0)) Open();
            if (previewRequested.WaitOne(0)) Preview();
            if (File.GetLastWriteTimeUtc(store.FileName) != changed) Sync();
            classicPreview?.Tick(DateTimeOffset.UtcNow);
            foreach (var window in windows.Values.ToArray()) window.Tick();
        };
        LoadExamples();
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
        SetPreviewsVisible(true);
        Activate();
    }

    private void ChangeTrayOnly(object sender, RoutedEventArgs args) => SetTrayOnly(TrayOnly.IsChecked == true);

    private void SetTrayOnly(bool enabled)
    {
        if (enabled && tray == null)
        {
            try { tray = new TrayIcon(this, Open, Quit, TrayFailed); }
            catch (System.ComponentModel.Win32Exception)
            {
                TrayOnly.IsChecked = false;
                settings.Values["TrayOnly"] = false;
                Report("Could not add the notification area icon. Taskbar buttons remain visible.");
                return;
            }
        }
        AppWindow.IsShownInSwitchers = !enabled;
        foreach (var window in windows.Values) window.AppWindow.IsShownInSwitchers = !enabled;
        if (!enabled)
        {
            tray?.Dispose();
            tray = null;
        }
        TrayOnly.IsChecked = enabled;
        settings.Values["TrayOnly"] = enabled;
    }

    private void TrayFailed()
    {
        SetTrayOnly(false);
        Report("The notification area icon could not be used. Taskbar buttons are visible again.");
    }

    private void Quit(object sender, RoutedEventArgs args) => Quit();

    private void Quit()
    {
        quitting = true;
        tray?.Dispose();
        tray = null;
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

    internal void Change(Action<Shelf> change)
    {
        try
        {
            store.Change(change);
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
            if (windows.TryGetValue(group.Key, out var window))
            {
                if (window.Frameless == DesktopWindow.IsStandaloneClassic(group, shelf) &&
                    window.Floating == DesktopWindow.IsStandaloneCopilot(group, shelf))
                {
                    window.Apply(group, shelf);
                    continue;
                }
                window.Dismiss();
            }
            windows[group.Key] = window = new DesktopWindow(this, group, shelf);
            window.AppWindow.IsShownInSwitchers = tray == null;
            window.Reveal();
        }
        if (windows.Count == 0 && tray == null && !AppWindow.IsVisible) Open();

        var keyNow = JsonSerializer.Serialize(shelf.Widgets.Select(w => new
        {
            w.Recipe, w.IsDemo, w.ShareReading, w.IsAuthenticated,
            shown = shelf.Groups.Any(g => g.Items.Contains(w.Recipe.Id))
        }));
        if (keyNow == libraryKey) return;
        libraryKey = keyNow;
        UpdateGallery(shelf);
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
                    : r.Plan?.DesktopOnly == true ? "Read-only report. Readings stay off Windows Widgets."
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
                    current.ProtectedAddress != old.ProtectedAddress || r.Kind == "json" && current.Recipe.Plan != r.Plan)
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
}
