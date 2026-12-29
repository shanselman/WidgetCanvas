using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WidgetCore;
using Windows.Foundation;
using Windows.Graphics;
using WinRT;
using Drawing = System.Drawing;
using Paths = System.Drawing.Drawing2D;

namespace WidgetHost;

internal sealed partial class DesktopWindow
{
    private static Windows.UI.Composition.Compositor? desktopCompositor;
    private readonly StackPanel tools = new()
    {
        RequestedTheme = ElementTheme.Dark, Width = 28, CornerRadius = new CornerRadius(7),
        Margin = new Thickness(2, 4, 2, 0), VerticalAlignment = VerticalAlignment.Top, Opacity = 0,
        Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(222, 23, 31, 42))
    };
    private Button? resize, close;
    private DesktopClassic? silhouette;
    private (int Width, int Height, int Tools, bool RailVisible) clipSize;
    private Point? pressed;
    private bool dragging;

    private void InitializeClassic()
    {
        var root = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        Content = root;
        MakeTransparent();
        HandlePointer(root);
    }

    private void MakeTransparent()
    {
        // A transparent XAML panel alone still paints the window's opaque system backdrop.
        // The system compositor needs a system queue, which WinUI does not always create.
        if (Windows.System.DispatcherQueue.GetForCurrentThread() == null)
            Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(
                new QueueOptions { Size = Marshal.SizeOf<QueueOptions>(), Thread = 2, Apartment = 2 }, out _));
        desktopCompositor ??= new Windows.UI.Composition.Compositor();
        this.As<ICompositionSupportsSystemBackdrop>().SystemBackdrop = desktopCompositor.CreateColorBrush(Microsoft.UI.Colors.Transparent);
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var blur = new BlurBehind { Flags = 3, Enabled = true, Region = CreateRectRgn(-2, -2, -1, -1) };
        if (blur.Region == 0) throw new InvalidOperationException("Could not create the transparent gadget surface.");
        try { Marshal.ThrowExceptionForHR(DwmEnableBlurBehindWindow(hwnd, in blur)); }
        finally { DeleteObject(blur.Region); }
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            const uint borderColor = 34, noBorder = 0xFFFFFFFE;
            Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(hwnd, borderColor, noBorder, sizeof(uint)));
        }
    }

    private void HandlePointer(Grid root)
    {
        // Allow a pointer to cross the transparent gap between a round face and its tools.
        var hide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        void ShowTools()
        {
            hide.Stop();
            tools.Opacity = 1;
            UpdateClassicGrip();
        }
        hide.Tick += (_, _) =>
        {
            hide.Stop();
            tools.Opacity = 0;
            UpdateClassicGrip();
        };
        root.PointerEntered += (_, _) => ShowTools();
        root.PointerExited += (_, _) => hide.Start();
        tools.GotFocus += (_, _) => ShowTools();
        tools.LostFocus += (_, _) => hide.Start();
        Closed += (_, _) => hide.Stop();
        root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            var point = e.GetCurrentPoint(root);
            dragging = false;
            pressed = null;
            if (group.Locked || !point.Properties.IsLeftButtonPressed) return;
            for (var node = e.OriginalSource as DependencyObject; node != null && node != root; node = VisualTreeHelper.GetParent(node))
                if (node == tools || node is Slider) return;
            pressed = point.Position;
        }), true);
        void EndDrag(object sender, PointerRoutedEventArgs e)
        {
            pressed = null;
            if (dragging) root.ReleasePointerCapture(e.Pointer);
            dragging = false;
        }
        root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(EndDrag), true);
        root.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(EndDrag), true);
        root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) =>
        {
            if (pressed is not Point origin || group.Locked) return;
            var point = e.GetCurrentPoint(root);
            if (!point.Properties.IsLeftButtonPressed) { EndDrag(root, e); return; }
            double dx = point.Position.X - origin.X, dy = point.Position.Y - origin.Y;
            if (!dragging)
            {
                if (Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;
                // Transfer capture away from the pressed button so moving a gadget never clicks it.
                for (var node = e.OriginalSource as DependencyObject; node != null && node != root; node = VisualTreeHelper.GetParent(node))
                    if (node is Button button) button.ReleasePointerCapture(e.Pointer);
                dragging = root.CapturePointer(e.Pointer);
                if (!dragging) { pressed = null; return; }
            }
            e.Handled = true;
            double scale = Scale(this);
            AppWindow.Move(new PointInt32(AppWindow.Position.X + (int)Math.Round(dx * scale),
                AppWindow.Position.Y + (int)Math.Round(dy * scale)));
        }), true);
    }

    private void NameClose(string title)
    {
        if (close == null) return;
        AutomationProperties.SetName(close, "Close " + title);
        ToolTipService.SetToolTip(close, "Close " + title);
    }

    private void SetClassicContent(WidgetView view, Recipe recipe)
    {
        var design = recipe.Classic!;
        clipSize = default;
        if (view.Classic != null)
            view.Classic.ShapeChanged = () => { clipSize = default; UpdateClassicGrip(); };
        var root = (Grid)Content;
        root.Children.Clear();
        view.Root.Margin = new Thickness(0, 0, design.ToolWidth, 0);
        root.Children.Add(view.Root);
        root.Children.Add(tools);
        tools.Children.Clear();
        tools.HorizontalAlignment = HorizontalAlignment.Right;
        tools.Orientation = design.IsPlayer ? Orientation.Horizontal : Orientation.Vertical;
        tools.Width = design.IsPlayer ? 84 : 28;
        tools.Margin = design.IsPlayer ? new Thickness(0, 5, 7, 0) : new Thickness(2, 4, 2, 0);
        Button Tool(string glyph, string label, Button? existing = null)
        {
            var b = existing ?? new Button { Style = (Style)Application.Current.Resources["SubtleButtonStyle"] };
            b.MinHeight = b.MinWidth = 0;
            b.Height = b.Width = 28;
            b.Padding = new Thickness(0);
            b.Content = new FontIcon { Glyph = glyph, FontSize = 14 };
            AutomationProperties.SetName(b, label);
            ToolTipService.SetToolTip(b, label);
            tools.Children.Add(b);
            return b;
        }
        void CloseButton()
        {
            close = Tool("\uE8BB", "Close " + recipe.Title);
            close.Click += (_, _) =>
            {
                if (library == null) Close();
                else library.Change(s => s.Hide(recipe.Id));
            };
        }
        if (!design.IsPlayer) CloseButton();
        resize = Tool("\uE740", "Toggle gadget size");
        resize.Click += (_, _) =>
        {
            if (group.Locked) return;
            double factor = AppWindow.Size.Width / Scale(this) > design.WindowWidth + 1 ? 1 : 1.4;
            int width = (int)Math.Round(design.Width * factor) + design.ToolWidth;
            int height = (int)Math.Round(design.Height * factor);
            if (library == null) AppWindow.Resize(new SizeInt32((int)(width * Scale(this)), (int)(height * Scale(this))));
            else library.Change(s =>
            {
                var saved = s.Show(recipe.Id);
                saved.Width = width;
                saved.Height = height;
            });
        };
        Tool("\uE712", "Options for " + recipe.Title, view.Options);
        if (design.IsPlayer) { CloseButton(); return; }
        var grip = new FontIcon { Glyph = "\uE76F", FontSize = 15, Height = 24 };
        AutomationProperties.SetName(grip, "Drag to move");
        tools.Children.Add(grip);
    }

    private void UpdateClassicGrip()
    {
        if (dismissing || views.Count == 0 || resize == null || silhouette == null) return;
        resize.IsEnabled = !group.Locked;
        double scale = Scale(this);
        int width = (int)Math.Round(silhouette.ToolWidth * scale);
        var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        source.SetRegionRects(NonClientRegionKind.Caption, group.Locked || width == 0 ? [] :
            [new RectInt32(Math.Max(0, AppWindow.ClientSize.Width - width), (int)(88 * scale), width, (int)(24 * scale))]);
        ClipClassic(width, scale);
    }

    // Cut empty space out of the HWND too, so clicks through the corners reach the desktop.
    private void ClipClassic(int rail, double scale)
    {
        var size = AppWindow.ClientSize;
        bool railVisible = rail > 0 && tools.Opacity > 0;
        if (silhouette is not { } face || size.Width <= rail || size.Height <= 0 ||
            clipSize == (size.Width, size.Height, rail, railVisible)) return;
        clipSize = (size.Width, size.Height, rail, railVisible);
        float s = Math.Min((float)(size.Width - rail) / face.Width, (float)size.Height / face.Height);
        using var path = new Paths.GraphicsPath(Paths.FillMode.Winding);
        void Round(int x, int y, int w, int h, int r) =>
            path.AddRoundedRectangle(new Drawing.Rectangle(x, y, w, h), new Drawing.Size(r, r));
        switch (face.Key)
        {
            case "clock": path.AddEllipse(3, 3, 294, 294); break;
            case "meter":
                path.AddEllipse(2, 2, 252, 252);
                path.AddEllipse(183, 84, 184, 182);
                break;
            case "calendar":
                Round(7, 15, 234, 249, 9);
                Round(13, 245, 222, 32, 8);
                foreach (int x in new[] { 39, 61, 187, 209 }) Round(x - 6, 2, 13, 26, 5);
                break;
            case "weather":
                Round(1, 37, 358, 197, 18);
                if (views[0].Classic?.ForecastOpen != true)
                    path.AddRectangle(new Drawing.Rectangle(26, 0, 160, 40));
                break;
            case "photos":
                using (var tilt = new Paths.Matrix())
                {
                    Round(13, 15, 292, 204, 5);
                    tilt.RotateAt(-5, new Drawing.PointF(159, 115));
                    path.Transform(tilt);
                }
                Round(7, 8, 306, 218, 8);
                path.AddEllipse(139, 187, 42, 42);
                break;
            case "feed": Round(2, 0, 292, 237, 8); break;
            case "player": Round(0, 0, face.Width, face.Height, 19); break;
            case "modern-player": Round(0, 0, face.Width, face.Height, 16); break;
            default: Round(0, 0, face.Width, face.Height, 12); break;
        }
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var origin = new PointInt32();
        if (!ClientToScreen(hwnd, ref origin)) throw new InvalidOperationException("Cannot locate the gadget surface.");
        int left = origin.X - AppWindow.Position.X, top = origin.Y - AppWindow.Position.Y;
        using var transform = new Paths.Matrix(s, 0, 0, s,
            left + (size.Width - rail - s * face.Width) / 2, top + (size.Height - s * face.Height) / 2);
        path.Transform(transform);
        using var region = new Drawing.Region(path);
        if (railVisible)
            region.Union(new Drawing.Rectangle(left + size.Width - rail, top, rail, (int)Math.Ceiling(114 * scale)));
        using var graphics = Drawing.Graphics.FromHwnd(hwnd);
        var handle = region.GetHrgn(graphics);
        // On success Windows takes ownership of the region.
        if (SetWindowRgn(hwnd, handle, true) == 0)
        {
            DeleteObject(handle);
            System.Diagnostics.Trace.TraceWarning("Could not apply the gadget input region.");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlurBehind
    {
        public uint Flags;
        public bool Enabled;
        public nint Region;
        public bool Transition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueueOptions
    {
        public int Size;
        public int Thread;
        public int Apartment;
    }

    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(QueueOptions options, out nint controller);
    [DllImport("dwmapi.dll")]
    private static extern int DwmEnableBlurBehindWindow(nint window, in BlurBehind info);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, uint attribute, in uint value, uint size);
    [DllImport("gdi32.dll")]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);
    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(nint window, nint region, bool redraw);
    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint hwnd, ref PointInt32 point);
}
