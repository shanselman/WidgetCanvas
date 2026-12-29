using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WidgetCore;

// The app saves what an MCP server asks only in its own log, beside each change its sidebar shows.
// Keep only which sessions wait, never what was said.
public sealed partial class CopilotAppLog(string home, Func<int, DateTimeOffset, bool> isRunning)
{
    private readonly Dictionary<string, DateTimeOffset> asked = [];
    private string? file;
    private long position;
    private bool complete;

    // Since when a session waits for an answer to an MCP server.
    public DateTimeOffset? Asked(string session)
    {
        try { Update(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return asked.TryGetValue(session, out var since) ? since : null;
    }

    private void Update()
    {
        // Each start of the app has its own log. A full one is renamed to github-app.<process>.<number>.log.
        string? latest = Directory.EnumerateFiles(Path.Combine(home, "logs"), "github-app.*.log")
            .Where(f => Path.GetFileName(f).Split('.') is [_, var id, _] && int.TryParse(id, out int process) && isRunning(process, File.GetCreationTimeUtc(f))).MaxBy(File.GetLastWriteTimeUtc);
        long length = latest == null ? 0 : new FileInfo(latest).Length;
        if (latest != file || length < position)
        {
            (file, position) = (latest, 0);
            asked.Clear();
            complete = false;
        }
        if (length > position) CopilotLog.Read(file!, ref position, Take);
    }

    private void Take(ReadOnlyMemory<byte> line)
    {
        bool change = line.Span.IndexOf("[session-activity] activity "u8) >= 0;
        if (!change && line.Span.IndexOf("Forwarding elicitation to frontend "u8) < 0) return;
        var said = (change ? Change() : Question()).Match(Encoding.UTF8.GetString(line.Span));
        if (!said.Success || !DateTimeOffset.TryParse(said.Groups["at"].Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)) return;
        string session = said.Groups["session"].Value;
        if (!change)
        {
            // While the app is minimized, it notes changes late, but not this. Without any changes, the log wouldn't say when the question ends.
            if (complete) asked[session] = at;
            return;
        }
        complete = true;
        if (said.Groups["state"].Value != "waiting")
        {
            if (asked.TryGetValue(session, out var since) && at >= since) asked.Remove(session);
        }
        else if (said.Groups["cause"].Value == "elicitation_request") asked[session] = at;
    }

    // Anchored, because other lines can quote a conversation.
    [GeneratedRegex("""^\S+ +INFO (?:\w+\{[^{}]*\}:)* *github_app::session_activity: \[session-activity\] activity session_id=(?<session>\S+) state=\w+->(?<state>\w+) .*?\bcause=(?<cause>\S+) .*?\bfrontend_timestamp=(?<at>\S+)""")]
    private static partial Regex Change();

    [GeneratedRegex("""^(?<at>\S+) +INFO (?:\w+\{[^{}]*\}:)* *github_app_session::interactions: Forwarding elicitation to frontend session_id=(?<session>\S+)""")]
    private static partial Regex Question();
}
