using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WidgetHost;

// Windows ends every process attached to a console when its terminal closes. Only a second WidgetHost.exe attaches to them.
internal static class CopilotConsole
{
    internal const string Argument = "--console";
    private static readonly Lock gate = new();
    private static Process? helper;

    internal sealed record Screen(nint Window = 0, string? Title = null, string Text = "", int Changed = -1);

    // Can also replace a cell that holds the expected character. A cell of -1 picks an empty one near the right edge.
    // Changed is the cell, or -1 when nothing changed.
    internal static Screen Read(int process, int cell = -1, char from = '\0', char to = '\0')
    {
        lock (gate)
        {
            try
            {
                for (int tries = 0; process > 0 && tries < 2; tries++)
                {
                    if (helper is { HasExited: true }) End();
                    helper ??= Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Argument) { RedirectStandardInput = true, RedirectStandardOutput = true })!;
                    var (input, output) = (helper.StandardInput, helper.StandardOutput);
                    var answer = Task.Run(() =>
                    {
                        var ask = new BinaryWriter(input.BaseStream, Encoding.Unicode);
                        ask.Write(process);
                        ask.Write(cell);
                        ask.Write(from);
                        ask.Write(to);
                        ask.Flush();
                        var said = new BinaryReader(output.BaseStream, Encoding.Unicode);
                        return new Screen((nint)said.ReadInt64(), said.ReadString() is { Length: > 0 } title ? title : null, said.ReadString(), said.ReadInt32());
                    });
                    try
                    {
                        if (answer.Wait(5000)) return answer.Result;
                        tries++;
                    }
                    catch (AggregateException) { } // It ended with a terminal, or because it was idle.
                    End();
                }
            }
            catch (Win32Exception) { } // Windows did not start or stop it. The other sources still work.
            return new();
        }
    }

    private static void End()
    {
        using var ended = helper!;
        helper = null;
        ended.Kill();
        ended.StandardOutput.Dispose();
        try { ended.StandardInput.Dispose(); }
        catch (IOException) { } // It ended before it read everything.
    }

    internal static void Serve()
    {
        using var idle = new Timer(_ => Environment.Exit(0));
        var asked = new BinaryReader(Console.OpenStandardInput(), Encoding.Unicode);
        var answer = new BinaryWriter(Console.OpenStandardOutput(), Encoding.Unicode);
        try
        {
            while (true)
            {
                idle.Change(30_000, Timeout.Infinite);
                var screen = Attach(asked.ReadInt32(), asked.ReadInt32(), asked.ReadChar(), asked.ReadChar());
                answer.Write((long)screen.Window);
                answer.Write(screen.Title ?? "");
                answer.Write(screen.Text);
                answer.Write(screen.Changed);
            }
        }
        catch (IOException) { } // Widget Canvas ended.
    }

    private static Screen Attach(int process, int cell, char from, char to)
    {
        SetConsoleCtrlHandler(0, true); // Ctrl+C in that terminal must not reach this process.
        if (!AttachConsole(process)) return new();
        nint screen = CreateFileW("CONOUT$", 0xC0000000, 3, 0, 3, 0, 0);
        try
        {
            var title = new char[512];
            int length = GetConsoleTitleW(title, title.Length);
            var seen = new Screen(GetAncestor(GetConsoleWindow(), 3), new(title, 0, Math.Min(length, title.Length)));
            if (!GetConsoleScreenBufferInfo(screen, out var info)) return seen;
            var rows = Enumerable.Range(info.Top, info.Bottom - info.Top + 1);
            var line = new char[info.Width];
            return seen with
            {
                Text = string.Join('\n', rows.Select(y => ReadConsoleOutputCharacterW(screen, line, line.Length, y << 16, out int read) ? new string(line, 0, read) : "")),
                Changed = from == '\0' ? -1 : Swap(screen, cell >= 0 ? Enumerable.Repeat(cell, 1) : rows.Select(y => y << 16 | info.Right - 1), from, to)
            };
        }
        finally
        {
            CloseHandle(screen);
            FreeConsole();
        }
    }

    private static int Swap(nint screen, IEnumerable<int> cells, char from, char to)
    {
        var one = new char[1];
        foreach (int at in cells)
            if (ReadConsoleOutputCharacterW(screen, one, 1, at, out int read) && read == 1 && one[0] == from && WriteConsoleOutputCharacterW(screen, to.ToString(), 1, at, out _))
                return at;
        return -1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenInfo
    {
        public short Width, Height, CursorX, CursorY;
        public ushort Attributes;
        public short Left, Top, Right, Bottom, LargestWidth, LargestHeight;
    }

    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int process);
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("kernel32.dll")] private static extern nint GetConsoleWindow();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetConsoleTitleW([Out] char[] title, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint template);
    [DllImport("kernel32.dll")] private static extern bool GetConsoleScreenBufferInfo(nint screen, out ScreenInfo info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool ReadConsoleOutputCharacterW(nint screen, [Out] char[] text, int length, int from, out int read);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool WriteConsoleOutputCharacterW(nint screen, string text, int length, int at, out int written);
    [DllImport("kernel32.dll")] private static extern bool SetConsoleCtrlHandler(nint handler, bool add);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint kind);
}
