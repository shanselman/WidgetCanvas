using System.Text.Json;
using System.Text.Json.Nodes;

namespace WidgetCore;

// ContextSize is what the model picker shows. ContextLimit is what that leaves for prompts.
public sealed record CopilotFacts(string? Branch = null, string? Model = null, string? Effort = null, string? Mode = null,
    long ContextUsed = 0, long ContextLimit = 0, long ContextSize = 0)
{
    private const string Unknown = "Unknown";
    public double? ContextPercent => ContextUsed > 0 && ContextLimit > 0 ? Math.Min(100, 100d * ContextUsed / ContextLimit) : null;

    public (string Label, string Value)[] Rows =>
    [
        ("Model", Model ?? Unknown), ("Effort", Effort switch { null => Model == null ? Unknown : "Default", "xhigh" => "Extra high", var effort => Capital(effort) }),
        ("Context size", ContextSize > 0 ? Tokens(ContextSize) : ContextLimit > 0 ? Tokens(ContextLimit) : Unknown),
        ("Mode", Mode == null ? Unknown : Capital(Mode)), ("Branch", Branch ?? "None")
    ];
    public string Used => ContextPercent is { } percent ? $"{Tokens(ContextUsed)} ({percent:0}%)" : Model == null ? Unknown : "None yet";

    public CopilotFacts Or(CopilotFacts last) => new(Branch ?? last.Branch, Model ?? last.Model, Effort ?? last.Effort, Mode ?? last.Mode,
        ContextUsed > 0 && ContextLimit > 0 ? ContextUsed : last.ContextUsed, ContextUsed > 0 && ContextLimit > 0 || last.ContextLimit == 0 ? ContextLimit : last.ContextLimit,
        ContextSize > 0 ? ContextSize : last.ContextSize);

    public static string? ModelName(string id)
    {
        var words = id.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(word => word is "gpt" or "mai" ? word.ToUpperInvariant() : Capital(word)).ToArray();
        return words.Length == 0 ? null : words[0] == "GPT" && words.Length > 1 ? $"GPT-{string.Join(' ', words[1..])}" : string.Join(' ', words);
    }

    private static string Capital(string word) => char.ToUpperInvariant(word[0]) + word[1..];

    private static string Tokens(long count) => count >= 999_500 ? $"{count / 1e6:0.#}M" : count >= 1000 ? $"{count / 1e3:0}K" : $"{count}";
}

public sealed record CopilotModel(string Name, string? Effort, long LargestContext)
{
    public static Dictionary<string, CopilotModel> Read(string? saved)
    {
        var found = new Dictionary<string, CopilotModel>();
        if (string.IsNullOrEmpty(saved)) return found;
        try
        {
            foreach (var model in JsonDocument.Parse(saved).RootElement.GetProperty("models").EnumerateArray())
            {
                // Some models, such as Auto, have no size or effort.
                JsonElement? Ability(string group, string name) => model.TryGetProperty("capabilities", out var all) && all.TryGetProperty(group, out var some) && some.TryGetProperty(name, out var one) ? one : null;
                if (model.GetProperty("id").GetString() is not { } id || model.GetProperty("name").GetString() is not { } name) continue;
                string? usual = model.TryGetProperty("defaultReasoningEffort", out var effort) && effort.GetString() is { Length: > 0 } given ? given : null;
                found[id] = new(name, usual ?? (Ability("supports", "reasoningEffort")?.ValueKind == JsonValueKind.False ? "none" : null),
                    Ability("limits", "max_prompt_tokens") is { ValueKind: JsonValueKind.Number } most && most.TryGetInt64(out long size) ? size : 0);
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { }
        return found;
    }
}

public static class CopilotNames
{
    public const string App = "GitHub Copilot app", Cli = "GitHub Copilot CLI";
    public static string Of(string source) => source switch { "app" => App, "wsl" => $"{Cli} (WSL)", _ => $"{Cli} (Windows)" };
    public static string Of(IReadOnlyCollection<string> sources) => sources.Contains("windows") && sources.Contains("wsl")
        ? sources.Contains("app") ? $"{App}, {Cli}" : Cli : string.Join(", ", sources.Order().Select(Of));
}

public sealed record CopilotSession(string Id, string Source, string State, string Name, string? Reason = null, string? Project = null, string? Parent = null,
    DateTimeOffset? Since = null, CopilotFacts? Facts = null, DateTimeOffset? LastActive = null, string? Distro = null,
    bool Unread = false, int Process = 0, PullRequest? Pull = null)
{
    // A terminal can hold several sessions. Null for the app.
    public string? Terminal { get; init; }
    // The session its terminal shows instead.
    public string? Behind { get; init; }
    public DateTimeOffset? Finished { get; init; }
    public int Agents { get; init; }
    public int Shells { get; init; }
    public int Schedules { get; init; }
    public DateTimeOffset? NextRun { get; init; }
    public ProjectLook? Look { get; init; }

    public bool NeedsInput => State == "waiting";
    public bool Working => State == "working";
    public bool Failed => State == "failed";
    public bool Unknown => State == "unknown";
    public bool Active => NeedsInput || Working || Failed;

    public string? Attention => State switch
    {
        "waiting" => Reason switch { "plan" => "Plan approval", "approval" => "Approval", _ => "Question" },
        "failed" => "Failed", "unknown" => "Status unknown", _ => null
    };
    public string? Hint => Unknown ? "This version of Copilot is newer than the widget. Update Widget Canvas to see what this session is doing."
        : Behind != null ? $"Its terminal shows “{Behind}”. Press ← there to switch." : null;

    public string? Running => Agents + Shells == 0 ? null : string.Join(", ", new[] { Count(Agents, "subagent"), Count(Shells, "shell command") }.OfType<string>());
    public string? Scheduled(DateTimeOffset now) => NextRun is not { } next ? Count(Schedules, "prompt") : (Schedules > 1 ? $"{Schedules} prompts, next " : "Next run ") + ((next - now) switch
    {
        { TotalMinutes: < 1 } => "in under a minute", { TotalHours: < 1 } wait => $"in {(int)wait.TotalMinutes} min", { TotalDays: < 1 } wait => $"in {(int)wait.TotalHours} hr",
        var wait => $"in {Count((int)wait.TotalDays, "day")}"
    });
    private static string? Count(int count, string what) => count == 0 ? null : count == 1 ? $"1 {what}" : $"{count} {what}s";

    public string Summary(DateTimeOffset now)
    {
        string status = Attention ?? Status, age = Age(now), rested = Active ? "" : Rested(now);
        return age.Length > 0 ? $"{status} for {age}" : rested == "" ? status : $"{status}, used {(rested == "now" ? "just now" : rested + " ago")}";
    }

    public string Environment => CopilotNames.Of(Source) + (Source == "app" && Distro != null ? " (WSL)" : "");
    public string Action => $"{(NeedsInput ? "Answer" : "Open")} in {(Source == "app" ? CopilotNames.App : CopilotNames.Cli)}";
    public string Tag => Source == "app" ? "App" : "CLI";
    public string Status => Working ? "Working" : Unread ? "Unread" : "Idle";
    public bool Idle => !Unknown && !Active;
    public bool Done => !Active && Unread;

    public string Rested(DateTimeOffset now) => LastActive is not { } last ? "" : (now - last) switch
    {
        { TotalMinutes: < 1 } => "now", { TotalHours: < 1 } age => $"{(int)age.TotalMinutes} min", { TotalDays: < 1 } age => $"{(int)age.TotalHours} hr",
        { TotalDays: < 2 } => "1 day", var age => $"{(int)age.TotalDays} days"
    };

    public string Age(DateTimeOffset now, bool brief = false) => (Working || NeedsInput) && Since is { } since && now - since is { TotalMinutes: >= 1 } age
        ? age.TotalHours >= 1 ? $"{(int)age.TotalHours} hr" + (brief ? "" : $" {age.Minutes} min") : $"{(int)age.TotalMinutes} min" : "";
}

public sealed record PullRequest(int Number, string State)
{
    public string Label => $"#{Number}, {State}";

    public static PullRequest? Parse(string text) => text.Split(' ') is [var id, { Length: > 0 } state] && int.TryParse(id, out int number) ? new(number, state) : null;
}

public sealed record ProjectLook(string Icon, string Color)
{
    public static Dictionary<string, ProjectLook> Read(string saved)
    {
        var looks = new Dictionary<string, ProjectLook>();
        try
        {
            if (JsonNode.Parse(saved)?["state"] is not JsonObject state) return looks;
            var (assigned, chosen) = (state["assigned"] as JsonObject ?? [], state["overrides"] as JsonObject ?? []);
            foreach (string id in assigned.Concat(chosen).Select(p => p.Key).Distinct())
            {
                string Part(string name) => (chosen[id]?[name] ?? assigned[id]?[name])?.GetValue<string>() ?? "";
                looks[id] = new(Part("icon"), Part("color") switch { "" or "neutral" => "Chat", "violet" => "Purple", var color => char.ToUpperInvariant(color[0]) + color[1..] });
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        return looks;
    }
}

public sealed record CopilotFilter(string[]? Projects = null, string[]? Sources = null, int IdleDays = CopilotFilter.AnyTime)
{
    public const int AnyTime = -1;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Active => Projects is { Length: > 0 } || Sources is { Length: > 0 } || IdleDays != AnyTime;

    public bool Allows(CopilotSession s, DateTimeOffset now) =>
        (Projects is not { Length: > 0 } || Projects.Contains(s.Project ?? CopilotReport.Chats)) && (Sources is not { Length: > 0 } || Sources.Contains(s.Source)) &&
        (!s.Idle || s.Unread || IdleDays == AnyTime || IdleDays > 0 && (s.LastActive is not { } last || now - last < TimeSpan.FromDays(IdleDays)));

    public static string[]? Toggle(string[]? chosen, string item)
    {
        var next = chosen?.Contains(item) == true ? chosen.Where(c => c != item).ToArray() : [.. chosen ?? [], item];
        return next.Length > 0 ? next : null;
    }
}

public sealed record HiddenItem(string Key, CopilotSession? Session, CopilotSession[] Sessions)
{
    public int Waiting => Sessions.Count(s => s.NeedsInput);
}

// Archived leaves out sessions the app doesn't say this about.
public sealed record AppSidebar(IReadOnlySet<string> Unread, IReadOnlyDictionary<string, string> Names, IReadOnlyDictionary<string, bool> Archived)
{
    public IReadOnlyDictionary<string, string> Parents { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, CopilotFacts> Facts { get; init; } = new Dictionary<string, CopilotFacts>();
    public IReadOnlyDictionary<string, CopilotModel> Models { get; init; } = new Dictionary<string, CopilotModel>();
    public IReadOnlyDictionary<string, PullRequest> Pulls { get; init; } = new Dictionary<string, PullRequest>();
    public IReadOnlyDictionary<string, DateTimeOffset> Used { get; init; } = new Dictionary<string, DateTimeOffset>();
    public IReadOnlyDictionary<string, string> Colors { get; init; } = new Dictionary<string, string>();
    public IReadOnlySet<string> Projects { get; init; } = new HashSet<string>();
    public IReadOnlyDictionary<string, ProjectLook> Looks { get; init; } = new Dictionary<string, ProjectLook>();

    // The app saves a color for the project's ID, but sessions know only its name.
    public static IReadOnlyDictionary<string, string> ProjectColors(string saved, IReadOnlyDictionary<string, string> projects)
    {
        var colors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (JsonNode.Parse(saved)?["state"]?["projectColors"] is JsonObject chosen)
                foreach (var (id, color) in chosen)
                    if (projects.TryGetValue(id, out var name) && color?.GetValue<string>() is { Length: > 0 } text) colors.TryAdd(name, char.ToUpperInvariant(text[0]) + text[1..]);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        return colors;
    }

    public static AppSidebar Empty { get; } = new(new HashSet<string>(), new Dictionary<string, string>(), new Dictionary<string, bool>());
}

public sealed record TerminalLook(string? Title, bool Front);

public sealed record CopilotReport(CopilotSession[] Sessions)
{
    // Shared lists the app's own projects, sessions that coordinate others in any folder. The invisible mark keeps it apart from a folder called Projects.
    public const string Shared = "Projects\u200B", Chats = "Chats";
    private const string Unnamed = "New session";
    private static readonly TimeSpan Recent = TimeSpan.FromDays(7);

    public bool Closed { get; init; }
    public IReadOnlyDictionary<string, string> Colors { get; init; } = AppSidebar.Empty.Colors;
    public int Urgent => Sessions.Count(s => s.NeedsInput || s.Failed);

    public static CopilotReport Read(IEnumerable<SavedSession> found, DateTimeOffset now, AppSidebar? sidebar = null, bool closed = false)
    {
        sidebar ??= AppSidebar.Empty;
        // A copied .copilot folder, such as one in WSL, has the same sessions again.
        var all = found.GroupBy(s => s.Id).Select(same => same.MaxBy(s => s.Open)!).ToArray();
        closed &= !all.Any(s => s is { Source: "app", Open: true });
        var sessions = new List<CopilotSession>();
        foreach (var known in all)
        {
            // The app lists closed sessions until they are archived. When it doesn't say, show recent ones.
            bool listed = known.Source == "app" && !closed && (sidebar.Archived.TryGetValue(known.Id, out bool archived) ? !archived : now - known.Updated <= Recent);
            if (!known.Open && !listed) continue;
            var doing = known.Activity ?? new("idle");
            var facts = doing.Facts with { Branch = Text(known.Branch) };
            if (doing.Model != null && sidebar.Models.TryGetValue(doing.Model, out var model))
                facts = facts with { Model = model.Name, Effort = facts.Effort ?? model.Effort, ContextSize = doing.LongContext ? model.LargestContext : 0 };
            var session = new CopilotSession(known.Id, known.Source, doing.State, Text(known.Name) ?? Unnamed, doing.Reason, Text(known.Project), doing.Parent, doing.Since, facts,
                doing.Finished > known.Updated ? doing.Finished : known.Updated, known.Distro, Process: known.Distro == null ? known.Process : known.Terminal)
            {
                Terminal = known.Source == "app" ? null : $"{known.Source} {known.Distro} {known.Process}",
                Finished = doing.Finished, Agents = doing.Agents, Shells = doing.Shells, Schedules = doing.Schedules, NextRun = doing.NextRun
            };
            bool project = sidebar.Projects.Contains(session.Id);
            sessions.Add(session.Source != "app" ? session : session with
            {
                Project = project ? Shared : session.Project, Look = project ? sidebar.Looks.GetValueOrDefault(session.Id) : null,
                Unread = sidebar.Unread.Contains(session.Id), Name = Text(sidebar.Names.GetValueOrDefault(session.Id)) ?? session.Name,
                Parent = project ? null : sidebar.Parents.GetValueOrDefault(session.Id) ?? session.Parent, Pull = sidebar.Pulls.GetValueOrDefault(session.Id),
                Facts = sidebar.Facts.TryGetValue(session.Id, out var last) ? facts.Or(last) : facts,
                LastActive = sidebar.Used.TryGetValue(session.Id, out var used) ? used : session.LastActive
            });
        }
        return new(sessions.ToArray()) { Closed = closed, Colors = sidebar.Colors };
    }

    // The CLI doesn't say which session is on screen, but the terminal's title starts with its name.
    public CopilotReport InTerminals(Func<CopilotSession, TerminalLook?> look, IDictionary<string, DateTimeOffset> seen, DateTimeOffset start, DateTimeOffset now)
    {
        bool News(CopilotSession s) => s.Idle && s.Finished > (seen.TryGetValue(s.Id, out var at) ? at : start);
        var known = Sessions.ToDictionary(s => s.Id);
        foreach (var same in Sessions.Where(s => s.Terminal != null).GroupBy(s => s.Terminal).Select(g => g.ToArray()))
        {
            if (same.Length == 1 && !News(same[0])) continue;
            var view = look(same[0]);
            var shown = same.Length == 1 ? same[0] : OnScreen(same, view?.Title);
            if (view is { Front: true } && shown != null) seen[shown.Id] = now;
            foreach (var session in same)
                known[session.Id] = session with
                {
                    Unread = view != null && News(session), Behind = shown != null && shown.Id != session.Id ? shown.Name : null
                };
        }
        return this with { Sessions = Sessions.Select(s => known[s.Id]).ToArray() };
    }

    private static CopilotSession? OnScreen(CopilotSession[] same, string? title)
    {
        var matches = same.Where(s => s.Name == Unnamed ? title == "GitHub Copilot" : title?.StartsWith(s.Name + " - ", StringComparison.Ordinal) == true).ToArray();
        return matches is [var only] ? only : null;
    }

    public CopilotReport Only(CopilotFilter filter, DateTimeOffset now)
    {
        var keep = Sessions.Where(s => filter.Allows(s, now)).Select(s => s.Id).ToHashSet();
        // What a project coordinates is part of it, and stays under it.
        foreach (var (_, rows) in Projects().Where(p => p.Project == Shared))
        {
            var above = new List<string>();
            foreach (var (session, depth) in rows)
            {
                above.RemoveRange(depth, above.Count - depth);
                above.Add(session.Id);
                if (keep.Contains(session.Id) || filter.Allows(session with { Project = Shared }, now)) keep.UnionWith(above);
            }
        }
        return new(Sessions.Where(s => keep.Contains(s.Id)).ToArray());
    }

    public (CopilotReport Left, HiddenItem[] Hidden) Without(IReadOnlySet<string> hidden)
    {
        if (hidden.Count == 0) return (this, []);
        var listed = Sessions.Select(s => s.Id).ToHashSet();
        var items = new List<HiddenItem>();
        foreach (var (project, rows) in Projects())
        {
            if (hidden.Contains(project))
            {
                items.Add(new(project, null, rows.Select(r => r.Session).ToArray()));
                continue;
            }
            for (int i = 0; i < rows.Length; i++)
            {
                var (session, depth) = rows[i];
                // A hidden coordinator that was archived still hides the sessions it started.
                string? key = hidden.Contains(session.Id) ? session.Id : session.Parent is { } parent && !listed.Contains(parent) && hidden.Contains(parent) ? parent : null;
                if (key == null) continue;
                var nested = rows.Skip(i + 1).TakeWhile(r => r.Depth > depth).Select(r => r.Session).ToArray();
                items.Add(new(key, session, [session, .. nested]));
                i += nested.Length;
            }
        }
        var gone = items.SelectMany(item => item.Sessions).Select(s => s.Id).ToHashSet();
        return (new(Sessions.Where(s => !gone.Contains(s.Id)).ToArray()), items.ToArray());
    }

    public static CopilotReport Sample(DateTimeOffset now)
    {
        CopilotSession New(int id, string source, string state, string name, string project, int minutes, string? reason = null, int? parent = null) =>
            new(id.ToString(), source, state, name, reason, project, parent?.ToString(), now.AddMinutes(-minutes), Distro: source == "wsl" ? "Ubuntu" : null,
                Facts: new("main", "Example model", "high", "interactive", 40_000 * id, 400_000));
        return new([New(1, "app", "working", "Ship the new checkout", "storefront", 31), New(2, "app", "waiting", "Add saved cards", "storefront", 4, "plan", 1),
            New(3, "app", "idle", "Build the address form", "storefront", 50, parent: 1) with { Unread = true, LastActive = now.AddMinutes(-50), Pull = new(214, "merged") }, New(4, "windows", "working", "Fix flaky checkout test", "storefront", 12),
            New(5, "wsl", "waiting", "Migrate refunds to v2", "payments-api", 2, "question"), New(6, "wsl", "working", "Load test refunds", "payments-api", 8)]);
    }

    public IEnumerable<(string Project, (CopilotSession Session, int Depth)[] Rows)> Projects()
    {
        // Active sessions rank equally, so rows keep their places while they work.
        static DateTimeOffset Rank(CopilotSession s) => s.Active ? DateTimeOffset.MaxValue : s.LastActive ?? DateTimeOffset.MaxValue;
        string project = "";
        return Nest(Sessions.OrderByDescending(Rank).ThenByDescending(s => s.NeedsInput).ThenBy(s => s.Project, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Name).ToArray())
            // A worker stays with its coordinator even when it runs in another project.
            .Select(row => (Project: project = row.Depth == 0 ? row.Session.Project ?? Chats : project, Row: row)).ToArray()
            .GroupBy(r => r.Project, r => r.Row).OrderBy(g => Place(g.Key)).Select(g => (g.Key, g.ToArray()));
    }

    public static int Place(string project) => project switch { Shared => 0, Chats => 1, _ => 2 };

    public static (CopilotSession Session, int Depth)[] Nest(IReadOnlyList<CopilotSession> listed)
    {
        var known = listed.ToDictionary(s => s.Id);
        var workers = listed.Where(s => s.Parent != null).ToLookup(s => s.Parent!);
        var placed = new HashSet<string>();
        IEnumerable<(CopilotSession, int)> Branch(CopilotSession session, int depth) => !placed.Add(session.Id) ? [] :
            workers[session.Id].SelectMany(s => Branch(s, depth + 1)).Prepend((session, depth));
        CopilotSession Top(CopilotSession session)
        {
            // Parent links can form a loop.
            var top = session;
            var seen = new HashSet<string> { session.Id };
            while (top.Parent is { } parent && known.TryGetValue(parent, out var above) && seen.Add(parent)) top = above;
            return top.Parent == session.Id ? session : top;
        }
        return listed.SelectMany(s => Branch(Top(s), 0)).ToArray();
    }

    public static (CopilotSession Session, int Depth)[] Focus((CopilotSession Session, int Depth)[] rows, int least, IReadOnlySet<string>? also = null)
    {
        var keep = Enumerable.Range(0, rows.Length).Where(i => rows[i].Session.Active || rows[i].Session.Unread || rows[i].Session.Source != "app" || also?.Contains(rows[i].Session.Id) == true).ToHashSet();
        keep.UnionWith(Enumerable.Range(0, rows.Length).Where(i => !keep.Contains(i))
            .OrderByDescending(i => rows[i].Session.LastActive ?? DateTimeOffset.MaxValue).Take(least - keep.Count).ToArray());
        var above = new List<int>();
        for (int i = 0; i < rows.Length; i++)
        {
            above.RemoveRange(rows[i].Depth, above.Count - rows[i].Depth);
            above.Add(i);
            if (keep.Contains(i)) keep.UnionWith(above);
        }
        return rows.Length - keep.Count < 2 ? rows : rows.Where((_, i) => keep.Contains(i)).ToArray();
    }

    public CopilotSession[] Pressing() => Sessions.Where(s => s.Active && !s.Working || s.Done)
        .OrderByDescending(s => s.NeedsInput).ThenByDescending(s => s.Failed).ThenByDescending(s => s.LastActive ?? s.Since).ThenBy(s => s.Name).ToArray();

    public static List<string> Counts(IReadOnlyCollection<CopilotSession> sessions)
    {
        var counts = new List<string>();
        void Add(string what, Func<CopilotSession, bool> matches) { if (sessions.Count(matches) is > 0 and var count) counts.Add($"{count} {what}"); }
        if (sessions.Count(s => s.NeedsInput) is > 0 and var waiting) counts.Add(NeedInput(waiting));
        Add("failed", s => s.Failed);
        Add("working", s => s.Working);
        Add("unread", s => s.Done);
        Add("unknown", s => s.Unknown);
        return counts;
    }

    public static string NeedInput(int count) => count == 1 ? "1 needs input" : $"{count} need input";

    public string? Workers(string id)
    {
        var workers = Sessions.Where(s => s.Parent == id && s.Id != id).ToArray();
        int idle = workers.Count(s => s.Idle && !s.Unread);
        return workers.Length == 0 ? null : string.Join(", ", idle > 0 ? [.. Counts(workers), $"{idle} idle"] : Counts(workers));
    }

    // Workers that report to a coordinator in the background are not unread. The app saves both lists together, so one alone can't be trusted.
    public static HashSet<string> Unread(string unread, string background)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(unread) is { } ids && JsonSerializer.Deserialize<Dictionary<string, string>>(background) is { } quiet ? ids.Except(quiet.Keys).ToHashSet() : [];
        }
        catch (JsonException) { return []; }
    }

    private static string? Text(string? value)
    {
        value = value == null ? "" : string.Concat(value.Where(c => !char.IsControl(c))).Trim();
        return value.Length == 0 ? null : value.Length <= 80 ? value : value[..79] + "…";
    }
}
