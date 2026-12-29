using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WidgetCore;
using Windows.Graphics;
using WinRT;

namespace WidgetHost;

internal sealed partial class DesktopWindow : Window
{
    private readonly MainWindow? library;
    private readonly StackPanel stack = new() { Spacing = 8 };
    private readonly List<WidgetView> views = [];
    private readonly OverlappedPresenter presenter;
    private Group group;
    private string? signature;
    private string? menuTargets;
    private bool dismissing;
    private DateTime? saveAt;
    private RectInt32 expected;

    internal bool Frameless { get; }
    internal static bool IsStandaloneClassic(Group group, Shelf shelf) =>
        group.Items is [var id] && shelf.Find(id).Recipe.Kind == "classic";

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
    internal static double Scale(Window window) => GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window)) / 96d;

    public DesktopWindow(MainWindow? library, Group group, Shelf shelf)
    {
        this.library = library;
        this.group = group;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.IsMaximizable = false;
        Frameless = IsStandaloneClassic(group, shelf);
        Floating = IsStandaloneCopilot(group, shelf);
        if (Frameless || Floating) presenter.IsResizable = false;
        presenter.SetBorderAndTitleBar(!Frameless && !Floating, false);
        if (Frameless)
        {
            InitializeClassic();
            if (library == null)
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                timer.Tick += (_, _) => Tick();
                Closed += (_, _) => timer.Stop();
                timer.Start();
            }
        }
        else if (Floating) InitializeFloating();
        else
        {
            Content = new ScrollViewer { Content = stack };
            ApplyGlass();
            stack.SizeChanged += (_, _) => DragRegion();
        }
        AppWindow.Changed += (_, e) =>
        {
            if (dismissing || (!e.DidPositionChange && !e.DidSizeChange) || presenter.State == OverlappedPresenterState.Minimized) return;
            if (this.group.Locked && expected.Width > 0 && !AtExpectedBounds()) AppWindow.MoveAndResize(expected);
            else if (!AtExpectedBounds())
            {
                nook = null;
                perch = null;
                saveAt = DateTime.UtcNow.AddMilliseconds(350);
            }
            DragRegion();
        };
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated && this.group.Mode == "behind" && !dismissing)
                AppWindow.MoveInZOrderAtBottom();
        };
        AppWindow.Closing += (_, e) =>
        {
            if (dismissing || library == null) return;
            e.Cancel = true;
            DispatcherQueue.TryEnqueue(() => library.Change(s => s.Groups.RemoveAll(g => g.Key == this.group.Key)));
        };
        Closed += (_, _) => Clear();
        Apply(group, shelf);
    }

    private void ApplyGlass()
    {
        if (!DesktopAcrylicController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop();
            return;
        }

        // Floating widgets spend most of their time unfocused, especially behind apps.
        var configuration = new SystemBackdropConfiguration { IsInputActive = true };
        var glass = new DesktopAcrylicController();
        if (!glass.AddSystemBackdropTarget(this.As<ICompositionSupportsSystemBackdrop>()))
        {
            glass.Dispose();
            SystemBackdrop = new MicaBackdrop();
            return;
        }

        void UpdateTint()
        {
            bool dark = stack.ActualTheme == ElementTheme.Dark;
            configuration.Theme = dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;
            var tint = dark ? Microsoft.UI.ColorHelper.FromArgb(255, 30, 33, 39)
                            : Microsoft.UI.ColorHelper.FromArgb(255, 246, 248, 252);
            glass.TintColor = glass.FallbackColor = tint;
            glass.TintOpacity = dark ? 0.68f : 0.74f;
            glass.LuminosityOpacity = 0.80f;
        }

        UpdateTint();
        glass.SetSystemBackdropConfiguration(configuration);
        stack.ActualThemeChanged += ThemeChanged;
        void ThemeChanged(FrameworkElement sender, object args) => UpdateTint();
        Closed += (_, _) =>
        {
            stack.ActualThemeChanged -= ThemeChanged;
            glass.Dispose();
        };
    }

    private bool AtExpectedBounds() => AppWindow.Position.X == expected.X && AppWindow.Position.Y == expected.Y &&
        AppWindow.Size.Width == expected.Width && AppWindow.Size.Height == expected.Height;

    public void Reveal()
    {
        if (group.Mode == "behind") { AppWindow.Show(false); AppWindow.MoveInZOrderAtBottom(); }
        else Activate();
    }

    public void Dismiss()
    {
        dismissing = true;
        Close();
    }

    private void Clear()
    {
        foreach (var item in views) item.Dispose();
        views.Clear();
        stack.Children.Clear();
    }

    private void DragRegion()
    {
        if (dismissing) return;
        if (Frameless) { UpdateClassicGrip(); return; }
        if (Floating) { UpdateFloatingGrip(); return; }
        var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        double scale = Scale(this);
        source.SetRegionRects(NonClientRegionKind.Caption, group.Locked ? [] :
            [new RectInt32(0, 0, Math.Max(1, AppWindow.ClientSize.Width - (int)((80 + (views is [{ Copilot: { } shown }, ..] ? shown.ExtraTools : 0)) * scale)), (int)(52 * scale))]);
    }

    private static DisplayArea[] Monitors()
    {
        // Some DisplayArea vector views implement indexed access but not IIterable.
        var displays = DisplayArea.FindAll();
        return Enumerable.Range(0, displays.Count).Select(i => displays[i]).OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.WorkArea.X).ThenBy(m => m.WorkArea.Y).ToArray();
    }

    private void Place()
    {
        var before = AppWindow.Position;
        var monitors = Monitors();
        var work = (monitors.ElementAtOrDefault(group.Monitor - 1) ?? DisplayArea.Primary).WorkArea;
        var current = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        if (current.WorkArea.X != work.X || current.WorkArea.Y != work.Y)
        {
            expected = default;
            AppWindow.Move(new PointInt32(work.X, work.Y));
        }
        var scale = Scale(this);
        var dimensions = silhouette?.Fit(group.Width, group.Height) ?? (group.Width, group.Height);
        int width = Math.Min((int)((compact ? Math.Min(CopilotView.CompactWidth, dimensions.Width) : dimensions.Width) * scale), work.Width);
        int height = Math.Min(Floating ? (int)Math.Ceiling((fitted > 0 ? fitted : compact ? CopilotView.CompactHeight : dimensions.Height) * scale) : (int)(dimensions.Height * scale), work.Height);
        int inset = (int)(20 * scale);
        int x = group.X is int left ? (int)(left * scale) : work.Width - width - inset;
        int y = group.Y is int top ? (int)(top * scale) : inset;
        expected = new(work.X + Math.Clamp(x, 0, work.Width - width), Top(work.Y + y, height, work), width, height);
        // Saving a place rounds it by a pixel. Anything more is a move.
        if (Math.Abs(expected.X - before.X) > 2 || Math.Abs(expected.Y - before.Y) > 2) nook = null;
        AppWindow.MoveAndResize(expected);
        saveAt = null;
    }

    public void Apply(Group next, Shelf shelf)
    {
        bool windowChanged = signature == null || group.Mode != next.Mode || group.Locked != next.Locked;
        bool move = signature == null || (group.X, group.Y, group.Width, group.Height, group.Monitor) !=
            (next.X, next.Y, next.Width, next.Height, next.Monitor);
        bool heightChanged = (group.FixedHeight, group.Height) != (next.FixedHeight, next.Height);
        group = next;
        compact = Floating && shelf.Find(group.Items[0]).Compact;
        if (Floating && heightChanged && views.Count > 0) ChooseHeight(views[0].Copilot!);
        if (Frameless)
        {
            var face = shelf.Find(group.Items[0]).Recipe.Classic;
            move |= silhouette != face;
            silhouette = face;
        }
        if (move) Place();
        if (windowChanged)
        {
            if (!Frameless && !Floating) presenter.IsResizable = !group.Locked;
            if (Floating && views.Count > 0) views[0].Copilot!.CanResize = !group.Locked && !compact;
            presenter.IsAlwaysOnTop = group.Mode == "top";
            if (group.Mode == "behind") AppWindow.MoveInZOrderAtBottom();
            DragRegion();
        }
        var entries = group.Items.Select(shelf.Find).ToArray();
        string key = JsonSerializer.Serialize(entries.Select(e => new { Recipe = Untitled(e.Recipe), e.ProtectedAddress, e.ScienceOnline }));
        string targets = JsonSerializer.Serialize(shelf.Widgets.Select(e => new { e.Recipe.Id, e.Recipe.Title }));
        bool refreshMenus = targets != menuTargets;
        menuTargets = targets;
        Title = (library == null ? "Preview · " : "") + string.Join(" + ", entries.Select(e => e.Recipe.Title));
        if (signature == key)
        {
            // Adding another gadget changes Group with, not the state of an open puzzle or clock.
            for (int i = 0; i < views.Count; i++)
            {
                if (refreshMenus) views[i].SetMenu(Menu(entries[i].Recipe.Id, shelf));
                views[i].SetTimer(entries[i].Timer);
                views[i].SetTitle(entries[i].Recipe.Title);
            }
            if (Frameless) NameClose(entries[0].Recipe.Title);
            return;
        }
        signature = key;
        Clear();
        foreach (var entry in entries)
        {
            var menu = Menu(entry.Recipe.Id, shelf);
            var view = new WidgetView(entry, menu, library, Frameless || Floating);
            views.Add(view);
            if (view.Copilot is { } copilot) copilot.HeaderChanged += DragRegion;
            if (Frameless) SetClassicContent(view, entry.Recipe);
            else if (Floating) SetFloatingContent(view.Copilot!);
            else stack.Children.Add(view.Root);
        }
        DragRegion();
    }

    // Renaming must not stop music, reset a puzzle or close folders. Cards can show their title, so redraw those.
    private static Recipe Untitled(Recipe recipe) => recipe.Kind is "classic" or "copilot" ? recipe with { Title = "" } : recipe;

    private MenuFlyout Menu(string id, Shelf shelf)
    {
        var menu = new MenuFlyout();
        void Add(string label, string action, Action run, bool enabled = true)
        {
            var item = new MenuFlyoutItem { Text = label, IsEnabled = enabled };
            AutomationProperties.SetAutomationId(item, action + "-" + id);
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        if (library == null) { Add("Close preview", "Close", Close); return menu; }
        void Arrange(string action) => library.Change(s => s.Arrange(id, action));
        Add("Open Widget Canvas", "Library", library.Open);
        menu.Items.Add(new MenuFlyoutSeparator());

        // Each widget has its own flyout, but all members read the same window state.
        string modes = Guid.NewGuid().ToString("N");
        if (Floating)
        {
            var pin = new MenuFlyoutItem();
            AutomationProperties.SetAutomationId(pin, "pin-" + id);
            menu.Opening += (_, _) => pin.Text = group.Mode == "top" ? "Unpin" : "Pin on top";
            pin.Click += (_, _) => Arrange(group.Mode == "top" ? "normal" : "top");
            menu.Items.Add(pin);
            var behind = new ToggleMenuFlyoutItem { Text = "Keep behind apps" };
            AutomationProperties.SetAutomationId(behind, "behind-" + id);
            menu.Opening += (_, _) => behind.IsChecked = group.Mode == "behind";
            behind.Click += (_, _) => Arrange(group.Mode == "behind" ? "normal" : "behind");
            menu.Items.Add(behind);
        }
        else foreach (var (mode, label) in new[] { ("normal", "Normal window"), ("top", "Always on top"), ("behind", "Behind apps") })
        {
            var item = new RadioMenuFlyoutItem { Text = label, GroupName = modes };
            AutomationProperties.SetAutomationId(item, mode + "-" + id);
            menu.Opening += (_, _) => item.IsChecked = group.Mode == mode;
            item.Click += (_, _) => { if (group.Mode != mode) Arrange(mode); };
            menu.Items.Add(item);
        }
        var locked = new ToggleMenuFlyoutItem
        {
            Text = group.Items.Count > 1 ? "Lock group position and size" : "Lock position and size"
        };
        AutomationProperties.SetAutomationId(locked, "lock-" + id);
        menu.Opening += (_, _) => locked.IsChecked = group.Locked;
        locked.Click += (_, _) => Arrange(group.Locked ? "unlock" : "lock");
        menu.Items.Add(locked);
        if (Floating)
        {
            var fit = new MenuFlyoutItem { Text = "Fit height to list" };
            AutomationProperties.SetAutomationId(fit, "fit-" + id);
            menu.Opening += (_, _) => fit.IsEnabled = group.FixedHeight && !group.Locked && !compact;
            fit.Click += (_, _) => library.Change(s => { if (s.Groups.Find(g => g.Key == group.Key) is { } saved) saved.FixedHeight = false; });
            menu.Items.Add(fit);
            var theme = new MenuFlyoutItem { Text = "Theme" };
            AutomationProperties.SetAutomationId(theme, "theme-" + id);
            menu.Opening += (_, _) => theme.IsEnabled = !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
            theme.Click += (_, _) => DispatcherQueue.TryEnqueue(views[0].Copilot!.OpenTheme);
            menu.Items.Add(theme);
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        var targets = new MenuFlyoutSubItem { Text = "Group with" };
        AutomationProperties.SetAutomationId(targets, "Group-" + id);
        foreach (var other in shelf.Widgets.Where(e => !group.Items.Contains(e.Recipe.Id)))
        {
            var child = new MenuFlyoutItem { Text = other.Recipe.Title };
            AutomationProperties.SetAutomationId(child, "With-" + other.Recipe.Id);
            child.Click += (_, _) => library.Change(s => s.Arrange(id, "group", other.Recipe.Id));
            targets.Items.Add(child);
        }
        if (targets.Items.Count > 0) menu.Items.Add(targets);
        if (group.Items.Count > 1)
        {
            Add("Ungroup this widget", "detach", () => Arrange("detach"));
            Add("Move up", "up", () => Arrange("up"), group.Items[0] != id);
            Add("Move down", "down", () => Arrange("down"), group.Items[^1] != id);
        }
        if (targets.Items.Count > 0 || group.Items.Count > 1) menu.Items.Add(new MenuFlyoutSeparator());
        Add("Hide widget", "hide", () => Arrange("hide"));
        return menu;
    }

    public void Tick()
    {
        foreach (var view in views) view.Tick();
        if (saveAt == null || DateTime.UtcNow < saveAt || group.Locked) return;
        SavePlace(compact);
    }

    // The compact view has a fixed size, so keep the one chosen for the full view.
    private void SavePlace(bool small)
    {
        saveAt = null;
        var monitor = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
        var work = monitor.WorkArea;
        var scale = Scale(this);
        int Dips(int pixels) => (int)Math.Round(pixels / scale);
        library?.Change(s =>
        {
            var saved = s.Groups.Find(g => g.Key == group.Key);
            if (saved == null) return;
            saved.Monitor = Array.FindIndex(Monitors(), m => m.DisplayId.Value == monitor.DisplayId.Value) + 1;
            saved.X = Dips(AppWindow.Position.X - work.X);
            saved.Y = Dips((perch ?? AppWindow.Position.Y) - work.Y);
            if (small) return;
            saved.Width = Math.Max(260, Dips(AppWindow.Size.Width));
            saved.Height = Math.Max(160, Dips(AppWindow.Size.Height));
            if (Floating) saved.FixedHeight = fixedHeight;
        });
    }
}
