using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using WidgetCore;
using Windows.UI.ViewManagement;

namespace WidgetHost;

public sealed partial class CopilotView
{
    private const int FadeIn = 160, FadeOut = 260;
    private readonly Dictionary<UIElement, Storyboard> fading = [];
    private readonly DispatcherTimer toast = new();
    // Until the widget restarts: folders to keep open, and sessions to keep in view after unhiding.
    private readonly HashSet<string> steady = [], returned = [];
    private HashSet<string> hidden;
    private HashSet<string>? before;

    internal event Action<string[]>? Hid;
    internal event Action? HeaderChanged;
    // Header button width to leave out of the window's drag area.
    internal double ExtraTools => Compact ? 0 : 34 + (HiddenButton.Visibility == Visibility.Visible ? HiddenButton.ActualWidth + 8 : 0);

    private void Fade(UIElement element, double to, int milliseconds, Action? done = null)
    {
        double from = element.Opacity;
        if (fading.Remove(element, out var previous)) previous.Stop();
        element.Opacity = from;
        if (!Moves)
        {
            element.Opacity = to;
            done?.Invoke();
            return;
        }
        var change = new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(milliseconds), EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        var motion = new Storyboard { Children = { change } };
        Storyboard.SetTarget(change, element);
        Storyboard.SetTargetProperty(change, "Opacity");
        motion.Completed += (_, _) =>
        {
            if (fading.GetValueOrDefault(element) != motion) return;
            fading.Remove(element);
            element.Opacity = to;
            motion.Stop();
            done?.Invoke();
        };
        fading[element] = motion;
        motion.Begin();
    }

    private void InitializeHiding()
    {
        toast.Tick += (_, _) => EndToast();
        Toast.PointerEntered += (_, _) => HoldToast();
        Toast.GotFocus += (_, _) => HoldToast();
        Toast.PointerExited += (_, _) => { if (Toast.Visibility == Visibility.Visible) toast.Start(); };
        Toast.LostFocus += (_, _) => { if (Toast.Visibility == Visibility.Visible) toast.Start(); };
        HiddenButton.SizeChanged += (_, _) => HeaderChanged?.Invoke();
        Body.SizeChanged += (_, e) => HiddenWord.Visibility = e.NewSize.Width < 370 ? Visibility.Collapsed : Visibility.Visible;
        HiddenIcon.Child = Icon("eye-off", "Chat", 15);
        Unloaded += (_, _) =>
        {
            toast.Stop();
            before = null;
            Toast.Visibility = Visibility.Collapsed;
        };
    }

    private void HoldToast()
    {
        // A screen reader focuses Undo only after pressing it, while the message is already leaving.
        if (UndoButton.Visibility == Visibility.Visible && before == null) return;
        toast.Stop();
        if (Toast.Visibility == Visibility.Visible) Fade(Toast, 1, FadeIn);
    }

    private void ShowToast(string message, HashSet<string>? undo = null)
    {
        before = undo;
        UndoButton.Visibility = undo != null ? Visibility.Visible : Visibility.Collapsed;
        ToastText.TextWrapping = undo != null ? TextWrapping.NoWrap : TextWrapping.Wrap;
        ToastText.Margin = new Thickness(0, undo != null ? 0 : 4, undo != null ? 0 : 8, undo != null ? 0 : 4);
        ToastText.Text = message;
        if (Toast.Visibility == Visibility.Collapsed) Toast.Opacity = 0;
        Toast.Visibility = Visibility.Visible;
        Fade(Toast, 1, FadeIn);
        toast.Stop();
        toast.Interval = TimeSpan.FromSeconds(Math.Max(5, new UISettings().MessageDuration));
        toast.Start();
    }

    private void EndToast()
    {
        toast.Stop();
        Fade(Toast, 0, FadeOut, () =>
        {
            before = null;
            Toast.Visibility = Visibility.Collapsed;
        });
    }

    private async void Hide(string key, string name)
    {
        CloseCard();
        if (hidden.Contains(key)) return;
        // Hiding the last busy session must not close its folder.
        if (FolderOf(key) is { } project) steady.Add(project);
        var going = report?.Without(new HashSet<string> { key }).Hidden.SelectMany(i => i.Sessions).Select(s => s.Id).Append(key).ToHashSet() ?? [];
        var rows = lines.Values.Select(l => l.Element).Where(e => e.Tag is string tag && going.Contains(tag)).ToArray();
        foreach (var row in rows) Fade(row, 0, FadeIn);
        if (Moves) await Task.Delay(FadeIn);
        if (hidden.Contains(key)) return;
        var undo = hidden;
        SetHidden([.. hidden, key]);
        ShowToast($"“{name}” is hidden", undo);
    }

    private void Unhide(HiddenItem item, string name)
    {
        var undo = hidden;
        var ids = item.Sessions.Select(s => s.Id).ToHashSet();
        if (item.Session is { } session)
        {
            returned.Add(session.Id);
            for (var above = Coordinator(session); above != null && folds.Remove(above.Id); above = Coordinator(above)) { }
        }
        string folder = item.Session == null ? item.Key : FolderOf(item.Session.Id) ?? "";
        steady.Add(folder);
        if (item.Session != null && folds.GetValueOrDefault(folder, true) == false) folds.Remove(folder);
        SetHidden([.. hidden.Where(h => h != item.Key)]);
        bool listed = report?.Only(filter, DateTimeOffset.UtcNow).Sessions.Any(s => ids.Contains(s.Id)) == true;
        ShowToast(listed ? $"“{name}” is back" : $"“{name}” is back, outside this filter", undo);
        UpdateLayout();
        lines.Values.FirstOrDefault(l => l.Element.Tag as string == (item.Session?.Id ?? item.Key))?.Element.StartBringIntoView(new() { VerticalAlignmentRatio = 0.4 });
    }

    private void UnhideAll()
    {
        var undo = hidden;
        SetHidden([]);
        ShowToast("Everything is back", undo);
    }

    private void UndoHiding(object sender, RoutedEventArgs args)
    {
        if (before is not { } previous) return;
        SetHidden(previous);
        before = null;
        EndToast();
    }

    private void SetHidden(HashSet<string> next)
    {
        hidden = next;
        Hid?.Invoke([.. hidden]);
        Show(DateTimeOffset.UtcNow);
    }

    private string? FolderOf(string id) => report?.Projects().FirstOrDefault(p => p.Rows.Any(r => r.Session.Id == id)).Project;

    private void ShowHidden(HiddenItem[] items)
    {
        bool some = items.Length > 0;
        HiddenCount.Text = $"{items.Length}";
        int waiting = items.Sum(i => i.Waiting);
        string alert = waiting == 0 ? "" : waiting == 1 ? "1 hidden session needs input" : $"{waiting} hidden sessions need input";
        AutomationProperties.SetName(HiddenButton, $"{items.Length} hidden. Show and unhide" + (waiting > 0 ? ". " + alert : ""));
        ToolTipService.SetToolTip(HiddenButton, waiting > 0 ? alert : "Show hidden items");
        if (some && HiddenButton.Visibility == Visibility.Collapsed)
        {
            HiddenButton.Opacity = 0;
            Fade(HiddenButton, 1, FadeOut);
        }
        HiddenButton.Visibility = some ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenHidden(object sender, RoutedEventArgs args)
    {
        CloseCard();
        var list = new StackPanel { Width = Math.Min(300, ActualWidth - 24) };
        var menu = new Flyout { Content = list, FlyoutPresenterStyle = (Style)Resources["Menu"] };
        void Fill()
        {
            list.Children.Clear();
            var items = report?.Without(hidden).Hidden ?? [];
            if (items.Length == 0) { menu.Hide(); return; }
            var heading = new Grid { Height = 32, Margin = new Thickness(0, 0, 0, 2) };
            var title = Text("Hidden", "Strong", new Thickness(11, 0, 0, 0));
            title.VerticalAlignment = VerticalAlignment.Center;
            heading.Children.Add(title);
            if (items.Length > 1)
            {
                var all = Restore("Unhide all", new Thickness(0, 0, 5, 0));
                all.HorizontalAlignment = HorizontalAlignment.Right;
                all.Click += (_, _) =>
                {
                    menu.Hide();
                    UnhideAll();
                };
                heading.Children.Add(all);
            }
            list.Children.Add(heading);
            foreach (var item in items.OrderByDescending(i => i.Waiting > 0)) list.Children.Add(HiddenRow(item, Fill));
        }
        Fill();
        Watch(menu);
        menu.ShowAt(HiddenButton);
    }

    private Button Restore(string label, Thickness margin) =>
        new() { Style = (Style)Resources["Fold"], Content = Text(label, "Quiet"), Margin = margin, VerticalAlignment = VerticalAlignment.Center };

    private Border HiddenRow(HiddenItem item, Action refill)
    {
        string name = item.Session?.Name ?? item.Key;
        int inside = item.Session == null ? item.Sessions.Length : item.Sessions.Length - 1;
        int unseen = item.Waiting - (item.Session?.NeedsInput == true ? 1 : 0);
        FrameworkElement label = Text(name, "Name");
        if (unseen > 0) label = Following(label, Text(CopilotReport.NeedInput(unseen), "Urgent"));
        else if (inside > 0) label = Following(label, Text($"{inside}", "Quiet"));

        var back = Restore("Unhide", new Thickness(0, -2, -6, -2));
        var icon = item.Session is { } status ? StatusIcon(status) : Icon(Symbol(item.Key, false), ColorOf(item.Key), 18);
        var row = new Border
        {
            Child = Columns(icon, label, back), Padding = new Thickness(11, 7, 11, 7), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
        };
        string about = item.Session is not { } session ? inside == 1 ? "Folder with 1 session" : $"Folder with {inside} sessions"
            : $"In {FolderOf(session.Id) ?? Chats}" + (inside == 0 ? "" : inside == 1 ? ", with 1 nested session" : $", with {inside} nested sessions");
        ToolTipService.SetToolTip(row, $"{name}\n{about}");
        AutomationProperties.SetName(back, $"Unhide {name}");
        AutomationProperties.SetHelpText(back, about + (item.Waiting == 0 ? "" : ". " + CopilotReport.NeedInput(item.Waiting)));
        back.Click += (_, _) =>
        {
            row.IsHitTestVisible = false;
            Unhide(item, name);
            Fade(row, 0, FadeIn, refill);
        };
        return row;
    }

    // Touch uses the menu instead, or a tap on the time would hide the row.
    private Grid OfferHiding(Button row, FrameworkElement covered, string key, string name)
    {
        var hide = new Button
        {
            Style = (Style)Resources["Fold"], Content = Icon("eye-off", "Icon", 16), Opacity = 0, IsHitTestVisible = false, IsTabStop = false,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0)
        };
        AutomationProperties.SetName(hide, "Hide " + name);
        ToolTipService.SetToolTip(hide, "Hide");
        hide.Click += (_, _) => Hide(key, name);
        // Beside the row, not inside it, so the two buttons don't compete for the pointer.
        var area = new Grid { Margin = row.Margin, Tag = row.Tag, Children = { row, hide } };
        row.Margin = new Thickness(0);
        void Point(bool on)
        {
            if (hide.IsHitTestVisible == on) return;
            hide.IsHitTestVisible = on;
            // They share one place, where a fade would show both.
            hide.Opacity = on ? 1 : 0;
            covered.Opacity = on ? 0 : 1;
        }
        area.PointerEntered += (_, e) => Point(e.Pointer.PointerDeviceType != PointerDeviceType.Touch);
        area.PointerExited += (_, _) => Point(false);
        return area;
    }

    private MenuFlyout HideMenu(string label, string key, string name)
    {
        var menu = new MenuFlyout { MenuFlyoutPresenterStyle = (Style)Resources["Items"] };
        var hide = new MenuFlyoutItem { Text = label };
        hide.Click += (_, _) => Hide(key, name);
        menu.Items.Add(hide);
        menu.Opening += (_, _) => CloseCard();
        Watch(menu);
        return menu;
    }

    private MenuFlyout SessionMenu(CopilotSession session, int nested)
    {
        var menu = HideMenu(nested == 0 ? "Hide" : nested == 1 ? "Hide with 1 nested session" : $"Hide with {nested} nested sessions", session.Id, session.Name);
        var open = new MenuFlyoutItem { Text = session.Action };
        open.Click += async (_, _) => await GoTo(session.Id);
        menu.Items.Insert(0, open);
        return menu;
    }
}
