using System.Runtime.InteropServices;
using System.Text;
using WidgetCore;

namespace WidgetHost;

internal static class CopilotWindow
{
    internal static bool Show(int process, string name)
    {
        var (window, title, _, _) = CopilotConsole.Read(process);
        if (window == 0 || !IsWindowVisible(window)) window = process > 0 ? OwnerWindow(process) : 0;
        if (window != 0)
        {
            if (!SelectTab(window, title, name)) FindTab(window, title, process);
        }
        else
            window = TerminalWindows().FirstOrDefault(terminal => SelectTab(terminal, null, name));
        return Raise(window);
    }

    internal static TerminalLook? Look(CopilotSession session)
    {
        nint front = GetForegroundWindow();
        string facing = TitleOf(front);
        if (session.Process == 0) return facing.StartsWith(session.Name + " - ", StringComparison.Ordinal) ? new(facing, true) : new(null, false);
        var (window, title, text, _) = CopilotConsole.Read(session.Process);
        if (window != 0 && IsWindowVisible(window)) return new(title, window == front && (facing == title || Shows(window, text)));
        // Editors have one title for the whole window.
        window = OwnerWindow(session.Process);
        return window == 0 ? null : new(title, window == front);
    }

    internal static string? Question(int process) => CopilotQuestion.On(CopilotConsole.Read(process).Text.Replace("\n", ""));

    // Windows has no call for another program's variables, so read them where every 64-bit program keeps them.
    internal static string Variables(int process)
    {
        nint handle = OpenProcess(0x1010, false, process);
        if (handle == 0) return "";
        try
        {
            var about = new nint[6];
            if (NtQueryInformationProcess(handle, 0, about, about.Length * nint.Size, out _) != 0) return "";
            nint Value(nint at) => ReadProcessMemory(handle, at, out nint value, nint.Size, out _) ? value : 0;
            nint start = Value(about[1] + 0x20);
            var text = new byte[Math.Clamp(Value(start + 0x3F0), 0, 1 << 20)];
            return ReadProcessMemory(handle, Value(start + 0x80), text, text.Length, out _) ? Encoding.Unicode.GetString(text) : "";
        }
        finally { CloseHandle(handle); }
    }

    internal static string FrontTitle() => TitleOf(GetForegroundWindow());

    private static string TitleOf(nint window)
    {
        var text = new StringBuilder(512);
        return window != 0 && GetWindowTextW(window, text, text.Capacity) > 0 ? text.ToString() : "";
    }

    internal static bool ShowOwner(int process) => Raise(OwnerWindow(process));

    private static bool Raise(nint window)
    {
        if (window == 0) return false;
        if (IsIconic(window)) ShowWindow(window, 9);
        return SetForegroundWindow(window);
    }

    // Editors and the Copilot app host sessions in child processes, so find the nearest parent with a window.
    private static nint OwnerWindow(int process)
    {
        var parents = new Dictionary<int, (int Parent, string Name)>();
        nint snapshot = CreateToolhelp32Snapshot(2, 0);
        var entry = new ProcessEntry { Size = Marshal.SizeOf<ProcessEntry>() };
        for (bool more = Process32FirstW(snapshot, ref entry); more; more = Process32NextW(snapshot, ref entry))
            parents[entry.Id] = (entry.Parent, entry.Name);
        CloseHandle(snapshot);

        for (int depth = 0; depth < 10 && parents.TryGetValue(process, out var info); depth++, process = info.Parent)
        {
            if (info.Name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) break;
            int owner = process;
            nint found = Windows(window => GetWindowThreadProcessId(window, out int id) != 0 && id == owner && GetWindow(window, 4) == 0 &&
                GetWindowTextLengthW(window) > 0).FirstOrDefault();
            if (found != 0) return found;
        }
        return 0;
    }

    private static List<nint> TerminalWindows() => Windows(window =>
    {
        var kind = new StringBuilder(64);
        return GetClassNameW(window, kind, kind.Capacity) > 0 && kind.ToString() == "CASCADIA_HOSTING_WINDOW_CLASS";
    });

    private static List<nint> Windows(Func<nint, bool> wanted)
    {
        var found = new List<nint>();
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && wanted(window)) found.Add(window);
            return true;
        }, 0);
        return found;
    }

    // UI Automation errors become many kinds of exceptions. Each means that the terminal gave no answer.
    private static bool SelectTab(nint window, string? title, string name)
    {
        const int selection = 10010;
        try
        {
            var tabs = Tabs(window);
            var matches = tabs.Where(t => title != null ? t.Name == title : t.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1) return false;
            matches[0].Tab.GetCurrentPattern(selection, out var pattern);
            ((ISelectionItem)pattern).Select();
            return true;
        }
        catch (Exception) { return false; }
    }

    // Tabs can share a title, and Ubuntu's profile calls every tab "Ubuntu". Put a blank character in an empty cell of the right
    // terminal, switch tabs until it shows, then remove it.
    private static void FindTab(nint window, string? title, int process)
    {
        const char blank = '\u2800';
        const int selection = 10010;
        int cell = CopilotConsole.Read(process, -1, ' ', blank).Changed;
        if (cell < 0) return;
        try
        {
            bool Found()
            {
                for (int tries = 0; tries < 3; tries++, Thread.Sleep(25))
                    if (Texts(window).Any(text => text.Contains(blank))) return true;
                return false;
            }
            if (Found()) return;
            var all = Tabs(window);
            var same = all.Where(t => t.Name == title).ToArray();
            ISelectionItem? before = null;
            foreach (var (_, tab) in same.Length > 0 ? same : [.. all])
            {
                tab.GetCurrentPattern(selection, out var pattern);
                var item = (ISelectionItem)pattern;
                item.CurrentIsSelected(out int selected);
                if (selected != 0) { before = item; continue; }
                item.Select();
                if (Found()) return;
            }
            before?.Select();
        }
        catch (Exception) { }
        finally { CopilotConsole.Read(process, cell, blank, ' '); }
    }

    private static bool Shows(nint window, string screen)
    {
        var lines = screen.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        return lines.Length > 0 && Texts(window).Any(text => lines.All(text.Split('\n').Select(l => l.Trim()).ToHashSet().Contains));
    }

    // One text for each pane. Empty for a moment while the terminal changes tabs.
    private static List<string> Texts(nint window)
    {
        const int className = 30012, text = 10014, descendants = 4;
        var texts = new List<string>();
        try
        {
            var automation = (IUIAutomation)new Automation();
            automation.CreatePropertyCondition(className, "TermControl", out nint condition);
            automation.ElementFromHandle(window, out var root);
            root.FindAll(descendants, condition, out var panes);
            Marshal.Release(condition);
            panes.Length(out int count);
            for (int i = 0; i < count; i++)
            {
                panes.GetElement(i, out var pane);
                pane.GetCurrentPattern(text, out var pattern);
                ((ITextPattern)pattern).VisibleRanges(out var lines);
                lines.Length(out int height);
                var shown = new StringBuilder();
                for (int y = 0; y < height; y++)
                {
                    lines.GetElement(y, out var line);
                    line.GetText(-1, out var said);
                    shown.Append(said).Append('\n');
                }
                texts.Add(shown.ToString());
            }
        }
        catch (Exception) { }
        return texts;
    }

    private static List<(string Name, IElement Tab)> Tabs(nint window)
    {
        const int controlType = 30003, tabItem = 50019, descendants = 4;
        var automation = (IUIAutomation)new Automation();
        automation.CreatePropertyCondition(controlType, tabItem, out nint condition);
        automation.ElementFromHandle(window, out var root);
        root.FindAll(descendants, condition, out var items);
        Marshal.Release(condition);
        items.Length(out int count);
        var tabs = new List<(string, IElement)>();
        for (int i = 0; i < count; i++)
        {
            items.GetElement(i, out var tab);
            tab.CurrentName(out var label);
            tabs.Add((label ?? "", tab));
        }
        return tabs;
    }

    [ComImport, Guid("ff48dba4-60ef-4201-aa87-54103eef594e")]
    private class Automation;

    // Unused methods only keep their place in the interface.
    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void _0(); void _1(); void _2();
        void ElementFromHandle(nint window, out IElement element);
        void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12(); void _13();
        void _14(); void _15(); void _16(); void _17(); void _18(); void _19();
        void CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object value, out nint condition);
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElement
    {
        void _0(); void _1(); void _2();
        void FindAll(int scope, nint condition, out IElements found);
        void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12();
        void GetCurrentPattern(int pattern, [MarshalAs(UnmanagedType.IUnknown)] out object found);
        void _14(); void _15(); void _16(); void _17(); void _18(); void _19();
        void CurrentName([MarshalAs(UnmanagedType.BStr)] out string? name);
    }

    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElements
    {
        void Length(out int count);
        void GetElement(int index, out IElement element);
    }

    [ComImport, Guid("a8efa66a-0fda-421a-9194-38021f3578ea"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISelectionItem
    {
        void Select();
        void _1(); void _2();
        void CurrentIsSelected(out int selected);
    }

    [ComImport, Guid("32eba289-3583-42c9-9c59-3b6d9a1e9b6a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITextPattern
    {
        void _0(); void _1(); void _2();
        void VisibleRanges(out ITextRanges ranges);
    }

    [ComImport, Guid("ce4ae76a-e717-4c98-81ea-47371d028eb6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITextRanges
    {
        void Length(out int count);
        void GetElement(int index, out ITextRange range);
    }

    [ComImport, Guid("a543cc6a-f4ae-494b-8239-c814481187a8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITextRange
    {
        void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8();
        void GetText(int length, [MarshalAs(UnmanagedType.BStr)] out string? text);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public int Size, Usage, Id;
        public nint Heap;
        public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    private delegate bool WindowCallback(nint window, nint data);
    [DllImport("kernel32.dll")] private static extern nint CreateToolhelp32Snapshot(uint flags, int process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, int process);
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(nint process, nint from, out nint value, nint size, out nint read);
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(nint process, nint from, [Out] byte[] text, nint size, out nint read);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int kind, [Out] nint[] about, int size, out int read);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint window, StringBuilder text, int size);
    [DllImport("user32.dll")] private static extern int GetWindowTextLengthW(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder name, int size);
}
