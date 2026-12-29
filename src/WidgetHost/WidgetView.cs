using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WidgetCore;

namespace WidgetHost;

internal sealed class WidgetView : IDisposable
{
    public FrameworkElement Root { get; }
    public Button Options { get; }
    private readonly CancellationTokenSource lifetime = new();
    private readonly ChartHistory history = new();
    private readonly AdaptiveCardView? card;
    private readonly ClassicView? classic;
    private readonly CopilotView? copilot;
    internal ClassicView? Classic => classic;
    internal CopilotView? Copilot => copilot;
    private readonly MainWindow? library;
    private readonly TextBlock message = Ui.Label("Loading…");
    private readonly FrameworkElement status;
    private readonly TextBlock? heading;
    private Entry entry;
    private Snapshot? snapshot;
    private DateTimeOffset next = DateTimeOffset.MaxValue;
    private int lastSecond = -1;
    private string? lastStamp;
    private bool loading;
    private int failures;

    public WidgetView(Entry entry, MenuFlyout menu, MainWindow? library, bool frameless)
    {
        this.entry = entry;
        this.library = library;
        var recipe = entry.Recipe;
        Options = new Button { Content = new SymbolIcon(Symbol.More), Flyout = menu,
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"] };
        AutomationProperties.SetAutomationId(Options, "Menu-" + recipe.Id);
        AutomationProperties.SetName(Options, "Options for " + recipe.Title);
        if (recipe.Classic is { } design)
        {
            classic = library?.OpenClassic(recipe.Id, design) ?? new ClassicView(design, preview: true);
            classic.AttachMediaOptions(menu);
        }
        if (frameless && classic != null)
        {
            message.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
            status = new Border
            {
                Child = message, Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(235, 26, 32, 39)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            Root = new Grid { Children = { classic.Root, status }, ContextFlyout = menu };
            StartClassic();
            return;
        }
        if (recipe.Kind == "copilot")
        {
            Root = copilot = new CopilotView(recipe.Title, Options, live: library != null, floating: frameless, entry.ProjectColors, entry.SessionFilter, entry.Folds, entry.Hidden, entry.Compact, entry.Palette, entry.Dark) { ContextFlyout = menu };
            copilot.Filtered += filter => library?.Change(s => s.Replace(s.Find(recipe.Id) with { SessionFilter = filter.Active ? filter : null }));
            copilot.Hid += hidden => library?.Change(s => s.Replace(s.Find(recipe.Id) with { Hidden = hidden.Length > 0 ? hidden : null }));
            copilot.Folded += folds => library?.Change(s => s.Replace(s.Find(recipe.Id) with { Folds = folds.Count > 0 ? folds : null }));
            copilot.Switched += () => library?.Change(s => s.Replace(s.Find(recipe.Id) with { Compact = copilot.Compact }));
            copilot.Rethemed += () => library?.Change(s => s.Replace(s.Find(recipe.Id) with { Palette = copilot.Palette, Dark = copilot.Dark }));
            copilot.Recolored += colors => library?.Change(s => s.Replace(s.Find(recipe.Id) with { ProjectColors = colors.Count > 0 ? colors : null }));
            copilot.SetMenu(menu);
            status = message;
            return;
        }
        var panel = new StackPanel { Padding = new Thickness(20, 12, 20, 16), Spacing = 8 };
        Root = panel;
        status = message;
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new());
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        heading = Ui.Label(recipe.Title, "Subtitle");
        heading.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(heading);
        Grid.SetColumn(Options, 1);
        header.Children.Add(Options);
        panel.Children.Add(header);
        if (entry.IsDemo || library == null)
            panel.Children.Add(Ui.Label(library == null ? "OFFLINE PREVIEW" : "SAMPLE DATA", "Caption"));
        panel.Children.Add(status);
        if (classic != null)
        {
            panel.Children.Add(classic.Root);
            StartClassic();
            return;
        }
        card = new AdaptiveCardView(library == null);
        card.Execute += Act;
        card.Error += ShowError;
        panel.Children.Add(card.Root);
        _ = Refresh();
    }

    private void StartClassic()
    {
        if (library != null) classic?.FollowWindowsMedia();
        if (entry.Recipe.Classic?.Key == "meter" && library != null) _ = Refresh();
        else status.Visibility = Visibility.Collapsed;
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        classic?.Dispose();
        card?.Dispose();
    }

    private void ShowError(string message)
    {
        this.message.Text = message;
        status.Visibility = Visibility.Visible;
    }

    private void Act(string verb)
    {
        if (library == null) return;
        if (!CardTemplate.HasAction(entry.Recipe, verb))
        {
            ShowError("Action not enabled for this card.");
            return;
        }
        if (verb == "refresh") _ = Refresh(locate: entry.Recipe.Plan is EverydayPlan.Mouse);
        else library.Change(s => s.TimerAction(entry.Recipe.Id, verb));
    }

    public void SetTimer(Countdown timer)
    {
        if (entry.Timer == timer) return;
        entry = entry with { Timer = timer };
        lastSecond = -1;
        Tick();
    }

    public void SetTitle(string title)
    {
        if (heading != null) heading.Text = title;
        copilot?.SetTitle(title);
        AutomationProperties.SetName(Options, "Options for " + title);
        if (ToolTipService.GetToolTip(Options) != null) ToolTipService.SetToolTip(Options, "Options for " + title);
    }

    public void SetMenu(MenuFlyout menu)
    {
        classic?.AttachMediaOptions(menu);
        Options.Flyout = menu;
        if (Root.ContextFlyout != null) Root.ContextFlyout = menu;
        copilot?.SetMenu(menu);
    }

    public void Tick()
    {
        var now = DateTimeOffset.UtcNow;
        if (!loading && now >= next) _ = Refresh();
        if (classic != null) { classic.Tick(now); return; }
        if (copilot != null) { copilot.Tick(now); return; }
        if (snapshot == null || card == null) return;
        int second = entry.Timer.Left(now);
        string stamp = snapshot.TimeLabel(now);
        if (lastSecond == second && stamp == lastStamp) return;
        lastSecond = second;
        lastStamp = stamp;
        try
        {
            card.Render(Cards.Render(entry, snapshot, "large", now, desktop: true).Template);
            status.Visibility = Visibility.Collapsed;
        }
        catch (Exception e) when (e is InvalidDataException or COMException or ArgumentException)
        {
            ShowError($"Unable to render Adaptive Card (0x{e.HResult:X8}).");
        }
    }

    private async Task Refresh(bool locate = false)
    {
        if (loading) return;
        loading = true;
        try
        {
            if (locate)
            {
                message.Text = "Locating in two seconds…";
                status.Visibility = Visibility.Visible;
                await Task.Delay(2000, lifetime.Token);
            }
            var result = await WidgetData.Load(entry, lifetime.Token, history, preview: library == null, locate: locate);
            if (lifetime.IsCancellationRequested) return;
            snapshot = result;
            failures = result.Error != null ? failures + 1 : 0;
            if (classic != null)
            {
                if (result.Usage is { } usage)
                {
                    classic.SetUsage(usage);
                    status.Visibility = Visibility.Collapsed;
                }
                else
                {
                    classic.Root.Visibility = Visibility.Collapsed;
                    ShowError(result.Error ?? "No current CPU or RAM measurement.");
                }
                next = DateTimeOffset.UtcNow + WidgetData.RefreshAfter(entry.Recipe, failures);
            }
            else if (entry.Recipe.Plan is EverydayPlan.Mouse)
                next = locate ? DateTimeOffset.UtcNow.AddSeconds(8) : DateTimeOffset.MaxValue;
            else if (entry.ProtectedAddress != null || (library != null && (entry.IsDemo || entry.Recipe.Kind is "science" or "system" or "everyday")))
                next = DateTimeOffset.UtcNow + WidgetData.RefreshAfter(entry.Recipe, failures);
            lastSecond = -1;
            Tick();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or ExternalException)
        {
            if (classic != null) classic.Root.Visibility = Visibility.Collapsed;
            ShowError(classic != null ? "Unable to display CPU or RAM usage." : "Unable to display this widget. Check the source.");
            next = DateTimeOffset.UtcNow.AddMinutes(5);
        }
        finally { loading = false; }
    }
}
