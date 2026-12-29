using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using WidgetCore;
using Windows.UI.ViewManagement;

namespace WidgetHost;

public sealed partial class CopilotView
{
    // Remote Desktop turns animations off to save bandwidth, not by choice.
    private static bool Moves => new UISettings().AnimationsEnabled || GetSystemMetrics(RemoteSession) != 0;
    private const int RemoteSession = 0x1000;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    // Usual is the state without a saved choice.
    private sealed record Branch(int Count, bool Open, bool Usual);

    private sealed record Spot(int Depth, Branch Nested, int Waiting);

    private Wanted Row(CopilotSession session, DateTimeOffset now, Spot spot) =>
        new($"{Key(session)} {spot} {Coordinator(session)?.Name}", () => SessionRow(session, spot), session.Active ? session.Age(now, brief: true) : session.Rested(now));

    private Viewbox PullIcon(PullRequest pull, double size) => pull.State switch
    {
        "merged" => Icon("git-merge", "Merged", size),
        "open" => Icon("git-pull-request", "Open", size),
        "closed" => Icon("git-pull-request-closed", "Closed", size),
        "draft" => Icon("git-pull-request-draft", "Chat", size),
        _ => Icon("git-pull-request", "Chat", size)
    };

    private string ColorOf(string? project) => project is null or Chats or Shared ? "Chat" : colors.TryGetValue(project, out var color) && Resources.ContainsKey(color) ? color : AppColor(project);

    // The app shows no icon beside the word Projects, only beside each project.
    private static string Symbol(string? project, bool open) => project switch { null or Chats => "message-circle", Shared => "none", _ => open ? "folder-open" : "folder" };

    private static string PlaceOf(CopilotSession session) => session.Project switch { null => "Chat", Shared => "Project", var folder => folder };

    private static bool HasIcon(CopilotSession session) => session.Look is { } look && ProjectIcons.Value.ContainsKey(look.Icon);

    private Viewbox PlaceIcon(CopilotSession session, double size) => session.Look is { } look && HasIcon(session)
        ? Icon(look.Icon, Tint(session), size) : Icon(Symbol(session.Project, true), ColorOf(session.Project), size);

    private string Tint(CopilotSession session) => session.Look is { } look && Resources.ContainsKey(look.Color) ? look.Color : "Icon";

    private string AppColor(string project) => report?.Colors.TryGetValue(project, out var color) == true && Resources.ContainsKey(color) ? color : "Icon";

    private Border Badge(string label) => new()
    {
        Style = (Style)Resources["Tag"], Child = new TextBlock { Text = label, Style = (Style)Resources["TagText"] }
    };

    private void ShowLegend(CopilotReport current)
    {
        Legend.Children.Clear();
        var active = current.Sessions.Where(s => s.Active).GroupBy(s => s.Tag).OrderBy(g => g.Key).ToArray();
        if (active.Length < 2) return;
        foreach (var source in active)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            item.Children.Add(Badge(source.Key));
            item.Children.Add(Text($"{source.Count()}", "Quiet"));
            string label = $"{source.Count()} active in {(source.Key == "App" ? CopilotNames.App : CopilotNames.Cli)}";
            AutomationProperties.SetName(item.Children[1], label);
            ToolTipService.SetToolTip(item, label);
            Legend.Children.Add(item);
        }
    }

    private FrameworkElement StatusIcon(CopilotSession session) => session.NeedsInput ? Icon("message-circle-question-mark", "UrgentIcon", 18) : session.Failed ? Icon("circle-alert", "UrgentIcon", 18)
            : session.Working ? WorkingDots(Tint(session)) : HasIcon(session) && !session.Unknown ? ProjectStatus(session) : new Ellipse { Style = (Style)Resources[session.Unread ? "UnreadDot" : session.Unknown ? "UnknownDot" : "IdleDot"] };

    private FrameworkElement ProjectStatus(CopilotSession session)
    {
        var icon = PlaceIcon(session, 18);
        return !session.Unread ? icon : new Grid
        {
            Children = { icon, new Ellipse { Style = (Style)Resources["UnreadDot"], HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -2, -2) } }
        };
    }

    private Line SessionRow(CopilotSession session, Spot spot)
    {
        var icon = StatusIcon(session);
        var age = Text("", "Quiet");
        FrameworkElement side, covered;
        if (spot.Waiting > 0) covered = side = Text(CopilotReport.NeedInput(spot.Waiting), "Urgent");
        else
        {
            var last = new Grid
            {
                MinWidth = 48, Children = { session.Pull is { } request ? AtEdge(PullIcon(request, 16)) : session.Schedules > 0 && !session.Active ? AtEdge(Icon("timer", "Chat", 16)) : age }
            };
            age.HorizontalAlignment = HorizontalAlignment.Right;
            age.VerticalAlignment = VerticalAlignment.Center;
            side = Compact ? last : new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Badge(session.Tag), last } };
            covered = last;
        }
        Button? fold = null;
        if (spot.Nested.Count > 0)
        {
            fold = new() { Style = (Style)Resources["Fold"], Width = 24, Padding = new Thickness(0), Margin = new Thickness(-3), Content = Arrow(spot.Nested, session.Id) };
            string count = spot.Nested.Count == 1 ? "1 nested session" : $"{spot.Nested.Count} nested sessions";
            AutomationProperties.SetName(fold, $"{(spot.Nested.Open ? "Collapse" : "Expand")} {count} of {session.Name}");
            fold.Click += (_, _) => Fold(session.Id, spot.Nested, fold.FocusState == FocusState.Keyboard);
        }
        var row = Columns(fold == null ? icon : new Grid { Children = { icon, fold } }, Named(Text(session.Name, "Name"), spot.Nested), side);
        var margin = new Thickness(-12 + 24 * Math.Min(spot.Depth, 3), 0, -12, 0);
        if (!live)
        {
            var plain = new Border
            {
                Child = row, Padding = new Thickness(13, 9, 13, 9), Margin = margin, CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
            };
            plain.PointerEntered += (_, _) => plain.Background = Themed("SubtleButtonBackgroundPointerOver");
            plain.PointerExited += (_, _) => plain.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            Explain(plain, session);
            if (fold != null) OfferFolding(plain, icon, fold, session.Id);
            return new(plain, age);
        }
        var button = new Button { Content = row, Style = (Style)Resources["Row"], Margin = margin, Tag = session.Id };
        AutomationProperties.SetName(button, string.Join(", ", new[] { session.Name, PlaceOf(session), session.Attention ?? session.Status, session.Environment,
            session.Pull is { } pull ? "pull request " + pull.Label : null, session.Schedules > 0 ? "scheduled" : null, Coordinator(session) is { } above ? "started by " + above.Name : null,
            spot.Waiting > 0 ? $"{spot.Waiting} nested need input" : null }.OfType<string>()));
        AutomationProperties.SetHelpText(button, session.Hint ?? session.Action);
        FrameworkElement target = Compact ? button : OfferHiding(button, covered, session.Id, session.Name);
        Explain(target, session);
        if (fold != null) OfferFolding(target, icon, fold, session.Id);
        if (!Compact) target.ContextFlyout = SessionMenu(session, spot.Nested.Count);
        button.Click += async (_, _) =>
        {
            CloseCard();
            await GoTo(session.Id);
        };
        return new(target, age, button);
    }

    // Rows are rebuilt under the pointer, so remember the hovered one and the one that is turning.
    private string? pointed, turning;

    private FrameworkElement Named(TextBlock name, Branch branch) =>
        branch.Count == 0 || branch.Open ? name : Following(name, Text($"{branch.Count}", "Quiet"));

    private static void ShowWhenCut(FrameworkElement row, TextBlock name, string? hint = null)
    {
        ToolTipService.SetToolTip(row, hint);
        name.IsTextTrimmedChanged += (_, _) => ToolTipService.SetToolTip(row, !name.IsTextTrimmed ? hint : hint == null ? name.Text : $"{name.Text}\n{hint}");
    }

    private Viewbox Arrow(Branch branch, string id)
    {
        var arrow = Icon("chevron-right", "Chat", 18);
        double angle = branch.Open ? 90 : 0;
        var turn = new RotateTransform { Angle = angle };
        arrow.RenderTransform = turn;
        arrow.RenderTransformOrigin = new(0.5, 0.5);
        if (turning == id && Moves)
        {
            var change = new DoubleAnimation
            {
                From = 90 - angle, To = angle, Duration = TimeSpan.FromMilliseconds(FadeIn), EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(change, turn);
            Storyboard.SetTargetProperty(change, "Angle");
            var motion = new Storyboard { Children = { change } };
            arrow.Loaded += (_, _) => motion.Begin();
        }
        return arrow;
    }

    private void OfferFolding(FrameworkElement row, UIElement icon, UIElement arrow, string id, bool always = false)
    {
        bool over = pointed == id, focused = false;
        arrow.Opacity = over || always ? 1 : 0;
        icon.Opacity = over ? 0 : 1;
        void Update()
        {
            arrow.Opacity = over || focused || always ? 1 : 0;
            icon.Opacity = over || focused ? 0 : 1;
        }
        row.PointerEntered += (_, _) => { pointed = id; over = true; Update(); };
        row.PointerExited += (_, _) => { if (pointed == id) pointed = null; over = false; Update(); };
        row.GotFocus += (_, e) => { focused = e.OriginalSource is Control { FocusState: FocusState.Keyboard }; Update(); };
        row.LostFocus += (_, _) => { focused = false; Update(); };
    }

    private static Grid Following(FrameworkElement text, FrameworkElement item)
    {
        var pair = new Grid { ColumnSpacing = 6, HorizontalAlignment = HorizontalAlignment.Left };
        pair.ColumnDefinitions.Add(new());
        pair.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        item.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(item, 1);
        pair.Children.Add(text);
        pair.Children.Add(item);
        return pair;
    }

    private async Task GoTo(string id)
    {
        if (report?.Sessions.FirstOrDefault(s => s.Id == id) is not { } session) return;
        if (session.Source == "app")
        {
            AllowSetForegroundWindow(AnyProcess);
            bool opened = await Windows.System.Launcher.LaunchUriAsync(new Uri($"ghapp://sessions/{id}"));
            if (!opened) ShowToast(NotOpened);
            // The link opens the session, but a minimized or covered app can stay where it is.
            int process = session.Process != 0 ? session.Process : report.Sessions.FirstOrDefault(s => s.Source == "app" && s.Process != 0)?.Process ?? 0;
            if (opened && process != 0) await Task.Run(() => CopilotWindow.ShowOwner(process));
        }
        else if (!await Task.Run(() => CopilotWindow.Show(session.Process, session.Name)))
            ShowToast($"Couldn't find the terminal for “{session.Name}”");
        else if (session.Behind != null)
            ShowToast(session.Hint!);
    }

    private const string NotOpened = $"Couldn't open the {CopilotNames.App}";
    private const int AnyProcess = -1;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int process);

    private Line MoreRow(string project, int count, bool all)
    {
        var button = new Button
        {
            Style = (Style)Resources["Row"], Padding = new Thickness(TextStart + 11, 7, 12, 7), Content = Text(all ? "Show fewer" : $"Show {count} more", "Quiet"),
            HorizontalContentAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetName(button, all ? $"Show fewer in {project}" : $"Show {count} more in {project}");
        button.Click += (_, _) =>
        {
            if (!whole.Remove(project)) whole.Add(project);
            Show(DateTimeOffset.UtcNow);
        };
        return new(button);
    }

    private Line ProjectRow(string project, Branch branch, string summary, bool urgent)
    {
        var (name, side) = (Text(project, "Name"), Text(summary, urgent ? "Urgent" : "Quiet"));
        var icon = Icon(Symbol(project, branch.Open), ColorOf(project), 18);
        var arrow = Arrow(branch, project);
        var button = new Button
        {
            Style = (Style)Resources["Row"], Tag = project,
            Content = Columns(new Grid { Children = { icon, arrow } }, Named(name, branch), side)
        };
        AutomationProperties.SetName(button, $"{project}, {(summary.Length > 0 ? summary + ", " : "")}{(branch.Open ? "expanded" : $"{branch.Count} collapsed")}");
        button.Click += (_, _) => Fold(project, branch, button.FocusState == FocusState.Keyboard);
        FrameworkElement target = live ? OfferHiding(button, side, project, project) : button;
        OfferFolding(target, icon, arrow, project, always: project == Shared);
        if (project is not (Chats or Shared))
        {
            target.ContextFlyout = ColorPicker(project);
            ShowWhenCut(button, name, "Right-click to color or hide this folder");
        }
        else if (live) target.ContextFlyout = HideMenu("Hide", project, project);
        return new(target, FocusTarget: button);
    }

    private const string Chats = CopilotReport.Chats, Shared = CopilotReport.Shared;

    private Flyout ColorPicker(string project)
    {
        var tiles = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
        for (int i = 0; i < 4; i++) tiles.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        for (int i = 0; i < 2; i++) tiles.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var choices = new StackPanel { Children = { tiles } };
        var flyout = new Flyout { Content = choices, FlyoutPresenterStyle = (Style)Resources["Menu"] };
        Watch(flyout);
        if (live)
        {
            var hide = new Button
            {
                Style = (Style)Resources["Row"], Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(9, 6, 9, 6), Content = Text("Hide folder", "Name"),
                HorizontalContentAlignment = HorizontalAlignment.Left
            };
            hide.Click += (_, _) =>
            {
                flyout.Hide();
                Hide(project, project);
            };
            choices.Children.Add(hide);
        }
        foreach (var color in new[] { "Icon", "Blue", "Green", "Yellow", "Orange", "Red", "Pink", "Purple" })
        {
            string label = color == "Icon" ? $"Same as the {CopilotNames.App}" : color;
            var tile = new Button { Style = (Style)Resources["Tool"], Width = 36, Height = 36, Content = Icon("folder-open", color == "Icon" ? AppColor(project) : color, 18) };
            AutomationProperties.SetName(tile, $"{label} for {project}");
            ToolTipService.SetToolTip(tile, label);
            tile.Click += (_, _) =>
            {
                flyout.Hide();
                if (color == "Icon") colors.Remove(project);
                else colors[project] = color;
                Recolored?.Invoke(new(colors));
                Show(DateTimeOffset.UtcNow);
            };
            Grid.SetColumn(tile, tiles.Children.Count % 4);
            Grid.SetRow(tile, tiles.Children.Count / 4);
            tiles.Children.Add(tile);
        }
        return flyout;
    }

    private StackPanel Details(CopilotSession session, DateTimeOffset now)
    {
        var facts = session.Facts ?? new();
        var card = new StackPanel();
        var title = Text(session.Name, "Strong");
        title.TextWrapping = TextWrapping.Wrap;
        card.Children.Add(title);
        var icon = PlaceIcon(session, SmallIcon);
        icon.VerticalAlignment = VerticalAlignment.Center;
        var place = Text(PlaceOf(session), "Quiet");
        Grid.SetColumn(place, 1);
        var folder = new Grid { ColumnSpacing = IconGap, Margin = new Thickness(0, 4, 0, 0), Children = { icon, place } };
        folder.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        folder.ColumnDefinitions.Add(new());
        card.Children.Add(folder);
        var table = new Grid { ColumnSpacing = 20, RowSpacing = 7, Margin = new Thickness(0, 14, 0, 0) };
        table.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new());
        foreach (var (label, value) in new (string, string?)[]
        {
            ("Status", session.Summary(now)), ("Running", session.Running), ("Scheduled", session.Scheduled(now)), ("Workers", report?.Workers(session.Id)),
            ("Started by", Coordinator(session)?.Name), ("Pull request", session.Pull?.Label), ("Runs in", session.Environment)
        }.Concat(facts.Rows.Select(r => (r.Label, (string?)r.Value))).Append(("Context used", facts.Used)))
        {
            if (string.IsNullOrEmpty(value)) continue;
            int line = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var (left, right) = (Text(label, "Quiet"), Text(value, "Fact"));
            Grid.SetRow(left, line);
            Grid.SetRow(right, line);
            Grid.SetColumn(right, 1);
            table.Children.Add(left);
            table.Children.Add(right);
        }
        card.Children.Add(table);
        card.Children.Add(Meter(facts.ContextPercent ?? 0));
        if (session.Hint is { } hint)
        {
            var help = Text(hint, "Quiet", new Thickness(0, 14, 0, 0));
            help.TextWrapping = TextWrapping.Wrap;
            card.Children.Add(help);
        }
        return card;
    }

    // Where names begin: a row's 1px border and icon column, less its negative margin.
    private const double SmallIcon = 14, IconGap = 7, TextStart = 31;

    // Lucide icons fill their square by different amounts. Measure the drawing so the visible gaps match.
    private static (double Left, double Right) Blank(Viewbox icon)
    {
        var drawn = ((Microsoft.UI.Xaml.Shapes.Path)((Grid)icon.Child).Children[0]).Data.Bounds;
        const double halfStroke = 1;
        return ((drawn.Left - halfStroke) * icon.Width / 24, (24 - drawn.Right - halfStroke) * icon.Width / 24);
    }

    private static Viewbox AtEdge(Viewbox icon)
    {
        icon.HorizontalAlignment = HorizontalAlignment.Right;
        icon.Margin = new Thickness(0, 0, -Blank(icon).Right, 0);
        return icon;
    }

    private static Grid Columns(FrameworkElement icon, FrameworkElement name, FrameworkElement side)
    {
        var row = new Grid { ColumnSpacing = 12 };
        foreach (var width in new[] { new GridLength(18), new(1, GridUnitType.Star), GridLength.Auto })
            row.ColumnDefinitions.Add(new() { Width = width });
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.Margin = new Thickness(0, 2, 0, 0);
        side.HorizontalAlignment = HorizontalAlignment.Right;
        foreach (var (item, column) in new[] { (icon, 0), (name, 1), (side, 2) })
        {
            item.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(item, column);
            row.Children.Add(item);
        }
        return row;
    }

    private TextBlock Text(string text, string style, Thickness margin = default) =>
        new() { Text = text, Style = (Style)Resources[style], Margin = margin };

    // Lucide icons. See THIRD-PARTY-NOTICES.txt.
    private static readonly Dictionary<string, string> Lucide = new()
    {
        ["folder"] = "M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.9a2 2 0 0 1-1.69-.9L9.6 3.9A2 2 0 0 0 7.93 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2Z",
        ["folder-open"] = "M6 14 l1.5-2.9A2 2 0 0 1 9.24 10H20a2 2 0 0 1 1.94 2.5l-1.54 6a2 2 0 0 1-1.95 1.5H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h3.9a2 2 0 0 1 1.69.9l.81 1.2a2 2 0 0 0 1.67.9H18a2 2 0 0 1 2 2v2",
        ["none"] = "M0 0", ["list-filter"] = "M2 5h20 M6 12h12 M9 19h6", ["check"] = "M20 6L9 17l-5-5",
        ["layers"] = "M12.83 2.18a2 2 0 0 0-1.66 0L2.6 6.08a1 1 0 0 0 0 1.83l8.58 3.91a2 2 0 0 0 1.66 0l8.58-3.9a1 1 0 0 0 0-1.83z M2 12a1 1 0 0 0 .58.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58-3.9A1 1 0 0 0 22 12 M2 17a1 1 0 0 0 .58.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58-3.9A1 1 0 0 0 22 17",
        ["git-merge"] = "M15 18a3 3 0 1 0 6 0a3 3 0 1 0-6 0 M3 6a3 3 0 1 0 6 0a3 3 0 1 0-6 0 M6 21V9a9 9 0 0 0 9 9",
        ["git-pull-request"] = "M15 18a3 3 0 1 0 6 0a3 3 0 1 0-6 0 M3 6a3 3 0 1 0 6 0a3 3 0 1 0-6 0 M13 6h3a2 2 0 0 1 2 2v7 M6 9v12",
        ["git-pull-request-draft"] = "M15 18a3 3 0 1 0 6 0a3 3 0 1 0-6 0 M3 6a3 3 0 1 0 6 0a3 3 0 1 0-6 0 M18 6V5 M18 11v-1 M6 9v12",
        ["git-pull-request-closed"] = "M3 6a3 3 0 1 0 6 0a3 3 0 1 0-6 0 M6 9v12 M15.5 3.5l5 5 M15.5 8.5l5-5 M18 11.62V15 M15 18a3 3 0 1 0 6 0a3 3 0 1 0-6 0",
        ["message-circle"] = "M2.992 16.342a2 2 0 0 1 .094 1.167l-1.065 3.29a1 1 0 0 0 1.236 1.168l3.413-.998a2 2 0 0 1 1.099.092 10 10 0 1 0-4.777-4.719",
        ["eye-off"] = "M10.733 5.076a10.744 10.744 0 0 1 11.205 6.575 1 1 0 0 1 0 .696 10.8 10.8 0 0 1-1.444 2.49 M14.084 14.158a3 3 0 0 1-4.242-4.242 M17.479 17.499a10.75 10.75 0 0 1-15.417-5.151 1 1 0 0 1 0-.696 10.75 10.75 0 0 1 4.446-5.143 M2 2l20 20",
        ["timer"] = "M10 2h4 M12 14l3-3 M4 14a8 8 0 1 0 16 0a8 8 0 1 0-16 0",
        ["chevron-right"] = "M9 18l6-6-6-6",
        ["minimize-2"] = "M14 10l7-7 M20 10h-6V4 M3 21l7-7 M4 14h6v6", ["maximize-2"] = "M15 3h6v6 M21 3l-7 7 M3 21l7-7 M9 21H3v-6",
        ["arrow-up-right"] = "M7 7h10v10 M7 17L17 7",
        ["message-circle-question-mark"] = "M2.992 16.342a2 2 0 0 1 .094 1.167l-1.065 3.29a1 1 0 0 0 1.236 1.168l3.413-.998a2 2 0 0 1 1.099.092 10 10 0 1 0-4.777-4.719 M9 9.5a3 2.5 0 0 1 6 0c0 2-2 2-3 3.5 M12 17h.01",
        ["circle-alert"] = "M2 12a10 10 0 1 0 20 0a10 10 0 1 0-20 0 M12 8v4 M12 16h.01",
        ["ellipsis"] = "M11 12a1 1 0 1 0 2 0a1 1 0 1 0-2 0 M18 12a1 1 0 1 0 2 0a1 1 0 1 0-2 0 M4 12a1 1 0 1 0 2 0a1 1 0 1 0-2 0"
    };

    // Every icon the app offers for a project, by the name it saves.
    private static readonly Lazy<Dictionary<string, string>> ProjectIcons = new(() =>
    {
        using var file = new StreamReader(typeof(CopilotView).Assembly.GetManifestResourceStream("Copilot.ProjectIcons")!);
        return file.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line => line.Split(' ', 2)).ToDictionary(icon => icon[0], icon => icon[1]);
    });

    private static Geometry Drawing(string path) => (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), path);

    private Viewbox Icon(string name, string style = "Icon", double size = 16) => new()
    {
        Width = size, Height = size,
        Child = new Grid
        {
            Width = 24, Height = 24,
            Children =
            {
                new Microsoft.UI.Xaml.Shapes.Path
                {
                    Style = (Style)Resources[style],
                    Data = Drawing(Lucide.TryGetValue(name, out var path) ? path : ProjectIcons.Value[name])
                }
            }
        }
    };

    // Copilot's activity mark: two columns of dots that fill and empty from the bottom, left first.
    private Grid WorkingDots(string color)
    {
        var dots = new Grid { Width = 6.6, Height = 11.3 };
        var motion = Moves && !preview ? new Storyboard() : null;
        for (int i = 0; i < 8; i++)
        {
            int column = i / 4, row = i % 4, start = 130 * (3 - row) + 130 * column;
            bool still = column == 0 ? row > 0 : row > 1;
            var dot = new Microsoft.UI.Xaml.Shapes.Path
            {
                Style = (Style)Resources[color], StrokeThickness = 2.2, Data = Drawing("M1.1 1.1h.001"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(4.4 * column, 3 * row, 0, 0), Opacity = still ? 1 : 0
            };
            dots.Children.Add(dot);
            if (motion == null) continue;
            var fade = new DoubleAnimationUsingKeyFrames
            {
                BeginTime = TimeSpan.FromMilliseconds(start), Duration = TimeSpan.FromMilliseconds(1200), RepeatBehavior = RepeatBehavior.Forever
            };
            foreach (var (at, opacity) in new[] { (0, 0), (110, 1), (750, 1), (860, 0), (1200, 0) })
                fade.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(at), Value = opacity });
            Storyboard.SetTarget(fade, dot);
            Storyboard.SetTargetProperty(fade, "Opacity");
            motion.Children.Add(fade);
        }
        if (motion != null)
        {
            dots.Loaded += (_, _) =>
            {
                motion.Begin();
                // Skip the first round, where some dots still wait for their turn.
                motion.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(1200));
            };
            // A row that is put back reports leaving after it has returned.
            dots.Unloaded += (_, _) => { if (!dots.IsLoaded) motion.Stop(); };
        }
        return dots;
    }
}
