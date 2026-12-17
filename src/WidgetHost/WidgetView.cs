using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WidgetCore;

namespace WidgetHost;

internal sealed class WidgetView : IDisposable
{
    public readonly StackPanel Root = new() { Padding = new Thickness(20, 12, 20, 16), Spacing = 8 };
    private readonly CancellationTokenSource lifetime = new();
    private readonly ChartHistory history = new();
    private readonly AdaptiveCardView card;
    private readonly MainWindow? library;
    private readonly TextBlock status = Ui.Label("Loading…");
    private Entry entry;
    private Snapshot? snapshot;
    private DateTimeOffset next = DateTimeOffset.MaxValue;
    private int lastSecond = -1;
    private string? lastStamp;
    private bool loading;
    private int failures;

    public WidgetView(Entry entry, MenuFlyout menu, MainWindow? library)
    {
        this.entry = entry;
        this.library = library;
        var recipe = entry.Recipe;
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new());
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var title = Ui.Label(recipe.Title, "Subtitle");
        title.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(title);
        var options = new Button { Content = new SymbolIcon(Symbol.More), Flyout = menu,
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"] };
        AutomationProperties.SetAutomationId(options, "Menu-" + recipe.Id);
        AutomationProperties.SetName(options, "Options for " + recipe.Title);
        Grid.SetColumn(options, 1);
        header.Children.Add(options);
        Root.Children.Add(header);
        if (entry.IsDemo || library == null)
            Root.Children.Add(Ui.Label(library == null ? "OFFLINE PREVIEW" : "SAMPLE DATA", "Caption"));
        Root.Children.Add(status);
        card = new AdaptiveCardView(library == null);
        card.Execute += Act;
        card.Error += ShowError;
        Root.Children.Add(card.Root);
        _ = Refresh();
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        card.Dispose();
    }

    private void ShowError(string message)
    {
        status.Text = message;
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

    public void Tick()
    {
        var now = DateTimeOffset.UtcNow;
        if (!loading && now >= next) _ = Refresh();
        if (snapshot == null) return;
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
                status.Text = "Locating in two seconds…";
                status.Visibility = Visibility.Visible;
                await Task.Delay(2000, lifetime.Token);
            }
            var result = await WidgetData.Load(entry, lifetime.Token, history, preview: library == null, locate: locate);
            if (lifetime.IsCancellationRequested) return;
            snapshot = result;
            failures = result.Error != null ? failures + 1 : 0;
            if (entry.Recipe.Plan is EverydayPlan.Mouse)
                next = locate ? DateTimeOffset.UtcNow.AddSeconds(8) : DateTimeOffset.MaxValue;
            else if (entry.ProtectedAddress != null || (library != null && (entry.IsDemo || entry.Recipe.Kind is "science" or "system" or "everyday")))
                next = DateTimeOffset.UtcNow + WidgetData.RefreshAfter(entry.Recipe, failures);
            lastSecond = -1;
            Tick();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or ExternalException)
        {
            ShowError("Unable to display this widget. Check the source.");
            next = DateTimeOffset.UtcNow.AddMinutes(5);
        }
        finally { loading = false; }
    }
}
