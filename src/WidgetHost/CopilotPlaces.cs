using System.Diagnostics;
using System.Globalization;
using System.Text;
using WidgetCore;

namespace WidgetHost;

internal sealed class CopilotPlaces
{
    internal static readonly string Home = Environment.GetEnvironmentVariable("COPILOT_HOME") is { Length: > 0 } home ? home :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot");

    private readonly CopilotAppLog app = new(Home, IsRunning);
    private readonly Dictionary<string, CopilotHome> windows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Path, string Distro), CopilotHome> linux = [];
    private readonly HashSet<(string Path, string Distro)> moved = [];
    private HashSet<int> known = [];
    private readonly Dictionary<(string Distro, int Process), int> terminals = [];
    private int[] open = [], hosts = [];
    private DateTimeOffset settled, nextLook, nextAsk;

    internal SavedSession[] Sessions => [.. windows.Values.SelectMany(home => home.Sessions), .. linux.Values.SelectMany(home => home.Sessions).Select(s => s with { Terminal = TerminalOf(s) })];

    internal bool Update(DateTimeOffset now)
    {
        FindWindows(now);
        bool changed = FindLinux(now), news = changed;
        foreach (var home in windows.Values) news |= home.Update(now);
        foreach (var home in linux.Values) news |= home.Update(now, changed);
        return news;
    }

    internal static string? AppFile()
    {
        using var handler = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"ghapp\shell\open\command");
        return handler?.GetValue(null) is string command && command.Split('"', StringSplitOptions.RemoveEmptyEntries) is [var file, ..] ? file.Trim() : null;
    }

    internal static bool AppClosed()
    {
        var running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AppFile() ?? "github.exe"));
        foreach (var process in running) process.Dispose();
        return running.Length == 0;
    }

    // Windows reuses process IDs. One that started after the session was opened is another program.
    private static bool IsRunning(int id, DateTimeOffset opened)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited && process.StartTime <= opened.LocalDateTime.AddSeconds(2);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; }
    }

    // COPILOT_HOME can differ between terminals, so ask each Copilot that runs.
    private void FindWindows(DateTimeOffset now)
    {
        if (now < nextAsk) return;
        nextAsk = now.AddSeconds(5);
        var running = Process.GetProcessesByName("copilot");
        var ids = running.Select(p => p.Id).ToHashSet();
        foreach (var process in running) process.Dispose();
        foreach (string home in ids.Except(known).Select(id => CopilotHome.Moved(CopilotWindow.Variables(id))).OfType<string>().Prepend(Home))
            windows.TryAdd(home, new(home, IsRunning, asks: session => CopilotWindow.Question(session.Process), asksInApp: app.Asked));
        known = ids;
    }

    // Opening a file in a distribution starts it and keeps it running, so look only while a WSL terminal is open.
    // Each running distribution has its own wslhost.exe, so a change there means asking again which ones run.
    private bool FindLinux(DateTimeOffset now)
    {
        int[] nowOpen = Terminals().Select(t => t.Id).Order().ToArray(), nowHosts = Hosts();
        bool changed = !nowOpen.SequenceEqual(open) || !nowHosts.SequenceEqual(hosts);
        if (changed)
        {
            (open, hosts) = (nowOpen, nowHosts);
            settled = now.AddSeconds(30);
        }
        if (!changed && now < nextLook) return false;
        nextLook = now.AddSeconds(now < settled ? 3 : 60);
        if ((open.Length == 0 ? [] : RunningDistros()) is not { } running) return changed;
        moved.UnionWith(running.SelectMany(Moved));
        var homes = running.SelectMany(Homes).Union(moved.Where(m => running.Contains(m.Distro))).Where(h => Directory.Exists(Path.Combine(h.Path, "session-state"))).ToArray();
        foreach (var gone in linux.Keys.Except(homes).ToArray()) linux.Remove(gone);
        foreach (var (path, distro) in homes)
            linux.TryAdd((path, distro), new(path, (process, opened) => IsRunning(distro, process, opened), distro, Question, app.Asked));
        return changed;
    }

    // WSL reuses process IDs after a restart, and creates 1_interop when it starts. Process start times don't help, because
    // their clock stops while the PC sleeps.
    private static bool IsRunning(string distro, int id, DateTimeOffset opened)
    {
        string root = $@"\\wsl.localhost\{distro}";
        return Directory.Exists($@"{root}\proc\{id}") && File.GetLastWriteTimeUtc($@"{root}\run\WSL\1_interop") <= opened;
    }

    private static int[] Hosts()
    {
        var running = Process.GetProcessesByName("wslhost");
        var found = running.Select(p => p.Id).Order().ToArray();
        foreach (var process in running) process.Dispose();
        return found;
    }

    private static IEnumerable<(string Path, string Distro)> Homes(string distro)
    {
        string root = $@"\\wsl.localhost\{distro}";
        string[] people = [];
        try { people = Directory.GetDirectories(Path.Combine(root, "home")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return people.Append(Path.Combine(root, "root")).Select(person => Path.Combine(person, ".copilot")).Select(path => (path, distro));
    }

    private static List<(string Path, string Distro)> Moved(string distro)
    {
        var found = new List<(string, string)>();
        string[] processes = [];
        try { processes = Directory.GetDirectories($@"\\wsl.localhost\{distro}\proc"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        foreach (string process in processes.Where(p => char.IsAsciiDigit(Path.GetFileName(p)[0])))
            try
            {
                if (File.ReadAllText(Path.Combine(process, "cmdline")).Contains("copilot", StringComparison.Ordinal) &&
                    CopilotHome.Moved(File.ReadAllText(Path.Combine(process, "environ")), distro) is { } home) found.Add((home, distro));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // It ended, or belongs to someone else.
        return found;
    }

    private static string[]? RunningDistros()
    {
        // Without a distribution, wsl.exe offers to install one and waits for a key.
        using (var installed = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss"))
            if (installed is not { SubKeyCount: > 0 }) return [];
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe"), "--list --running --quiet")
        {
            CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.Unicode
        };
        start.Environment.Remove("WSL_UTF8");
        try
        {
            using var process = Process.Start(start)!;
            using var answer = process.StandardOutput; // Disposing the process leaves it open.
            var output = answer.ReadToEndAsync();
            if (!process.WaitForExit(5000)) { process.Kill(); return null; }
            // wsl.exe returns an error when none run.
            return process.ExitCode != 0 ? [] : output.Result.Split(['\r', '\n', '\0'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    private static List<(int Id, DateTimeOffset Started)> Terminals()
    {
        var found = new List<(int, DateTimeOffset)>();
        foreach (var process in Process.GetProcessesByName("wsl"))
            using (process)
                try { found.Add((process.Id, process.StartTime)); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return found;
    }

    // Terminals that opened within a second can't be told apart, so they must all agree.
    private string? Question(SavedSession session)
    {
        int terminal = TerminalOf(session);
        var all = Terminals();
        return all.FirstOrDefault(t => t.Id == terminal) is { Id: > 0 } own &&
            all.Where(t => (t.Started - own.Started).Duration() < TimeSpan.FromSeconds(1)).Select(t => CopilotWindow.Question(t.Id)).Distinct().ToArray() is [var only] ? only : null;
    }

    // wsl.exe and the shell it starts in the distribution begin at the same moment.
    private int TerminalOf(SavedSession session)
    {
        if (!session.Open || session.Distro is not { } distro) return 0;
        if (terminals.TryGetValue((distro, session.Process), out int known) && open.Contains(known)) return known;
        try
        {
            string proc = $@"\\wsl.localhost\{distro}\proc\";
            // Fields after the name in /proc/<pid>/stat: the 4th is the session, the 20th the start in hundredths of a second.
            string[] Facts(string id) => File.ReadAllText($"{proc}{id}\\stat").Split(") ")[^1].Split(' ');
            var boot = DateTimeOffset.UtcNow.AddSeconds(-double.Parse(File.ReadAllText(proc + "uptime").Split(' ')[0], CultureInfo.InvariantCulture));
            var began = boot.AddSeconds(long.Parse(Facts(Facts($"{session.Process}")[3])[19], CultureInfo.InvariantCulture) / 100d);
            var nearest = Terminals().Select(t => (t.Id, Apart: (t.Started - began).Duration())).Where(t => t.Apart < TimeSpan.FromSeconds(20)).OrderBy(t => t.Apart).FirstOrDefault();
            return terminals[(distro, session.Process)] = nearest.Id;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or IndexOutOfRangeException or InvalidOperationException) { return 0; }
    }
}
