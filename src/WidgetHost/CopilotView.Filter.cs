using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WidgetCore;

namespace WidgetHost;

public sealed partial class CopilotView
{
    private CopilotFilter filter;

    internal event Action<CopilotFilter>? Filtered;

    private void SetFilter(CopilotFilter next)
    {
        filter = next;
        Filtered?.Invoke(next);
        Show(DateTimeOffset.UtcNow);
    }

    private void ClearFilter(object sender, RoutedEventArgs args) => SetFilter(new());

    private void OpenFilter(object sender, RoutedEventArgs args)
    {
        if (report is not { } everything) return;
        var current = everything.Without(hidden).Left;
        var list = new StackPanel { Width = 270 };
        var refresh = new List<Action>();

        void Heading(string text)
        {
            if (list.Children.Count > 0) list.Children.Add(new Border { Style = (Style)Resources["Rule"] });
            var title = Text(text, "Strong", new Thickness(11, list.Children.Count == 0 ? 6 : 0, 0, 4));
            AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
            list.Children.Add(title);
        }
        void Choice(string label, string? icon, string color, Func<bool> chosen, Func<CopilotFilter> choose, bool several = true)
        {
            var tick = Icon("check", several ? "OnAccent" : "Icon", several ? 12 : 14);
            var check = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(4), Child = tick };
            FrameworkElement mark = icon == null ? new Border() : Icon(icon, color, 15);
            var name = Text(label, "Name");
            var button = new Button
            {
                Style = (Style)Resources["Row"], Margin = new Thickness(0), Padding = new Thickness(10, 6, 10, 6),
                Content = icon == null ? Pair(name, check) : Columns(mark, name, check)
            };
            ShowWhenCut(button, name);
            void Mark()
            {
                bool on = chosen();
                tick.Opacity = on ? 1 : 0;
                check.Style = several ? (Style)Resources[on ? "Checked" : "Unchecked"] : null;
                AutomationProperties.SetName(button, on ? label + ", selected" : label);
            }
            button.Click += (_, _) =>
            {
                SetFilter(choose());
                refresh.ForEach(update => update());
            };
            refresh.Add(Mark);
            Mark();
            list.Children.Add(button);
        }

        var projects = current.Sessions.Select(s => s.Project ?? Chats).Concat(filter.Projects ?? []).Distinct().ToArray();
        Heading("Project");
        Choice(projects.Contains(Shared) ? "Everything" : "All projects", "layers", "Icon", () => filter.Projects is not { Length: > 0 }, () => filter with { Projects = null });
        // A chosen project stays listed when it has no sessions, so it can be cleared.
        foreach (var project in projects.OrderBy(CopilotReport.Place).ThenBy(p => p, StringComparer.CurrentCultureIgnoreCase))
            Choice(project, Symbol(project, true), ColorOf(project), () => filter.Projects?.Contains(project) == true,
                () => filter with { Projects = CopilotFilter.Toggle(filter.Projects, project) });

        var sources = current.Sessions.Select(s => s.Source).Concat(filter.Sources ?? []).Distinct().ToArray();
        if (sources.Length > 1)
        {
            Heading("Runs in");
            Choice("Anywhere", null, "", () => filter.Sources is not { Length: > 0 }, () => filter with { Sources = null });
            foreach (var source in sources.Order())
                Choice(CopilotNames.Of(source), null, "", () => filter.Sources?.Contains(source) == true,
                    () => filter with { Sources = CopilotFilter.Toggle(filter.Sources, source) });
        }

        Heading("Idle sessions");
        foreach (var (days, label) in new[] { (CopilotFilter.AnyTime, "Any time"), (7, "Past week"), (3, "Past 3 days"), (1, "Past day"), (0, "None") })
            Choice(label, null, "Icon", () => filter.IdleDays == days, () => filter with { IdleDays = days }, several: false);

        Heading("Folders");
        foreach (var (label, open) in new[] { ("Expand all", true), ("Collapse all", false) })
        {
            var button = new Button { Style = (Style)Resources["Row"], Margin = new Thickness(0), Padding = new Thickness(10, 6, 10, 6), Content = Text(label, "Name") };
            button.Click += (_, _) => FoldAll(open);
            list.Children.Add(button);
        }

        var menu = new Flyout { Content = list, FlyoutPresenterStyle = (Style)Resources["Menu"] };
        Watch(menu);
        menu.ShowAt(FilterButton);
    }

    private static Grid Pair(FrameworkElement left, FrameworkElement right)
    {
        var pair = new Grid();
        pair.ColumnDefinitions.Add(new());
        pair.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(right, 1);
        pair.Children.Add(left);
        pair.Children.Add(right);
        return pair;
    }

    private void ShowFilter(int elsewhere)
    {
        FilterButton.Content = Icon("list-filter", filter.Active ? "Blue" : "Icon");
        string idle = filter.IdleDays switch { 0 => "no idle sessions", 1 => "idle from the past day", 3 => "idle from the past 3 days", 7 => "idle from the past week", _ => "" };
        string label = string.Join(", ", (filter.Projects ?? []).Append(CopilotNames.Of(filter.Sources ?? [])).Append(idle).Where(s => s.Length > 0));
        FilterText.Text = "Showing " + label;
        FilterBar.Visibility = filter.Active ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(FilterButton, filter.Active ? $"Filter, showing {label}" : "Filter");
        ToolTipService.SetToolTip(FilterButton, "Filter");
        ElsewhereText.Text = elsewhere == 1 ? "1 more needs you outside this filter" : $"{elsewhere} more need you outside this filter";
        Elsewhere.Visibility = elsewhere > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(Elsewhere, ElsewhereText.Text + ". Show all sessions");
    }
}
