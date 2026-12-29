using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.Storage.Pickers;
using WidgetCore;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.DataTransfer;

namespace WidgetHost;

public sealed partial class MainWindow
{
    private static readonly string[] SkillNames = ["widget-canvas", "arrange-windows-widgets"];
    private sealed record AgentPrompt(string Prefix, string Example, string GuidePrefix);
    private readonly AgentPrompt prompt = JsonSerializer.Deserialize<AgentPrompt>(ReadSkill("prompt"), JsonSerializerOptions.Web)
        ?? throw new InvalidDataException("The packaged agent prompt is missing.");
    private bool importing;
    private ClassicView? classicPreview;
    private string? addingClassic;

    internal ClassicView OpenClassic(string id, DesktopClassic design)
    {
        if (addingClassic != id || classicPreview == null) return new ClassicView(design, preview: false);
        var view = classicPreview;
        classicPreview = null;
        return view;
    }

    private static string ReadSkill(string name)
    {
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream($"Skills.{name}")
            ?? throw new InvalidDataException("The packaged skill is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private void Success(string message)
    {
        Problem.Severity = InfoBarSeverity.Success;
        Problem.Message = message;
        Problem.IsOpen = true;
    }

    private static bool ExchangeError(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or JsonException or COMException or ArgumentException or InvalidOperationException;

    private void CopyPrompt(object sender, RoutedEventArgs args) => CopyRequest(false);
    private void CopyFullGuide(object sender, RoutedEventArgs args) => CopyRequest(true);

    private void CopyRequest(bool full)
    {
        try
        {
            string request = Regex.Replace(WidgetRequest.Text.Trim(), @"\s+", " ");
            if (request.Length == 0)
            {
                WidgetRequest.Focus(FocusState.Programmatic);
                Report("Describe a widget first.");
                return;
            }
            string prefix = full ? $"{ReadSkill("widget-canvas").TrimEnd().ReplaceLineEndings("\n")}\n{prompt.GuidePrefix}" : prompt.Prefix;
            var data = new DataPackage();
            data.SetText($"{prefix} {request}");
            Clipboard.SetContent(data);
            Clipboard.Flush();
            Success("Copied. Paste into your agent of choice.");
        }
        catch (Exception e) when (ExchangeError(e)) { Report("Could not copy the prompt. " + e.Message); }
    }

    private async void PasteWidget(object sender, RoutedEventArgs args)
    {
        await Import(async () =>
        {
            var data = Clipboard.GetContent();
            if (!data.Contains(StandardDataFormats.Text)) throw new InvalidDataException("Copy widget JSON first.");
            return (await data.GetTextAsync(), "Pasted card");
        });
    }

    private async void ImportCard(object sender, RoutedEventArgs args)
    {
        await Import(async () =>
        {
            var picker = new FileOpenPicker(AppWindow.Id);
            picker.FileTypeFilter.Add(".widgetcanvas");
            picker.FileTypeFilter.Add(".json");
            var file = await picker.PickSingleFileAsync();
            return file == null ? null : await ReadWidget(file.Path);
        });
    }

    internal async void HandleActivation(AppActivationArguments activation)
    {
        Open();
        if (activation.Kind != ExtendedActivationKind.File) return;
        if (activation.Data is not IFileActivatedEventArgs files || files.Files.Count != 1)
        {
            Report("Open one .widgetcanvas file at a time.");
            return;
        }
        string path = files.Files[0].Path;
        await Import(async () => await ReadWidget(path));
    }

    private static async Task<(string Text, string Title)> ReadWidget(string path)
    {
        if (new FileInfo(path).Length > 262144) throw new InvalidDataException("Choose a widget under 64K characters.");
        string title = Path.GetFileNameWithoutExtension(path);
        return (await File.ReadAllTextAsync(path), title.Length is > 0 and <= 64 ? title : "Adaptive Card");
    }

    private static CheckBox FeedChoice(StackPanel panel, PublicFeed feed, bool exporting)
    {
        var host = feed.Address.Host;
        var label = exporting ? $"Include public feed from {host}" : $"Connect to {host} after import";
        var choice = new CheckBox { Content = Ui.Label(label), IsChecked = false };
        AutomationProperties.SetAutomationId(choice, exporting ? "IncludePublicFeed" : "ConnectPublicFeed");
        AutomationProperties.SetName(choice, label);
        panel.Children.Add(choice);
        panel.Children.Add(Ui.Label(feed.Address.AbsoluteUri, "Caption"));
        return choice;
    }

    private async Task Import(Func<Task<(string Text, string Title)?>> read, bool fromGallery = false)
    {
        if (importing) { Report("Finish the current import first."); return; }
        importing = true;
        try
        {
            var input = await read();
            if (input == null) return;
            var recipe = Recipe.FromExchange(input.Value.Text, input.Value.Title, out var feed);
            bool copy = store.Read().Widgets.Any(w => w.Recipe.Id == recipe.Id);
            if (copy) recipe = recipe with { Id = $"card-{Guid.NewGuid():N}" };
            var title = new TextBox { Header = "Widget name", Text = recipe.Title, MaxLength = 64 };
            AutomationProperties.SetAutomationId(title, "ImportTitle");
            var sample = Entry.New(recipe);
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(title);
            if (copy) panel.Children.Add(Ui.Label("This widget already exists. A separate copy will be added."));
            using var previewCard = recipe.Kind is "classic" or "copilot" ? null : new AdaptiveCardView(true);
            if (previewCard != null)
            {
                var snapshot = await WidgetData.Load(sample, CancellationToken.None);
                previewCard.Render(Cards.Render(sample, snapshot, "large", DateTimeOffset.UtcNow, desktop: true).Template);
            }
            CheckBox? connect = null;
            if (recipe.Classic is { } classic)
            {
                panel.MaxWidth = 360;
                panel.Children.Add(Ui.Label($"Desktop only. {classic.Note}", "Caption"));
                classicPreview = new ClassicView(classic, preview: true);
                if (fromGallery) classicPreview.FollowWindowsMedia();
                classicPreview.Root.MaxHeight = 280;
                panel.Children.Add(classicPreview.Root);
            }
            else if (recipe.Kind == "copilot")
            {
                var view = CopilotView.Preview(recipe.Title, small: false);
                title.TextChanged += (_, _) => view.SetTitle(title.Text.Trim());
                panel.MaxWidth = 360;
                panel.Children.Add(Ui.Label("Desktop only. Shown with sample sessions. Yours appear after you add it.", "Caption"));
                panel.Children.Add(new Viewbox { Child = view, MaxHeight = 400, StretchDirection = StretchDirection.DownOnly });
            }
            else if (feed != null)
            {
                connect = FeedChoice(panel, feed, exporting: false);
                panel.Children.Add(Ui.Label("Preview uses sample data. Leave unchecked to stay offline.", "Caption"));
            }
            else if (recipe.Kind == "science")
            {
                panel.MaxWidth = 360;
                panel.Children.Add(Ui.Label($"{recipe.Site.Name} ({recipe.Site.TimeZone})\n" +
                    (sample.IsDemo ? "Sample only. Enable the provider in Settings after import." : "Calculated locally. Change location in Settings."), "Caption"));
            }
            else if (recipe.Plan != null)
            {
                panel.MaxWidth = 360;
                string note = sample.IsDemo ? (recipe.Plan.DesktopOnly ? "Desktop only. " : "") + "Sample only. Set up HTTPS in Source after adding." :
                    recipe.Plan.DesktopOnly ? "Simulated preview. Windows device data stays on the desktop." :
                    "Calculated locally from the plan. Edit defaults in Settings.";
                panel.Children.Add(Ui.Label(note, "Caption"));
            }
            else if (recipe.Kind == "system")
            {
                panel.MaxWidth = 360;
                panel.Children.Add(Ui.Label("Measured locally on this PC. No data is sent.", "Caption"));
            }
            else if (sample.IsDemo) panel.Children.Add(Ui.Label("Sample data only. Connect your own source after import.", "Caption"));
            if (previewCard != null)
                panel.Children.Add(recipe.Kind == "science" ? previewCard.Root : new ScrollViewer { Content = previewCard.Root, MaxHeight = 300 });
            var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Preview widget",
                Content = new ScrollViewer { Content = panel }, PrimaryButtonText = "Add to desktop", SecondaryButtonText = "Library only", CloseButtonText = "Cancel" };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.None) return;
            // Carry the selected face, page or puzzle into the new window. The meter
            // always gets a fresh live view, never the simulated preview readings.
            if (result == ContentDialogResult.Primary && classicPreview != null && recipe.Classic?.Key != "meter")
            {
                panel.Children.Remove(classicPreview.Root);
                classicPreview.Root.ClearValue(FrameworkElement.MaxHeightProperty);
                addingClassic = recipe.Id;
            }
            var protectedAddress = feed != null && connect?.IsChecked == true
                ? await WidgetData.Protect(feed.Address.AbsoluteUri) : null;
            Change(s =>
            {
                s.Import(recipe with { Title = title.Text.Trim() });
                if (protectedAddress != null)
                    s.Replace(s.Find(recipe.Id) with { ProtectedAddress = protectedAddress });
                if (result == ContentDialogResult.Primary) s.Show(recipe.Id);
            });
        }
        catch (JsonException e) when (e.Path != null)
        {
            Report($"Unsupported widget field or value at line {e.LineNumber + 1}. Check for a newer Widget Canvas version or review the widget in the designer.");
        }
        catch (JsonException e)
        {
            Report($"Invalid widget JSON at line {(e.LineNumber ?? 0) + 1}. Copy only the JSON object, not surrounding prose.");
        }
        catch (Exception e) when (ExchangeError(e)) { Report("Could not import widget. " + e.Message); }
        finally
        {
            classicPreview?.Dispose();
            classicPreview = null;
            addingClassic = null;
            importing = false;
        }
    }

    private async Task ExportWidget(string id)
    {
        try
        {
            var entry = store.Read().Find(id);
            var recipe = entry.Recipe;
            var feed = await WidgetData.ExportableFeed(entry);
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(Ui.Label("Includes the design, plan settings, text, public links, coordinates, source label and field selector. Excludes credentials, readings, timer state and desktop layout."));
            CheckBox? include = null;
            if (feed != null)
            {
                include = FeedChoice(panel, feed, exporting: true);
                panel.Children.Add(Ui.Label("Anyone with the file can read this URL if included.", "Caption"));
            }
            else panel.Children.Add(Ui.Label("The connected address is not included.", "Caption"));
            var consent = new ContentDialog
            {
                XamlRoot = Content.XamlRoot, Title = "Export " + recipe.Title + "?",
                Content = panel,
                PrimaryButtonText = "Choose file", CloseButtonText = "Cancel"
            };
            if (await consent.ShowAsync() != ContentDialogResult.Primary) return;
            var picker = new FileSavePicker(AppWindow.Id) { SuggestedFileName = id, DefaultFileExtension = ".widgetcanvas" };
            picker.FileTypeChoices.Add("Widget Canvas", [".widgetcanvas"]);
            picker.FileTypeChoices.Add("JSON", [".json"]);
            var file = await picker.PickSaveFileAsync();
            if (file == null) return;
            var text = feed != null && include?.IsChecked == true ? feed.Export() : recipe.Export();
            await File.WriteAllTextAsync(file.Path, text);
            Success("Exported " + Path.GetFileName(file.Path));
        }
        catch (Exception e) when (ExchangeError(e)) { Report("Could not export widget. " + e.Message); }
    }

    private async void InstallSkills(object sender, RoutedEventArgs args)
    {
        var paths = new[] { @".copilot\skills", @".claude\skills", @".agents\skills" };
        var choices = new RadioButtons { Header = "Personal skills folder", SelectedIndex = 0,
            ItemsSource = new[] { "Copilot  ·  " + paths[0], "Claude Code  ·  " + paths[1], "Other agents  ·  " + paths[2] } };
        AutomationProperties.SetAutomationId(choices, "SkillLocation");
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Ui.Label("Add the widget authoring and placement guides to your user profile. These are Markdown instructions, not executable plugins. Existing files are never overwritten."));
        panel.Children.Add(choices);
        var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Install agent skills", Content = panel,
            PrimaryButtonText = "Install", CloseButtonText = "Cancel" };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || choices.SelectedIndex < 0) return;
        int written = 0;
        try
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), paths[choices.SelectedIndex]);
            foreach (var name in SkillNames)
            {
                string directory = Path.Combine(root, name);
                string file = Path.Combine(directory, "SKILL.md");
                if (File.Exists(file)) continue;
                string text = ReadSkill(name);
                Directory.CreateDirectory(directory);
                using var writer = new StreamWriter(new FileStream(file, FileMode.CreateNew, FileAccess.Write));
                writer.Write(text);
                written++;
            }
            Success($"Installed {written} skills in {root}. Skipped {SkillNames.Length - written} existing files. Restart your agent to discover them.");
        }
        catch (Exception e) when (ExchangeError(e)) { Report($"Installed {written} skills before an error. " + e.Message); }
    }

    private async void OpenDesigner(object sender, RoutedEventArgs args)
    {
        if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("https://widgetcanvas.net/designer/")))
            Report("Could not open the designer in your browser.");
    }
}
