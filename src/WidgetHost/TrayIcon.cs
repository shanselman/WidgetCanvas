using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace WidgetHost;

internal sealed class TrayIcon : IDisposable
{
    private const uint CallbackMessage = 0x8001;
    private readonly nint hwnd;
    private readonly nint icon;
    private readonly uint taskbarCreated;
    private readonly SubclassProc callback;
    private readonly Action open;
    private readonly Action quit;
    private readonly Action failed;
    private bool disposed;

    public TrayIcon(Window window, Action open, Action quit, Action failed)
    {
        this.open = open;
        this.quit = quit;
        this.failed = failed;
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        icon = LoadImage(0, Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"), 1, 0, 0, 0x10 | 0x40);
        callback = ProcessMessage;
        if (taskbarCreated == 0 || icon == 0 || !SetWindowSubclass(hwnd, callback, 1, 0))
        {
            if (icon != 0) DestroyIcon(icon);
            throw new Win32Exception("Could not initialize the notification area icon.");
        }
        if (!AddIcon())
        {
            RemoveWindowSubclass(hwnd, callback, 1);
            DestroyIcon(icon);
            throw new Win32Exception("Could not add the notification area icon.");
        }
    }

    private NotifyIconData Data() => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        Window = hwnd,
        Id = 1,
        Flags = 0x1 | 0x2 | 0x4 | 0x80,
        CallbackMessage = CallbackMessage,
        Icon = icon,
        Tip = "Widget Canvas",
        Info = "",
        InfoTitle = ""
    };

    private bool AddIcon()
    {
        var data = Data();
        if (!ShellNotifyIcon(0, ref data)) return false;
        data.TimeoutOrVersion = 4;
        if (ShellNotifyIcon(4, ref data)) return true;
        ShellNotifyIcon(2, ref data);
        return false;
    }

    private nint ProcessMessage(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == taskbarCreated && !disposed && !AddIcon())
            Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(() => { if (!disposed) failed(); });
        else if (message == CallbackMessage)
        {
            uint notification = (uint)((nuint)lParam & 0xffff);
            if (notification is 0x202 or 0x400 or 0x401)
                Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(() => open());
            else if (notification == 0x7b)
            {
                var point = new Point { X = (short)(wParam & 0xffff), Y = (short)((wParam >> 16) & 0xffff) };
                ShowMenu(point);
            }
        }
        return DefSubclassProc(window, message, wParam, lParam);
    }

    private void ShowMenu(Point point)
    {
        nint menu = CreatePopupMenu();
        if (menu == 0) { Fail(); return; }
        try
        {
            if (!AppendMenu(menu, 0, 1, "Open Widget Canvas") || !AppendMenu(menu, 0, 2, "Quit Canvas"))
            {
                Fail();
                return;
            }
            if (point.X == -1 && point.Y == -1) GetCursorPos(out point);
            SetForegroundWindow(hwnd);
            uint command = TrackPopupMenu(menu, 0x100, point.X, point.Y, 0, hwnd, 0);
            PostMessage(hwnd, 0, 0, 0);
            if (command == 1) Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(() => open());
            else if (command == 2) Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(() => quit());
        }
        finally { DestroyMenu(menu); }
    }

    private void Fail() => Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()
        .TryEnqueue(() => { if (!disposed) failed(); });

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        var data = Data();
        ShellNotifyIcon(2, ref data);
        RemoveWindowSubclass(hwnd, callback, 1);
        DestroyIcon(icon);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid GuidItem;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }
    private delegate nint SubclassProc(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);
    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint window, SubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint window, SubclassProc callback, nuint id);
    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode)]
    private static extern nint LoadImage(nint instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenu(nint menu, uint flags, nuint id, string text);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint rect);
}
