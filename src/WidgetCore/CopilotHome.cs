using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WidgetCore;

public sealed record SavedSession(string Id, string Source, string? Name, string? Project, string? Branch, DateTimeOffset? Updated, bool Open, int Process = 0)
{
    public string? Distro { get; init; }
    public int Terminal { get; init; }
    public DateTimeOffset Opened { get; init; }
    public CopilotActivity? Activity { get; init; }
}

// Copilot logs neither what an MCP server asks nor what it asks itself on startup, so only the terminal shows them. Such a question
// replaces the input line, so another ❯ below it means old text. What a person opens offers Delete or Cancel instead of Yes or No.
public static partial class CopilotQuestion
{
    public static string? On(string screen) => Form().IsMatch(screen) ? "question" : YesOrNo().IsMatch(Answers().Match(screen).Value) ? "approval" : null;

    [GeneratedRegex("""(?:enter accept[^❯]*ctrl\+d +decline|enter open[ ·]+esc cancel)[^❯]*\z""")]
    private static partial Regex Form();

    [GeneratedRegex("""(?:  1\. [^❯]*?(?:❯|Current selection:) [2-9]|(?:❯|Current selection:) 1)\. [^❯]*↑/↓ (?:to )?navigate[^❯]*\z""", RegexOptions.RightToLeft)]
    private static partial Regex Answers();

    [GeneratedRegex("""[1-9]\. (?:(?:Yes|No)  |(?:No|Continue without)[^.❯]*\(Esc\))""")]
    private static partial Regex YesOrNo();
}

public sealed class CopilotHome(string path, Func<int, DateTimeOffset, bool> isRunning, string? distro = null,
    Func<SavedSession, string?>? asks = null, Func<string, DateTimeOffset?>? asksInApp = null)
{
    private readonly string root = Path.Combine(path, "session-state");
    private readonly Dictionary<string, (DateTime Changed, SavedSession? Session)> known = [];
    private readonly Dictionary<string, CopilotLog> logs = [];
    private readonly Dictionary<string, (string? Reason, DateTimeOffset Since)> asked = [];
    private SavedSession[] found = [];
    private DateTime changed;
    private DateTimeOffset next, refresh;

    // Where a running Copilot keeps its files, from the variables it started with. Null means the usual place.
    public static string? Moved(string variables, string? distro = null)
    {
        const string name = "COPILOT_HOME=";
        string? home = variables.Split('\0').FirstOrDefault(v => v.StartsWith(name, distro == null ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))?[name.Length..];
        if (distro != null)
        {
            if (home is not ['/', ..]) return null;
            // Windows can't reach its own drives through WSL.
            home = home.Split('/', StringSplitOptions.RemoveEmptyEntries) is ["mnt", [var drive and >= 'a' and <= 'z'], .. var rest] ? $@"{drive}:\{string.Join('\\', rest)}" : $@"\\wsl.localhost\{distro}{home.Replace('/', '\\')}";
        }
        return Path.IsPathFullyQualified(home ?? "") ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(home!)) : null;
    }

    public bool Update(DateTimeOffset now, bool again = false)
    {
        bool news = false;
        try
        {
            // Adding a session changes this folder's time. Reopening one doesn't.
            var stamp = Directory.GetLastWriteTimeUtc(root);
            if (next == default) Learn();
            bool scan = again || stamp != changed || now >= next;
            if (news = scan)
            {
                // Not every change updates a folder's time, so read them all again once a minute.
                if (now >= refresh)
                {
                    known.Clear();
                    refresh = now.AddMinutes(1);
                }
                found = Directory.Exists(root) ? Directory.EnumerateDirectories(root).Select(Known).OfType<SavedSession>().OrderBy(s => s.Opened).ToArray() : [];
                changed = stamp;
                next = now.AddSeconds(5);
                foreach (var gone in logs.Keys.Except(found.Where(s => s.Open).Select(s => s.Id)).ToArray())
                {
                    logs.Remove(gone);
                    asked.Remove(gone);
                }
            }
            for (int i = 0; i < found.Length; i++)
            {
                var session = found[i];
                if (!session.Open) continue;
                // Slow in WSL, so there only a scan checks.
                if (distro == null && !isRunning(session.Process, session.Opened))
                {
                    found[i] = session with { Open = false, Activity = null };
                    news = true;
                    continue;
                }
                if (!logs.TryGetValue(session.Id, out var log)) logs[session.Id] = log = new(Path.Combine(root, session.Id, "events.jsonl"));
                try { news |= log.Update(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // There is no log before the first message.
                var doing = log.Activity(session.Opened, now);
                if (asksInApp != null && session.Source == "app")
                {
                    // A question from before the tool started isn't its own.
                    if (doing?.State == "working" && log.Server is { } began && asksInApp(session.Id) is { } at && at >= began)
                        doing = doing with { State = "waiting", Reason = "question", Since = at };
                    news |= doing?.State != session.Activity?.State;
                }
                // A terminal shows the last session it opened, unless another one there waits.
                if (asks != null && session.Source != "app" && log.Still(session.Opened, now) is { } since &&
                    !found.Any(s => s.Open && s.Process == session.Process && s.Id != session.Id && (s.Opened > session.Opened || s.Activity?.State == "waiting")))
                {
                    bool before = asked.TryGetValue(session.Id, out var question);
                    // Reading joins the terminal, so do it less often once a question is unlikely.
                    if (scan || now - since < TimeSpan.FromMinutes(1))
                    {
                        string? why = asks(session);
                        news |= why != question.Reason;
                        if (!before || why != question.Reason) asked[session.Id] = question = (why, before ? now : since);
                    }
                    if (question.Reason != null) doing = (doing ?? new("waiting")) with { State = "waiting", Reason = question.Reason, Since = question.Since };
                }
                else asked.Remove(session.Id);
                found[i] = session with { Activity = doing };
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Sessions = [.. found];
        return news;
    }

    public SavedSession[] Sessions { get; private set; } = [];

    // Copilot logs a context limit only after a tool ran. Recent logs supply it to new sessions with the same model.
    private void Learn()
    {
        if (!Directory.Exists(root)) return;
        foreach (var file in new DirectoryInfo(root).EnumerateDirectories().Select(d => new FileInfo(Path.Combine(d.FullName, "events.jsonl")))
            .Where(f => f is { Exists: true, Length: < 2_000_000 }).OrderByDescending(f => f.LastWriteTimeUtc).Take(10).ToArray())
            try { new CopilotLog(file.FullName).Update(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private SavedSession? Known(string folder)
    {
        // The enumerated entry can carry an older time.
        var stamp = Directory.GetLastWriteTimeUtc(folder);
        if (known.TryGetValue(folder, out var before) && before.Changed == stamp && before.Session is not { Open: true }) return before.Session;
        var session = Describe(folder);
        known[folder] = (stamp, session);
        return session;
    }

    private SavedSession? Describe(string folder)
    {
        int process = 0;
        DateTimeOffset opened = default;
        Dictionary<string, string> facts;
        try
        {
            // The app and a terminal can both hold a session. The last to open it wins.
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("inuse.*.lock").OrderByDescending(f => f.LastWriteTimeUtc))
                if (int.TryParse(file.Name.Split('.')[1], out int id) && isRunning(id, file.LastWriteTimeUtc))
                {
                    (process, opened) = (id, file.LastWriteTimeUtc);
                    break;
                }
            facts = File.ReadLines(Path.Combine(folder, "workspace.yaml")).Take(60).Select(line => line.Split(": ", 2))
                .Where(pair => pair.Length == 2 && !pair[0].StartsWith(' ')).DistinctBy(pair => pair[0]).ToDictionary(pair => pair[0], pair => Plain(pair[1]));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        string? Fact(string key) => facts.TryGetValue(key, out var value) && value.Length > 0 ? value : null;
        bool open = process != 0;
        if (((open ? Fact("last_client_name") : null) ?? Fact("client_name")) switch { "github/autopilot" => "app", "github/cli" => distro == null ? "windows" : "wsl", _ => null } is not { } source ||
            // Copilot names a session after its first message. An unnamed one in the app is internal.
            Fact("name") == null && (source == "app" || !open)) return null;
        // Archiving unregisters the worktree but can leave stray files behind.
        if (!open && !(Fact("git_root") is { } checkout ? Exists(checkout + "/.git") : Exists(Fact("cwd")))) return null;
        string? place = Fact("cwd")?.Replace(@"\\?\", "");
        string? project = Fact("repository")?.Split('/')[^1] ?? (place == null || place.StartsWith(path, StringComparison.OrdinalIgnoreCase) || place.Replace('\\', '/').Contains("/.copilot/")
            ? null : Path.GetFileName(place.TrimEnd('\\', '/')));
        return new(Path.GetFileName(folder), source, Fact("name"), project, Fact("branch"),
            DateTimeOffset.TryParse(Fact("updated_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null, open, process) { Distro = distro, Opened = opened };
    }

    // Reading a path in WSL starts that distribution, so check only the one that already runs.
    private bool Exists(string? place)
    {
        bool inside = place is ['/', ..];
        if (inside && distro != null) return Path.Exists($@"\\wsl.localhost\{distro}{place}");
        return inside || place?.Replace(@"\\?\UNC", @"\").StartsWith(@"\\wsl", StringComparison.OrdinalIgnoreCase) == true || Path.Exists(place);
    }

    private static string Plain(string value)
    {
        value = value.Trim();
        if (value is ['"', .., '"'])
            try { return JsonSerializer.Deserialize<string>(value) ?? ""; } catch (JsonException) { return value[1..^1]; }
        return value is ['\'', .., '\''] ? value[1..^1].Replace("''", "'") : value;
    }
}
