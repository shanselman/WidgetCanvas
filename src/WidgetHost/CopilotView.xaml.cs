using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WidgetCore;

namespace WidgetHost;

public sealed partial class CopilotView : UserControl
{
    private const int Fewest = 5;

    private readonly HashSet<string> whole = [];
    // Projects by name, sessions by ID.
    private readonly Dictionary<string, bool> folds;
    private readonly CopilotPlaces places = new();
    private readonly CopilotSidebar sidebar = new(CopilotPlaces.Home);
    private readonly Dictionary<string, Line> lines = [];
    private readonly Dictionary<string, string> colors;
    private readonly bool live;
    private DateTimeOffset nextRead;
    private readonly Dictionary<string, DateTimeOffset> looked = [];
    private readonly DateTimeOffset started = DateTimeOffset.UtcNow;
    private string? front;
    private CopilotReport? report;
    private string? shown;
    private Empty? empty;
    private bool reading;

    private sealed record Line(FrameworkElement Element, TextBlock? Age = null, Control? FocusTarget = null);
    private sealed record Empty(string Title, string Hint, string? Action = null, Action? Do = null);
    private sealed record Wanted(string Key, Func<Line> Build, string Age = "");

    internal event Action<Dictionary<string, string>>? Recolored;
    internal event Action<Dictionary<string, bool>>? Folded;

    internal CopilotView(string title, Button options, bool live, bool floating, Dictionary<string, string>? projectColors,
        CopilotFilter? sessionFilter, Dictionary<string, bool>? folds, string[]? hidden, bool compact, string? palette = null, bool? dark = null)
    {
        this.hidden = [.. hidden ?? []];
        this.folds = new(folds ?? []);
        this.live = live;
        colors = new(projectColors ?? []);
        filter = sessionFilter ?? new();
        InitializeComponent();
        (Compact, Palette, Dark) = (compact, palette, dark);
        SetTitle(title);
        options.Style = (Style)Resources["Tool"];
        options.Content = Icon("ellipsis");
        Grid.SetColumn(options, 4);
        Header.Children.Add(options);
        Body.SizeChanged += (_, e) => Legend.Visibility = e.NewSize.Width < 420 ? Visibility.Collapsed : Visibility.Visible;
        hover.Tick += (_, _) => Turn();
        ActualThemeChanged += (_, _) => Show(DateTimeOffset.UtcNow);
        InitializeHiding();
        if (floating)
        {
            Float();
            InitializeTheme();
        }
        ApplySize();
        if (!live) report = CopilotReport.Sample(DateTimeOffset.UtcNow);
        Tick(DateTimeOffset.UtcNow);
    }

    internal void SetTitle(string title) => Caption.Text = live || preview ? title : title + " (sample)";

    internal async void Tick(DateTimeOffset now)
    {
        Show(now);
        if (!live || reading) return;
        // Switching to a terminal can clear its blue dot or change which session it shows.
        if (report?.Sessions.Any(s => s.Terminal != null && (s.Unread || s.Behind != null)) == true && CopilotWindow.FrontTitle() is var facing && facing != front)
        {
            front = facing;
            nextRead = default;
        }
        reading = true;
        try
        {
            if (edges.Count > 0) Follow(await Task.Run(sidebar.Theme));
            bool due = now >= nextRead;
            if (due) nextRead = now.AddSeconds(5);
            report = await Task.Run(() =>
            {
                if (!places.Update(now) && !due) return report;
                return CopilotReport.Read(places.Sessions, now, sidebar.Current(), CopilotPlaces.AppClosed()).InTerminals(CopilotWindow.Look, looked, started, now);
            });
        }
        catch (Exception) { } // Keep the last report until the next look.
        finally { reading = false; }
        Show(DateTimeOffset.UtcNow);
    }

    private void Show(DateTimeOffset now)
    {
        RefreshCard();
        var key = $"{Compact}" + (report == null ? "" : string.Join('\n', report.Sessions.Select(s => Key(s) + s.Age(now) + s.Rested(now))) + $"{string.Join('|', whole)}/{string.Join('|', folds)}/{string.Join('|', hidden)}/{string.Join('|', colors)}/{string.Join('|', report.Colors)}/{string.Join('|', filter.Projects ?? [])}/{string.Join('|', filter.Sources ?? [])}/{filter.IdleDays}");
        key += $"{report?.Closed}{Theme}";
        if (key == shown) return;
        shown = key;

        FilterButton.Visibility = Visibility.Visible;
        IEnumerable<Wanted> wanted = [];
        Empty? instead = null;
        if (report == null) Say("Checking GitHub Copilot", "");
        else
        {
            var (rest, away) = report.Without(hidden);
            // A filter can separate a session from its coordinator and list it under a hidden folder.
            var part = rest.Only(filter, now).Without(hidden).Left;
            int elsewhere = rest.Urgent - part.Urgent;
            Summarize(part, elsewhere, away.SelectMany(i => i.Sessions).ToArray());
            ShowHidden(away);
            ShowLegend(part);
            ShowFilter(elsewhere);
            if (part.Sessions.Length == 0) instead = WhyEmpty(report.Only(filter, now).Sessions.Length > 0, away.Length > 0);
            wanted = Compact ? Brief(part, now) : Tree(part, now);
        }
        if (Compact)
        {
            if (instead != null) Say(instead.Title, "");
            instead = null;
        }
        ShowEmpty(instead);
        if (Compact) Status.Visibility = FilterButton.Visibility = FilterBar.Visibility = HiddenButton.Visibility = Visibility.Collapsed;
        Arrange(wanted.ToArray());
    }

    private void Say(string lead, string rest, bool urgent = false)
    {
        Lead.Text = lead;
        Lead.FontWeight = urgent ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        Lead.Foreground = urgent ? Themed("AttentionBrush") : Headline.Foreground;
        Rest.Text = rest.Length > 0 ? ", " + rest : "";
    }

    private void Summarize(CopilotReport current, int elsewhere, CopilotSession[] away)
    {
        bool closed = report?.Closed == true && CopilotPlaces.AppFile() != null;
        // "All quiet" must also hold for sessions that are filtered out, hidden or unknown.
        bool others = elsewhere > 0 || away.Any(s => s.NeedsInput || s.Failed), unsure = others || closed || current.Sessions.Concat(away).Any(s => s.Unknown);
        var counts = CopilotReport.Counts(current.Sessions);
        if (closed) counts.Add("app closed");
        bool urgent = current.Urgent > 0;
        if (!urgent && !current.Sessions.Any(s => s.Working || s.Done)) counts.Insert(0, others ? "Nothing else waiting" : unsure ? "Nothing waiting" : "All quiet");
        else if (!urgent && counts.Count == 1 && !unsure && !Compact) counts.Add("nothing needs input");
        if (Compact) counts = counts.Take(2).ToList();
        Say(counts[0], string.Join(", ", counts.Skip(1)), urgent);
    }

    private Empty WhyEmpty(bool allHidden, bool hiding)
    {
        if (allHidden) return new("Everything is hidden", "Unhide something to see it here again.", "Show hidden", () => OpenHidden(HiddenButton, new()));
        var sources = filter.Sources is { Length: > 0 } chosen ? chosen : ["app", "windows", "wsl"];
        bool filtered = hiding || report!.Sessions.Any(s => s.Source != "app" && sources.Contains(s.Source)), app = CopilotPlaces.AppFile() != null;
        if (!filtered && !sources.Contains("app"))
            return new($"{CopilotNames.Of(sources)} isn't running", "Sessions appear here when you start one.");
        if (!filtered && report!.Closed && app)
            return new($"{CopilotNames.App} isn't running", "Your sessions appear here when it's open.", OpenCopilot, StartApp);
        if (filter.Active) return new("No sessions match your filter", FilterText.Text + ".", "Clear filter", () => SetFilter(new()));
        return new("No sessions yet", $"Start one in the {CopilotNames.App} or {CopilotNames.Cli} and it appears here.", app ? OpenCopilot : null, StartApp);
    }

    private const string OpenCopilot = $"Open {CopilotNames.App}";

    private void ShowEmpty(Empty? next)
    {
        bool on = next != null;
        if (on && EmptyText.Text != next!.Title || on && EmptyPanel.Visibility == Visibility.Collapsed)
        {
            EmptyPanel.Opacity = 0;
            Fade(EmptyPanel, 1, FadeOut);
            EmptyButton.IsEnabled = true;
        }
        empty = next;
        EmptyPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Status.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (next == null) return;
        if (!filter.Active) FilterButton.Visibility = Visibility.Collapsed;
        if (next.Action == "Clear filter") FilterBar.Visibility = Visibility.Collapsed;
        EmptyText.Text = next.Title;
        EmptyHint.Text = next.Hint;
        EmptyButton.Content = next.Action;
        EmptyButton.Visibility = next.Action != null && live ? Visibility.Visible : Visibility.Collapsed;
        if (edges.Count > 0) FitToList();
    }

    private void ActOnEmpty(object sender, RoutedEventArgs args) => empty?.Do?.Invoke();

    private async void StartApp()
    {
        if (CopilotPlaces.AppFile() is not { } file) return;
        AllowSetForegroundWindow(AnyProcess);
        try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception)
        {
            ShowToast(NotOpened);
            return;
        }
        EmptyButton.IsEnabled = false;
        await Task.Delay(10_000);
        EmptyButton.IsEnabled = true;
    }

    private CopilotSession? Coordinator(CopilotSession session) =>
        session.Parent is { } id && id != session.Id ? report?.Sessions.FirstOrDefault(s => s.Id == id) : null;

    private IEnumerable<Wanted> Tree(CopilotReport current, DateTimeOffset now)
    {
        var projects = current.Projects().ToArray();
        foreach (var (project, rows) in projects)
        {
            bool usual = projects.Length == 1 || steady.Contains(project) || rows.Any(r => r.Session.Active || r.Session.Unread || r.Session.Source != "app");
            bool open = folds.GetValueOrDefault(project, usual);
            string summary = open ? "" : CopilotReport.Counts(rows.Select(r => r.Session).ToArray()).FirstOrDefault() ?? "";
            yield return new($"project {project} {open} {usual} {rows.Length} {summary} {ColorOf(project)}",
                () => ProjectRow(project, new(rows.Length, open, usual), summary, rows.Any(r => r.Session.NeedsInput || r.Session.Failed)));
            if (!open) continue;

            var focus = CopilotReport.Focus(rows, Fewest, returned);
            bool all = whole.Contains(project);
            var shown = (all ? rows : focus).Select(r => r.Session.Id).ToHashSet();
            int rest = 0, through = -1; // Rows up to "through" belong to a session someone expanded.
            for (int i = 0; i < rows.Length; i++)
            {
                var (session, depth) = rows[i];
                if (i > through && !shown.Contains(session.Id)) { rest++; continue; }
                var nested = rows.Skip(i + 1).TakeWhile(r => r.Depth > depth).Select(r => r.Session).ToArray();
                bool natural = nested.Length > 0 && (i + nested.Length <= through || nested.Any(n => shown.Contains(n.Id)));
                bool unfolded = nested.Length > 0 && folds.GetValueOrDefault(session.Id, natural);
                yield return Row(session, now, new(depth, new(nested.Length, unfolded, natural), unfolded ? 0 : nested.Count(n => n.NeedsInput)));
                if (unfolded && !natural) through = Math.Max(through, i + nested.Length);
                if (unfolded) continue;
                if (!folds.ContainsKey(session.Id)) rest += nested.Length;
                i += nested.Length;
            }
            if (all ? rows.Length > focus.Length : rest > 0) yield return new($"more {project} {rest} {all}", () => MoreRow(project, rest, all));
        }
    }

    // Reuse rows that still apply, so motion continues and only new ones fade in.
    private void Arrange(Wanted[] wanted)
    {
        var present = lines.Values.Select(l => l.Element.Tag as string).ToHashSet();
        bool first = lines.Count == 0;
        var keep = wanted.Select(w => w.Key).ToHashSet();
        foreach (var (key, line) in lines.Where(l => !keep.Contains(l.Key)).ToArray())
        {
            Rows.Children.Remove(line.Element);
            lines.Remove(key);
        }
        for (int i = 0; i < wanted.Length; i++)
        {
            if (!lines.TryGetValue(wanted[i].Key, out var line))
            {
                lines[wanted[i].Key] = line = wanted[i].Build();
                if (!first && line.Element.Tag is string tag && !present.Contains(tag)) Appear(line.Element);
            }
            if (line.Age != null)
            {
                if (line.Age.Text != wanted[i].Age) line.Age.Text = wanted[i].Age;
                line.Age.Visibility = wanted[i].Age.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            int at = Rows.Children.IndexOf(line.Element);
            if (at == i) continue;
            if (at >= 0) Rows.Children.RemoveAt(at);
            Rows.Children.Insert(i, line.Element);
        }
        Rows.Visibility = wanted.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Appear(FrameworkElement element)
    {
        if (!Moves) return;
        element.Opacity = 0;
        element.Loaded += Begin;
        void Begin(object sender, RoutedEventArgs args)
        {
            element.Loaded -= Begin;
            Fade(element, 1, FadeOut);
        }
    }

    private void Fold(string id, Branch branch, bool keyboard)
    {
        // Save only what differs from the default, so other rows keep following their sessions.
        if (branch.Open != branch.Usual) folds.Remove(id);
        else folds[id] = !branch.Open;
        turning = id;
        Remember();
        turning = null;
        if (keyboard && lines.Values.FirstOrDefault(l => l.Element.Tag as string == id) is { } line)
            (line.FocusTarget ?? line.Element as Control)?.Focus(FocusState.Keyboard);
    }

    private void FoldAll(bool open)
    {
        folds.Clear();
        foreach (var (project, _) in report?.Projects() ?? []) folds[project] = open;
        Remember();
    }

    private void Remember()
    {
        // Forget archived sessions, but not while the app is closed and none of its sessions are listed.
        if (report?.Closed == false) foreach (var id in folds.Keys.Where(k => Guid.TryParse(k, out _) && report?.Sessions.Any(s => s.Id == k) != true).ToArray()) folds.Remove(id);
        Folded?.Invoke(new(folds));
        Show(DateTimeOffset.UtcNow);
    }

    private static string Key(CopilotSession s) => $"{s.Id} {s.Source} {s.State} {s.Reason} {s.Unread} {s.Pull} {s.Name} {s.Project} {s.Parent} {s.Behind} {s.Schedules > 0} {s.Look}";
}
