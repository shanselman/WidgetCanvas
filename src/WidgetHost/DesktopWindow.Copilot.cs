using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WidgetCore;
using Windows.Graphics;

namespace WidgetHost;

internal sealed partial class DesktopWindow
{
    private const int Narrowest = 340, Widest = 900, Shortest = 260;
    private int fitted;
    private bool fixedHeight;
    private int? floor; // The bottom edge while the top one is dragged.
    private (PointInt32 Pointer, RectInt32 Window) grabbed;
    private bool compact;
    private PointInt32? nook; // Where the compact widget was, until the full one is moved.
    private int? perch; // Where the top was before the list pushed it up.
    private SubclassProc? headerMenu;
    private static readonly SubclassProc eraseToNothing = (window, message, first, second, _, _) =>
    {
        const uint eraseBackground = 0x14, measureFrame = 0x83;
        const int blackBrush = 4; // GDI black has no alpha, which the compositor shows as transparent.
        // Drop the frame, which light mode shows as a thin white outline.
        if (message == measureFrame && first != 0) return 0;
        if (message != eraseBackground || !GetClientRect(window, out var area)) return DefSubclassProc(window, message, first, second);
        FillRect(first, in area, GetStockObject(blackBrush));
        return 1;
    };

    internal bool Floating { get; }
    internal static bool IsStandaloneCopilot(Group group, Shelf shelf) =>
        group.Items is [var id] && shelf.Find(id).Recipe.Kind == "copilot";

    private void InitializeFloating()
    {
        Content = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        MakeTransparent();
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        // The view draws its own corners and shadow. Windows would draw them around the transparent edge too.
        const uint frameDrawing = 2, corners = 33, off = 1, square = 1;
        Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(hwnd, frameDrawing, off, sizeof(uint)));
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(hwnd, corners, square, sizeof(uint)));
        // Windows erases new area with an opaque window color. Erase it to transparent instead.
        SetWindowSubclass(hwnd, eraseToNothing, 1, 0);
        SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x37); // Recalculate the frame without moving, sizing or activating.
        // The header is a drag area, where Windows would open its own window menu.
        headerMenu = (window, message, first, second, _, _) =>
        {
            const uint rightButtonUp = 0xA5;
            if (message != rightButtonUp) return DefSubclassProc(window, message, first, second);
            DispatcherQueue.TryEnqueue(OpenMenu);
            return 0;
        };
        SetWindowSubclass(hwnd, headerMenu, 2, 0);
    }

    private void OpenMenu()
    {
        if (views is not [{ Copilot: { } view }] || !GetCursorPos(out var at)) return;
        double scale = Scale(this);
        view.ContextFlyout.ShowAt(view, new() { Position = new((at.X - AppWindow.Position.X) / scale, (at.Y - AppWindow.Position.Y) / scale) });
    }

    private void SetFloatingContent(CopilotView view)
    {
        var root = (Grid)Content;
        root.Children.Clear();
        root.Children.Add(view);
        view.CanResize = !group.Locked && !compact;
        view.Switched += () => Switch(view);
        view.Fitted += Fit;
        view.Resized += (sides, pull) => Resize(view, sides, pull);
        ChooseHeight(view);
    }

    private void ChooseHeight(CopilotView view)
    {
        fixedHeight = group.FixedHeight;
        view.ChosenHeight = fixedHeight ? group.Height : null;
    }

    // Keep the right edge in place, so the button that switches back stays under the pointer.
    private void Switch(CopilotView view)
    {
        var (at, size) = (AppWindow.Position, AppWindow.Size);
        if (saveAt != null) SavePlace(!view.Compact);
        compact = view.Compact;
        view.CanResize = !group.Locked && !compact;
        double scale = Scale(this);
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        int width = Math.Min((int)((compact ? Math.Min(CopilotView.CompactWidth, group.Width) : group.Width) * scale), work.Width);
        fitted = (int)Math.Ceiling(view.HeightAt(width / scale));
        int height = Math.Min((int)Math.Ceiling(fitted * scale), work.Height);
        var home = new PointInt32(at.X, perch ?? at.Y);
        var next = compact && nook is { } back ? back : new PointInt32(home.X + size.Width - width, home.Y);
        nook = compact ? null : home;
        expected = new(Math.Clamp(next.X, work.X, work.X + work.Width - width), Top(next.Y, height, work), width, height);
        AppWindow.MoveAndResize(expected);
        SavePlace(compact);
        DragRegion();
    }

    private void Resize(CopilotView view, Sides sides, Pull pull)
    {
        if (group.Locked || !GetCursorPos(out var pointer)) return;
        if (pull == Pull.Start)
        {
            grabbed = (pointer, new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height));
            return;
        }
        var (from, window) = grabbed;
        int x = pointer.X - from.X, y = pointer.Y - from.Y;
        if (x == 0 && y == 0) return;
        nook = null;
        perch = null;
        double scale = Scale(this);
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        int width = sides.HasFlag(Sides.Right) ? window.Width + x : sides.HasFlag(Sides.Left) ? window.Width - x : window.Width;
        width = Math.Clamp(width, (int)(Narrowest * scale), Math.Max((int)(Narrowest * scale), Math.Min((int)(Widest * scale), work.Width)));
        int left = sides.HasFlag(Sides.Left) ? window.X + window.Width - width : window.X;
        if (width != AppWindow.Size.Width || left != AppWindow.Position.X)
        {
            expected = new(left, AppWindow.Position.Y, width, AppWindow.Size.Height);
            AppWindow.MoveAndResize(expected);
        }
        if (sides.HasFlag(Sides.Top) || sides.HasFlag(Sides.Bottom))
        {
            bool top = sides.HasFlag(Sides.Top);
            int room = top ? window.Y + window.Height - work.Y : work.Y + work.Height - window.Y;
            double height = Math.Max(Shortest, Math.Min(window.Height + (top ? -y : y), room) / scale);
            fixedHeight = true;
            floor = top ? window.Y + window.Height : null;
            view.ChosenHeight = height;
            floor = null;
        }
        saveAt = DateTime.UtcNow.AddMilliseconds(350);
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointInt32 point);

    private void Fit(double height)
    {
        fitted = (int)Math.Ceiling(height);
        if (dismissing) return;
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        int pixels = Math.Min((int)Math.Ceiling(fitted * Scale(this)), work.Height);
        if (pixels == AppWindow.Size.Height) return;
        var (at, end) = (AppWindow.Position.Y, work.Y + work.Height);
        int y = floor is int bottom ? bottom - pixels : Top(perch ?? (at > work.Y && at + AppWindow.Size.Height >= end ? end : at), pixels, work);
        expected = new(AppWindow.Position.X, y, AppWindow.Size.Width, pixels);
        AppWindow.MoveAndResize(expected);
    }

    private int Top(int home, int height, RectInt32 work)
    {
        int y = Math.Max(work.Y, Math.Min(home, work.Y + work.Height - height));
        perch = Floating && y < home ? home : null;
        return y;
    }

    private void UpdateFloatingGrip()
    {
        double scale = Scale(this);
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        if (views is [{ Copilot: { } view }, ..])
            view.CardsOnLeft = AppWindow.Position.X + AppWindow.Size.Width / 2 > work.X + work.Width / 2;
        int inset = (int)(CopilotView.Halo * scale);
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Caption, group.Locked ? [] :
            [new RectInt32(inset, inset, Math.Max(1, AppWindow.ClientSize.Width - 2 * inset - (int)((118 + (views is [{ Copilot: { } shown }, ..] ? shown.ExtraTools : 0)) * scale)), (int)(44 * scale))]);
    }

    private delegate nint SubclassProc(nint window, uint message, nint first, nint second, nuint id, nuint data);
    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint window, SubclassProc handler, nuint id, nuint data);
    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint window, uint message, nint first, nint second);
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint window, out Edges area);
    [DllImport("user32.dll")]
    private static extern int FillRect(nint surface, in Edges area, nint brush);
    [DllImport("gdi32.dll")]
    private static extern nint GetStockObject(int index);
}
