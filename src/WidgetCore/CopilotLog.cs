using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WidgetCore;

public sealed record CopilotActivity(string State, string? Reason = null, DateTimeOffset? Since = null, DateTimeOffset? Finished = null)
{
    public CopilotFacts Facts { get; init; } = new();
    public string? Model { get; init; }
    public bool LongContext { get; init; }
    public string? Parent { get; init; }
    public int Agents { get; init; }
    public int Shells { get; init; }
    public int Schedules { get; init; }
    public DateTimeOffset? NextRun { get; init; }
}

// The Copilot SDK describes these events: https://github.com/github/copilot-sdk
// Keep only states, counts and times, never what was said.
public sealed class CopilotLog(string file)
{
    private sealed record Plan(DateTimeOffset Created, TimeSpan? Every, DateTimeOffset? At);

    private static readonly HashSet<string> Used =
    [
        "session.start", "session.resume", "session.shutdown", "session.model_change", "session.mode_changed", "session.error", "session.usage_record",
        "session.usage_checkpoint", "session.compaction_complete", "session.schedule_created", "session.schedule_rearmed", "session.schedule_cancelled",
        "user.message", "assistant.turn_start", "assistant.message", "assistant.turn_end", "abort", "permission.requested", "permission.completed",
        "tool.execution_start", "tool.execution_complete", "system.notification", "subagent.started", "subagent.completed", "subagent.failed"
    ];
    private static readonly ConcurrentDictionary<(string? Model, bool Long), long> limits = new();

    private readonly Dictionary<string, string> waiting = [];
    private readonly HashSet<string> agents = [], shells = [];
    private readonly Dictionary<string, DateTimeOffset> servers = [];
    private readonly Dictionary<string, Plan> plans = [];
    private long position, tokens, counted, sent;
    private bool begun, foreign, busy, failed, more, parented, large;
    private string? model, title, effort, mode, parent, state, reason;
    private DateTimeOffset last;
    private DateTimeOffset? since, finished;

    public bool Update()
    {
        long length = new FileInfo(file).Length;
        if (length == position) return false;
        if (length < position) Restart();
        Read(file, ref position, Take);
        return true;
    }

    internal static void Read(string file, ref long position, Action<ReadOnlyMemory<byte>> take)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        stream.Position = position;
        var buffer = new byte[Math.Clamp(stream.Length - position, 1, 1 << 20)];
        for (int held = 0, read; (read = stream.Read(buffer, held, buffer.Length - held)) > 0;)
        {
            int start = 0, size = held + read;
            for (int end; (end = Array.IndexOf(buffer, (byte)'\n', start, size - start)) >= 0; start = end + 1) take(buffer.AsMemory(start, end - start));
            position += start;
            // The last line can still be incomplete.
            held = size - start;
            Array.Copy(buffer, start, buffer, 0, held);
            if (held == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
        }
    }

    private bool Quiet(DateTimeOffset opened) => !begun || last < opened;

    // Since when the log says nothing although Copilot may be asking something.
    public DateTimeOffset? Still(DateTimeOffset opened, DateTimeOffset now) =>
        Quiet(opened) ? opened : state == "working" && now - last > TimeSpan.FromSeconds(1) ? last : null;

    // Since when a tool from an MCP server runs. Only then can one ask something.
    public DateTimeOffset? Server => servers.Count > 0 ? servers.Values.Min() : null;

    public CopilotActivity? Activity(DateTimeOffset opened, DateTimeOffset now)
    {
        if (!begun) return null;
        if (foreign) return new("unknown");
        var next = plans.Values.Select(p => p.Every is { Ticks: > 0 } every ? p.Created + every * Math.Ceiling(Math.Max(1, (now - p.Created) / every)) : p.At).ToArray();
        // A crash or power loss leaves no end in the log.
        bool over = Quiet(opened);
        long limit = tokens > 0 && counted > 0 ? counted : limits.GetValueOrDefault((model, large));
        return new(over ? "idle" : state ?? "idle", over ? null : reason, over ? null : since, finished)
        {
            Facts = new(null, title ?? (model == null ? null : CopilotFacts.ModelName(model)), effort, mode ?? "interactive", tokens, limit),
            Model = model, LongContext = large, Parent = parent, Agents = over ? 0 : agents.Count, Shells = over ? 0 : shells.Count,
            Schedules = next.Count(at => !(at < now)), NextRun = next.Where(at => at >= now).Min()
        };
    }

    private void Restart()
    {
        position = tokens = counted = sent = 0;
        begun = foreign = busy = failed = more = parented = large = false;
        model = title = effort = mode = parent = state = reason = null;
        since = finished = null;
        plans.Clear();
        Rest();
    }

    private void Rest()
    {
        busy = false;
        waiting.Clear();
        agents.Clear();
        shells.Clear();
        servers.Clear();
    }

    private void Take(ReadOnlyMemory<byte> line)
    {
        // The type comes first, so unused lines need no parsing.
        var start = "{\"type\":\""u8;
        if (line.Span.StartsWith(start) && line.Span[start.Length..].IndexOf((byte)'"') is > 0 and var length &&
            !Used.Contains(Encoding.UTF8.GetString(line.Span.Slice(start.Length, length)))) return;
        try
        {
            using var json = JsonDocument.Parse(line);
            if (Text(json.RootElement, "type") is { } type && Used.Contains(type) && json.RootElement.TryGetProperty("data", out var data) && Time(json.RootElement, "timestamp") is { } at)
                Take(type, data, Text(json.RootElement, "agentId") == null, at);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { }
    }

    private void Take(string type, JsonElement data, bool main, DateTimeOffset at)
    {
        begun = true;
        last = at;
        switch (type)
        {
            case "session.start":
                foreign = Number(data, "version") is not 1;
                Choose(data, "selectedModel");
                break;
            case "session.resume":
                Rest();
                failed = false;
                Choose(data, "selectedModel");
                break;
            case "session.shutdown":
                Rest();
                Count(Number(data, "currentTokens"));
                break;
            case "session.model_change" when main: Choose(data, "newModel"); break;
            case "session.mode_changed": mode = Text(data, "newMode"); break;
            // A mistyped command logs an error too.
            case "session.error" when main: failed = busy; break;
            case "session.usage_record" when Child(data, "usage") is { } usage && Text(usage, "model") == model:
                title = Text(usage, "modelDisplayName") ?? title;
                long input = Number(usage, "inputTokens") ?? 0;
                if (tokens > 0) tokens += Math.Max(0, input - sent);
                sent = input;
                break;
            case "session.usage_checkpoint": Finish(at); break;
            case "session.compaction_complete": Count(Number(data, "postCompactionTokens")); break;
            case "session.schedule_created":
                plans[Id(data)] = new(at, Number(data, "intervalMs") is > 0 and < 10_000_000_000_000 and var wait ? TimeSpan.FromMilliseconds(wait) : null, Time(data, "at"));
                break;
            case "session.schedule_rearmed" when plans.TryGetValue(Id(data), out var plan): plans[Id(data)] = plan with { Every = null, At = Time(data, "nextRunAt") }; break;
            case "session.schedule_cancelled": plans.Remove(Id(data)); break;
            // Copilot adds user messages of its own. Only those from a person or another session start work.
            case "user.message" when main && (Text(data, "source") is not { } source || source.StartsWith("agent-", StringComparison.Ordinal)):
                if (!parented) parent = Text(data, "source") is { Length: 42 } sender && Guid.TryParse(sender[6..], out _) ? sender[6..] : null;
                parented = true;
                Begin();
                break;
            case "assistant.turn_start" when main:
                Begin();
                mode = Text(data, "agentMode") ?? mode;
                break;
            case "assistant.message" when main: more = data.TryGetProperty("toolRequests", out var asked) && asked.ValueKind == JsonValueKind.Array && asked.GetArrayLength() > 0; break;
            case "assistant.turn_end" when main && !more: Finish(at); break;
            case "abort" when main:
                busy = false;
                waiting.Clear();
                break;
            case "permission.requested": waiting[Text(data, "requestId") ?? ""] = "approval"; break;
            case "permission.completed": waiting.Remove(Text(data, "requestId") ?? ""); break;
            case "tool.execution_start":
                string tool = Text(data, "toolName") ?? "";
                if (tool is "ask_user" or "exit_plan_mode") waiting[Text(data, "toolCallId") ?? ""] = tool == "ask_user" ? "question" : "plan";
                else if (tool.StartsWith("stop_", StringComparison.Ordinal) && Child(data, "arguments") is { } arguments) shells.Remove(Text(arguments, "shellId") ?? "");
                if (Text(data, "mcpServerName") != null) servers[Text(data, "toolCallId") ?? ""] = at;
                break;
            case "tool.execution_complete":
                waiting.Remove(Text(data, "toolCallId") ?? "");
                servers.Remove(Text(data, "toolCallId") ?? "");
                var telemetry = Child(data, "toolTelemetry");
                if (main && telemetry is { } measured && Child(measured, "metrics") is { } metrics && Number(metrics, "context_token_limit") is > 0 and var most)
                {
                    counted = most;
                    limits[(model, large)] = most;
                    Count(Number(metrics, "context_current_tokens"));
                }
                if (main && Child(data, "result") is { } result && Child(result, "structuredContent") is { } content && Text(content, "shellId") is { } shell)
                {
                    string said = Text(result, "content") ?? "";
                    bool detached = telemetry is { } about && Child(about, "properties") is { } traits && Text(traits, "detached") == "true";
                    if (said.StartsWith("<command started in background", StringComparison.Ordinal) && !detached) shells.Add(shell);
                    else if (said.Contains("completed with exit code", StringComparison.Ordinal)) shells.Remove(shell);
                }
                break;
            case "system.notification" when Child(data, "kind") is { } kind && Text(kind, "type") == "shell_completed": shells.Remove(Text(kind, "shellId") ?? ""); break;
            case "subagent.started": agents.Add(Text(data, "toolCallId") ?? ""); break;
            case "subagent.completed" or "subagent.failed": agents.Remove(Text(data, "toolCallId") ?? ""); break;
        }

        string? why = new[] { "plan", "question", "approval" }.FirstOrDefault(waiting.ContainsValue);
        string doing = why != null ? "waiting" : busy || agents.Count + shells.Count > 0 ? "working" : failed ? "failed" : "idle";
        if (doing != state || why != reason) since = at;
        (state, reason) = (doing, why);
    }

    private void Begin()
    {
        busy = true;
        failed = more = false;
    }

    private void Finish(DateTimeOffset at)
    {
        if (busy) finished = at;
        busy = false;
    }

    private void Choose(JsonElement data, string name)
    {
        if (Text(data, name) is { } chosen && chosen != model)
        {
            model = chosen;
            title = null;
            counted = 0;
        }
        effort = Text(data, "reasoningEffort") ?? effort;
        if (data.TryGetProperty("contextTier", out _)) large = Text(data, "contextTier") == "long_context";
    }

    private void Count(long? size)
    {
        if (size is > 0) tokens = size.Value;
    }

    private static JsonElement? Child(JsonElement data, string name) => data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

    private static string? Text(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static long? Number(JsonElement data, string name) =>
        data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && Math.Abs(number) < 1e15 ? (long)number : null;

    private static string Id(JsonElement data) => data.TryGetProperty("id", out var id) ? id.ToString() : "";

    private static DateTimeOffset? Time(JsonElement data, string name) => Number(data, name) is > 0 and < 253_402_300_800_000 and var stamp ? DateTimeOffset.FromUnixTimeMilliseconds(stamp)
        : DateTimeOffset.TryParse(Text(data, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;
}
