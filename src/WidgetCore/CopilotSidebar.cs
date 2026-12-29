using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace WidgetCore;

// The app has no public API for this, so read its local database without writing to it.
// An update can rename or drop any part, so ask for each fact on its own. One that is gone has no rows.
public sealed class CopilotSidebar(string home)
{
    private readonly string file = Path.Combine(home, "data.db");
    private (DateTime Read, AppSidebar Value) sidebar = (default, AppSidebar.Empty);
    private (DateTime Read, AppTheme Value) theme = (default, new());

    public AppSidebar Current() => Latest(ref sidebar, Read);

    public AppTheme Theme() => Latest(ref theme, database => AppTheme.Read(Rows(database, """
        SELECT name, value FROM user_settings WHERE deleted = 0 AND name IN
            ('appearance.theme.name', 'appearance.theme.mode', 'appearance.theme.highContrast', 'appearance.theme.colorVisionProfile')
        """)));

    private T Latest<T>(ref (DateTime Read, T Value) known, Func<nint, T> read)
    {
        var changed = new[] { file, file + "-wal" }.Max(File.GetLastWriteTimeUtc);
        if (changed == known.Read) return known.Value;
        nint database = Open();
        try { known = (changed, read(database)); }
        catch (TimeoutException) { } // The app is writing. Look again next time.
        finally { sqlite3_close_v2(database); }
        return known.Value;
    }

    private nint Open()
    {
        const int readOnly = 1, asUri = 0x40;
        // While the app is closed there is no log beside the database. Opening it as immutable then creates none.
        var (name, how) = File.Exists(file + "-wal") ? (file, readOnly) : ($"file:{Uri.EscapeDataString(file)}?immutable=1", readOnly | asUri);
        if (sqlite3_open_v2(Utf8(name), out nint database, how, 0) == 0) sqlite3_busy_timeout(database, 250);
        return database;
    }

    private static AppSidebar Read(nint database)
    {
        // The first answer that isn't empty counts.
        Dictionary<string, string> Map(params string[] questions) => questions.SelectMany(sql => Rows(database, sql))
            .Where(r => r.First.Length > 0 && r.Second.Length > 0).DistinctBy(r => r.First).ToDictionary(r => r.First, r => r.Second);
        string Saved(string key, string column = "value") => Rows(database, $"SELECT {column}, '' FROM app_state WHERE key = '{key}'").FirstOrDefault().First ?? "";

        var used = new Dictionary<string, DateTimeOffset>();
        foreach (var (id, text) in Map("SELECT id, updated_at FROM sessions"))
            if (Time(text) is { } at) used[id] = at;

        var unread = CopilotReport.Unread(Saved("workspace-unread"), Saved("workspace-background-unread-sources"));
        // The app leaves behind what it no longer uses, and nothing would clear those marks.
        if (used.Values.DefaultIfEmpty().Max() - Time(Saved("workspace-unread", "updated_at")) > TimeSpan.FromDays(7)) unread = [];
        // Unread project sessions are listed by workspace, chats by session.
        foreach (var (workspace, session) in Map("SELECT id, session_id FROM workspaces"))
            if (unread.Contains(workspace)) unread.Add(session);

        // Only workspaces say whether a project session is archived.
        var archived = new Dictionary<string, bool>();
        foreach (var (id, text) in Rows(database, "SELECT session_id, coalesce(archived_at, 'no') FROM workspaces").Concat(Rows(database,
            "SELECT id, coalesce(archived_at, 'no') FROM sessions WHERE id NOT IN (SELECT session_id FROM workspaces WHERE session_id IS NOT NULL)")))
            if (text == "no" || Time(text) != null) archived[id] = text != "no";

        // A pull request the session created replaces the one it started from.
        static string Pull(string kind) => $"{kind}_pr_number || ' ' || CASE WHEN {kind}_pr_merged_at IS NOT NULL THEN 'merged' ELSE lower(coalesce({kind}_pr_state, 'open')) END";
        var pulls = new Dictionary<string, PullRequest>();
        foreach (var (id, text) in Map($"SELECT session_id, coalesce({Pull("created")}, {Pull("source")}) FROM workspaces"))
            if (PullRequest.Parse(text) is { } pull) pulls[id] = pull;

        var models = CopilotModel.Read(Saved("copilot-available-models-v2"));
        var modes = Map("SELECT id, coalesce(nullif(mode, ''), 'interactive') FROM sessions");
        var tiers = Map("SELECT id, context_tier FROM sessions");
        // Without its effort or context, a model would seem to use the default and none.
        var details = Map("""
            SELECT id, coalesce(model, '') || '|' || coalesce(reasoning_effort, '') || '|' || coalesce(context_current_tokens, 0) || '|' || coalesce(context_input_token_limit, 0) FROM sessions
            """);
        CopilotFacts Facts(string id)
        {
            var mode = modes.GetValueOrDefault(id);
            if (details.GetValueOrDefault(id)?.Split('|') is not [var name, var effort, var tokens, var most] || !long.TryParse(tokens, out long now) || !long.TryParse(most, out long limit)) return new(Mode: mode);
            var model = models.GetValueOrDefault(name);
            return new(null, model?.Name ?? CopilotFacts.ModelName(name), effort.Length > 0 ? effort : model?.Effort, mode, now, limit, tiers.GetValueOrDefault(id) == "long_context" ? model?.LargestContext ?? 0 : 0);
        }

        var parents = Map("""
            SELECT child.session_id, parent.session_id FROM workspace_parent_links
            JOIN workspaces child ON child.id = child_workspace_id JOIN workspaces parent ON parent.id = parent_workspace_id
            """, "SELECT session_id, parent_session_id FROM chat_parent_links");
        // A project has no workspace, so those links leave out the sessions it coordinates.
        var projects = Map("SELECT id, session_type FROM sessions WHERE session_type = 'agent'").Keys.ToHashSet();
        foreach (var (id, project) in Map("SELECT session_id, coordinating_creator_session_id FROM workspaces", "SELECT session_id, coordinating_creator_session_id FROM chat_parent_links"))
            if (projects.Contains(project)) parents[id] = project;

        // Renaming a session in the app doesn't change the session's own files.
        return new(unread, Map("SELECT session_id, name FROM workspaces", "SELECT id, title FROM sessions"), archived)
        {
            Projects = projects, Looks = ProjectLook.Read(Saved("agent-visual-identities")), Parents = parents,
            Colors = AppSidebar.ProjectColors(Saved("project-order"), Map("SELECT id, coalesce(nullif(github_repo, ''), name) FROM projects")),
            Used = used, Pulls = pulls, Models = models, Facts = modes.Keys.Union(details.Keys).ToDictionary(id => id, Facts)
        };
    }

    private static DateTimeOffset? Time(string text) => DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    private static List<(string First, string Second)> Rows(nint database, string sql)
    {
        const int busy = 5, locked = 6, row = 100;
        var rows = new List<(string, string)>();
        int result = sqlite3_prepare_v2(database, Utf8(sql), -1, out nint statement, 0);
        if (result == 0)
            while ((result = sqlite3_step(statement)) == row)
                rows.Add((Marshal.PtrToStringUTF8(sqlite3_column_text(statement, 0)) ?? "", Marshal.PtrToStringUTF8(sqlite3_column_text(statement, 1)) ?? ""));
        sqlite3_finalize(statement);
        return result is busy or locked ? throw new TimeoutException("The app's database is busy.") : rows;
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + '\0');

    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_open_v2(byte[] file, out nint database, int flags, nint module);
    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_busy_timeout(nint database, int milliseconds);
    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_prepare_v2(nint database, byte[] sql, int length, out nint statement, nint rest);
    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_step(nint statement);
    [DllImport("winsqlite3.dll")]
    private static extern nint sqlite3_column_text(nint statement, int column);
    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_finalize(nint statement);
    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_close_v2(nint database);
}
