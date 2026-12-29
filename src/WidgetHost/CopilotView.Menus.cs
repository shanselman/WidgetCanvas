using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;

namespace WidgetHost;

// Windows closes a menu only for presses that reach its window or take its focus. This handles the rest.
public sealed partial class CopilotView
{
    private delegate nint MouseProc(int code, nint message, in PointInt32 at);
    private FlyoutBase? open;
    private MouseProc? pressed;
    private nint hook;
    private int openings;

    private void Watch(FlyoutBase menu)
    {
        menu.Opened += (_, _) =>
        {
            CloseCard(atOnce: true);
            const int everyMouse = 14;
            open = menu;
            openings++;
            if (hook == 0) hook = SetWindowsHookExW(everyMouse, pressed ??= Press, GetModuleHandleW(0), 0);
        };
        menu.Closed += (_, _) =>
        {
            if (open != menu) return;
            open = null;
            UnhookWindowsHookEx(hook);
            hook = 0;
            if (edges.Count > 0) FitToList();
        };
    }

    private nint Press(int code, nint message, in PointInt32 at)
    {
        const int left = 0x201, right = 0x204, middle = 0x207;
        if (code >= 0 && message is left or right or middle && open is { } menu && !OnMenu(at)) CloseIfLeft(menu);
        return CallNextHookEx(0, code, message, in at);
    }

    // Windows goes first, because it keeps the press from also reaching what is under it.
    private async void CloseIfLeft(FlyoutBase menu)
    {
        int opening = openings;
        await Task.Delay(100);
        if (open == menu && openings == opening) menu.Hide(); // The same press can have opened it again.
    }

    private bool OnMenu(PointInt32 at)
    {
        if (XamlRoot is not { } root) return false;
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
        {
            if (popup.Child is not (FlyoutPresenter or MenuFlyoutPresenter)) continue;
            var menu = (FrameworkElement)popup.Child;
            var area = root.CoordinateConverter.ConvertLocalToScreen(menu.TransformToVisual(null).TransformBounds(new Rect(0, 0, menu.ActualWidth, menu.ActualHeight)));
            if (at.X >= area.X && at.X < area.X + area.Width && at.Y >= area.Y && at.Y < area.Y + area.Height) return true;
        }
        return false;
    }

    [DllImport("user32.dll")]
    private static extern nint SetWindowsHookExW(int kind, MouseProc handler, nint module, int thread);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, in PointInt32 at);
    [DllImport("kernel32.dll")]
    private static extern nint GetModuleHandleW(nint name);
}
