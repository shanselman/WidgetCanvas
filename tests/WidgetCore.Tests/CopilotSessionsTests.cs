using System.Runtime.InteropServices;
using System.Text.Json;
using WidgetCore;

namespace WidgetCore.Tests;

public sealed class CopilotSessionsTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-25T16:00:00Z");
    private readonly string folder = Directory.CreateTempSubdirectory("copilot-sessions").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private static string Id(int n) => $"00000000-0000-0000-0000-{n:000000000000}";

    private string Session(int id, string client = "github/cli", int open = 7, string name = "Named", string? place = null, string? last = null, params string[] log)
    {
        var path = Directory.CreateDirectory(Path.Combine(folder, "session-state", Id(id))).FullName;
        File.WriteAllText(Path.Combine(path, "workspace.yaml"),
            $"id: {Id(id)}\ncwd: {place ?? folder}\nrepository: octo/harbor\nclient_name: {client}\nlast_client_name: {last ?? client}\nname: {name}\nupdated_at: 2026-12-25T10:00:00.000Z\n");
        if (open != 0) File.WriteAllText(Path.Combine(path, $"inuse.{open}.lock"), "");
        if (open != 0) File.SetLastWriteTimeUtc(Path.Combine(path, $"inuse.{open}.lock"), Now.AddHours(-1).UtcDateTime);
        if (log.Length > 0) File.WriteAllLines(Path.Combine(path, "events.jsonl"), log);
        return Path.Combine(path, "events.jsonl");
    }

    private static string Event(string type, string data = "{}", double minutesAgo = 5, string? agent = null) =>
        $$"""{"type":"{{type}}","data":{{data}},"id":"x","timestamp":"{{Now.AddMinutes(-minutesAgo):O}}"{{(agent == null ? "" : $",\"agentId\":\"{agent}\"")}}}""";

    private static readonly string Begun = Event("session.start", """{"version":1,"selectedModel":"gpt-6.1-sol","reasoningEffort":"high","contextTier":null}""", 50),
        Asked = Event("user.message", """{"content":"secret"}""", 9), Turn = Event("assistant.turn_start", """{"agentMode":"plan"}""", 9),
        Tools = Event("assistant.message", """{"toolRequests":[{"name":"powershell"}]}""", 8), Said = Event("assistant.message", """{"toolRequests":[]}""", 4),
        TurnEnd = Event("assistant.turn_end", minutesAgo: 3), Checkpoint = Event("session.usage_checkpoint", minutesAgo: 3);

    private CopilotActivity? Follow(params string[] log)
    {
        var follow = new CopilotLog(Session(1, log: log));
        follow.Update();
        return follow.Activity(Now.AddHours(-1), Now);
    }

    private string Doing(params string[] log) => Follow([Begun, .. log]) is { } a ? a.State + (a.Reason == null ? "" : " " + a.Reason) : "none";

    private static CopilotReport Read(SavedSession[] saved, AppSidebar? sidebar = null, bool closed = false) => CopilotReport.Read(saved, Now, sidebar, closed);

    private static SavedSession Saved(int id, string source, string? doing = null, int hoursAgo = 1, string? project = "Harbor") =>
        new(Id(id), source, "Saved " + id, project, "main", Now.AddHours(-hoursAgo), doing != null) { Activity = doing == null ? null : new(doing) };

    private static CopilotSession New(string id, string state = "idle", string? parent = null, string project = "Harbor", int hoursAgo = 1) =>
        new(id, "app", state, id, Project: project, Parent: parent, LastActive: Now.AddHours(-hoursAgo));

    private static string Ids(CopilotReport report) => string.Join(' ', report.Sessions.Select(s => int.TryParse(s.Id[^3..], out int n) ? $"{n}" : s.Id).Order());


    [Fact]
    public void ASessionWorksFromTheQuestionToTheLastWord()
    {
        Assert.Equal("idle", Doing());
        Assert.Equal("working", Doing(Asked));
        Assert.Equal("working", Doing(Asked, Turn, Tools, TurnEnd));
        Assert.Equal("idle", Doing(Asked, Turn, Tools, TurnEnd, Turn, Said, TurnEnd));
        Assert.Equal("idle", Doing(Asked, Turn, Tools, TurnEnd, Checkpoint));
        Assert.Equal("idle", Doing(Event("user.message", """{"source":"memory"}""")));
        Assert.Equal("working", Doing(Asked, Turn, Event("assistant.message", """{"toolRequests":[]}""", agent: "a"), Event("assistant.turn_end", agent: "a")));
    }

    [Theory]
    [InlineData("approval", "permission.requested", "permission.completed", """{"requestId":"r"}""")]
    [InlineData("question", "tool.execution_start", "tool.execution_complete", """{"toolCallId":"r","toolName":"ask_user"}""")]
    [InlineData("plan", "tool.execution_start", "tool.execution_complete", """{"toolCallId":"r","toolName":"exit_plan_mode"}""")]
    public void ASessionWaitsUntilItIsAnsweredOrStopped(string reason, string asks, string ends, string data)
    {
        string[] waiting = [Asked, Turn, Tools, Event(asks, data)];
        Assert.Equal("waiting " + reason, Doing(waiting));
        Assert.Equal("working", Doing([.. waiting, Event(ends, data)]));
        Assert.Equal("idle", Doing([.. waiting, Event("abort"), Event(ends, data), TurnEnd]));
        Assert.Equal("idle", Doing([.. waiting, Event("session.resume")]));
    }

    [Fact]
    public void WorkInTheBackgroundKeepsASessionWorking()
    {
        string shell = Event("tool.execution_complete", """{"toolCallId":"t","result":{"content":"<command started in background with shellId: 2>","structuredContent":{"shellId":"2"}}}""");
        Assert.Equal("working", Doing(Asked, Turn, shell, Said, TurnEnd));
        Assert.Equal(1, Follow(Begun, shell)!.Shells);
        Assert.Equal("idle", Doing(shell, Event("system.notification", """{"kind":{"type":"shell_completed","shellId":"2"}}""")));
        Assert.Equal("idle", Doing(shell, Event("tool.execution_start", """{"toolName":"stop_powershell","arguments":{"shellId":"2"}}""")));
        Assert.Equal("idle", Doing(shell.Replace("\"toolCallId\":\"t\"", "\"toolTelemetry\":{\"properties\":{\"detached\":\"true\"}}")));
        string agent = Event("subagent.started", """{"toolCallId":"a"}""", agent: "a");
        Assert.Equal(("working", 1), (Doing(agent), Follow(Begun, agent)!.Agents));
        Assert.Equal("idle", Doing(agent, Event("subagent.completed", """{"toolCallId":"a"}""", agent: "a")));
    }

    [Fact]
    public void OnlySomethingThatWasRunningCanFail()
    {
        Assert.Equal("idle", Doing(Event("session.error"))); // A mistyped command.
        Assert.Equal("failed", Doing(Asked, Turn, Event("session.error"), Checkpoint));
        Assert.Equal("working", Doing(Asked, Turn, Event("session.error"), Checkpoint, Asked));
    }

    [Fact]
    public void ALogKnowsSinceWhenAndWhatFinished()
    {
        var working = Follow(Begun, Asked, Turn, Tools)!;
        Assert.Equal((Now.AddMinutes(-9), null), (working.Since, working.Finished));
        Assert.Equal(Now.AddMinutes(-3), Follow(Begun, Asked, Turn, Said, TurnEnd, Checkpoint)!.Finished);
        Assert.Null(Follow(Begun, Asked, Turn, Event("abort"), Checkpoint)!.Finished);
        // After a power loss, a reopened session is no longer working.
        var log = new CopilotLog(Session(1, log: [Begun, Asked, Turn]));
        log.Update();
        Assert.Equal(("idle", "working"), (log.Activity(Now.AddMinutes(-1), Now)!.State, log.Activity(Now.AddMinutes(-20), Now)!.State));
    }

    [Fact]
    public void ALogIsFollowedAsItGrows()
    {
        string file = Session(1, log: [Begun, Asked]);
        var log = new CopilotLog(file);
        string State() => log.Activity(Now.AddHours(-1), Now)!.State;
        Assert.Equal((true, "working", false), (log.Update(), State(), log.Update()));
        string end = TurnEnd + "\n";
        File.AppendAllText(file, end[..20]);
        log.Update();
        Assert.Equal("working", State());
        File.AppendAllText(file, end[20..] + "not json\n");
        Assert.Equal((true, "idle"), (log.Update(), State()));
        File.WriteAllLines(file, [Begun]);
        Assert.Equal((true, "idle", (DateTimeOffset?)null), (log.Update(), State(), log.Activity(Now.AddHours(-1), Now)!.Finished));
    }

    [Fact]
    public void ALogThatChangedItsFormatIsNotGuessedAt()
    {
        Assert.Equal("unknown", Follow(Event("session.start", """{"version":2}"""), Asked)!.State);
        var session = Assert.Single(Read([Saved(1, "windows", "unknown")]).Sessions);
        Assert.Equal(("Status unknown", false, false), (session.Attention, session.Idle, session.Active));
        Assert.Contains("Update Widget Canvas", session.Hint);
        Assert.Null(new CopilotLog("").Activity(Now, Now));
    }

    [Fact]
    public void ALogTellsWhatASessionRunsOn()
    {
        string Ran(int size) => Event("tool.execution_complete", $$$"""{"toolTelemetry":{"metrics":{"context_token_limit":272000.0,"context_current_tokens":{{{size}}}.5}},"toolCallId":"t"}""");
        string Call(int input) => Event("session.usage_record", $$$"""{"usage":{"inputTokens":{{{input}}},"model":"gpt-6.1-sol","modelDisplayName":"GPT-6.1 Sol"}}""");
        var told = Follow(Begun, Turn, Call(9000), Ran(8000), Call(9500), Event("session.mode_changed", """{"newMode":"autopilot"}"""))!;
        Assert.Equal(new(null, "GPT-6.1 Sol", "high", "autopilot", 8500, 272_000), told.Facts);
        Assert.Equal(272_000, Follow(Begun)!.Facts.ContextLimit);
        var other = Follow(Begun, Ran(8000), Event("session.model_change", """{"newModel":"claude-opus-5.6","reasoningEffort":"max","contextTier":"long_context"}"""))!;
        Assert.Equal(("Claude Opus 5.6", "max", 0, true), (other.Facts.Model, other.Facts.Effort, other.Facts.ContextLimit, other.LongContext));
        Assert.Equal(5000, Follow(Begun, Ran(8000), Event("session.compaction_complete", """{"postCompactionTokens":5000}"""))!.Facts.ContextUsed);
    }

    [Fact]
    public void ALogTellsWhoStartedASessionAndWhatIsScheduled()
    {
        string sent = Event("user.message", $$"""{"source":"agent-{{Id(9)}}"}""");
        Assert.Equal((Id(9), null, null), (Follow(Begun, Event("user.message", """{"source":"system"}"""), sent)!.Parent, Follow(Begun, Asked, sent)!.Parent, Follow(Begun, Event("user.message", """{"source":"agent-workspace"}"""))!.Parent));
        string every = Event("session.schedule_created", """{"id":1,"intervalMs":1800000}""", 40), once = Event("session.schedule_created", $$"""{"id":2,"at":{{Now.AddMinutes(-1).ToUnixTimeMilliseconds()}}}""");
        var planned = Follow(Begun, every, once, Event("session.schedule_created", """{"id":3,"cron":"0 9 * * *"}"""))!;
        Assert.Equal((2, Now.AddMinutes(20)), (planned.Schedules, planned.NextRun)); // The one-time prompt already ran.
        Assert.Equal(0, Follow(Begun, every, Event("session.schedule_cancelled", """{"id":1}"""))!.Schedules);
        Assert.All(["9.5e14", "3e14", "-1"], odd => Assert.Null(Follow(Begun, every.Replace("1800000", odd))!.NextRun));
    }


    [Fact]
    public void SessionFoldersSayWhatIsOpenAndWhere()
    {
        string gone = Path.Combine(folder, "removed");
        Session(1, "github/autopilot", 7, "\"Quoted: name\"", gone, log: [Begun, Asked]);
        Session(2, open: 8);
        Session(3, "github/autopilot", 8);
        Session(4, "github/autopilot", 8, place: gone); // Archived.
        Session(5, "github/other");
        Session(6, name: ""); // Not named before its first message.
        Session(7, "github/autopilot", name: "");
        Session(8, "github/autopilot", last: "github/cli"); // Taken over by a terminal.
        Session(9, "github/autopilot", 8, place: "/home/me/harbor"); // In WSL, where checking the path could start it.
        var alive = new HashSet<int> { 7 };
        var home = new CopilotHome(folder, (process, opened) => alive.Contains(process) && opened == Now.AddHours(-1));
        Assert.True(home.Update(Now));
        Assert.Equal([(1, "app", true), (2, "windows", false), (3, "app", false), (6, "windows", true), (8, "windows", true), (9, "app", false)], home.Sessions.OrderBy(s => s.Id).Select(s => (int.Parse(s.Id[^3..]), s.Source, s.Open)));
        var first = home.Sessions.Single(s => s.Id == Id(1));
        Assert.Equal(("Quoted: name", "harbor", "working"), (first.Name, first.Project, first.Activity!.State));
        Assert.Equal("New session", Read(home.Sessions).Sessions.Single(s => s.Id == Id(6)).Name);

        Assert.False(home.Update(Now));
        alive.Clear();
        Assert.True(home.Update(Now));
        Assert.DoesNotContain(home.Sessions, s => s.Open || s.Activity != null);
        Assert.Equal("wsl", new CopilotHome(folder, (process, _) => process == 7, "Ubuntu") is var linux && linux.Update(Now) ? linux.Sessions.Single(s => s.Id == Id(6)).Source : "");
        Assert.False(new CopilotHome(Path.Combine(folder, "none"), (_, _) => true) is var none && none.Update(Now) && none.Sessions.Length > 0);
    }

    [Theory]
    [InlineData("approval", " ❯_ Harbor  ", "│ Confirm folder trust  │", "│ ❯ 1. Yes  │", "│   2. No (Esc)  │", Keys)]
    [InlineData("approval", "│ Something new?  │", "│   1. Yes, sail  │", "│   2. Yes, always  │", "│ ❯ 3. No, ask me  │", "│ later (Esc)  │", Keys)]
    [InlineData("approval", "│ Confirm folder trust  │", "│ ❯ 1. Yes  │", Keys)] // A small terminal shows only the chosen answer.
    [InlineData("approval", "Confirm folder trust  ", "Current selection: 1. Yes  ", "  2. No (Esc)  ", "↑/↓ to navigate  ")] // Screen reader layout.
    [InlineData("approval", "│ Approve inference request?  │", "│ ❯ 1. Yes  │", "│   2. No  │", "│   3. Cancel (Esc)  │", "│ ↑/↓ navigate · enter select  │")]
    [InlineData("question", " harbor needs information.  ", " ❯ Red  ", "   Blue  ", " ↑/↓ select · enter accept · ctrl+d decline · esc cancel  ", "───")]
    [InlineData("question", " Boat name  ", " ❯ 1. Yes  ", "───", " enter accept · tab next · ctrl+d  ", " decline · esc clear  ", "───")]
    [InlineData("question", " harbor wants you to visit  ", " enter open · esc cancel  ", "───")]
    [InlineData(null, "╰───╯  ", " Harbor  ", "❯   ", "───  ", " / commands  ")]
    [InlineData(null, "│ Delete session?  │", "│ ❯ 1. Delete  │", "│   2. Cancel (Esc)  │", Keys)] // Opened by a person.
    [InlineData(null, "│ Enable model?  │", "│ ❯ 1. Yes, enable it  │", "│   2. No, pick another  │", "│   3. Cancel (Esc)  │", Keys)]
    [InlineData(null, " 1. Yes  ", " 2. No  ", " Log in with?  ", " ❯ 1. GitHub.com  ", "   2. Other  ", " ↑/↓ to navigate  ")]
    [InlineData(null, " ❯ 1. Yes  ", "───", " / commands  ")] // Typed by a person.
    [InlineData(null, "│ ❯ 1. Yes  │", "│   2. No (Esc)  │", Keys, " enter accept · ctrl+d decline · esc cancel  ", "❯   ")] // Already answered.
    public void ATerminalShowsWhatCopilotAsks(string? reason, params string[] lines) => Assert.Equal(reason, CopilotQuestion.On(string.Concat(lines)));

    private const string Keys = "│ ↑/↓ to navigate · enter to select · esc to cancel  │";

    [Fact]
    public void ASessionCanWaitBeforeItsLogBegins()
    {
        Session(1, name: "");
        Session(2, open: 8, log: [Event("session.shutdown", minutesAgo: 90)]);
        Session(3, open: 9, log: [Begun]);
        Session(4, "github/autopilot", 10);
        string lone = Session(5, open: 11), before = Session(6, open: 11);
        File.SetLastWriteTimeUtc(Path.Combine(Path.GetDirectoryName(before)!, "inuse.11.lock"), Now.AddHours(-2).UtcDateTime);
        string? reason = "question";
        var seen = new List<string>();
        var home = new CopilotHome(folder, (_, _) => true, asks: session => { seen.Add(session.Id[^1..]); return reason; });
        string Waiting(int seconds)
        {
            home.Update(Now.AddSeconds(seconds));
            return string.Join(' ', home.Sessions.Where(s => s.Activity?.State == "waiting").Select(s => $"{s.Id[^1..]} {s.Activity!.Reason}").Order());
        }
        Assert.Equal("1 question 2 question 5 question", Waiting(0));
        Assert.Equal("1 2 5", string.Join(' ', seen.Order())); // Not 3 (has a log), 4 (app) or 6 (behind 5).
        Assert.Equal(Now.AddHours(-1), home.Sessions.Single(s => s.Id == Id(1)).Activity!.Since);

        reason = "approval";
        Assert.Equal("1 question 2 question 5 question", Waiting(1));
        File.WriteAllLines(lone, [Begun]);
        Assert.Equal("1 question 2 question", Waiting(2));
        Assert.Equal("1 approval 2 approval", Waiting(6));
        Assert.Equal(Now.AddSeconds(6), home.Sessions.Single(s => s.Id == Id(1)).Activity!.Since);
        reason = null;
        Assert.Equal("", Waiting(12));
    }

    [Theory]
    [InlineData(null, @"D:\Copilot\", @"D:\Copilot")]
    [InlineData(null, "copilot", null)] // Not where this process would look.
    [InlineData("Ubuntu", "/home/sam/my copilot/", @"\\wsl.localhost\Ubuntu\home\sam\my copilot")]
    [InlineData("Ubuntu", "/mnt/c/Users/sam/.copilot", @"c:\Users\sam\.copilot")]
    [InlineData("Ubuntu", "/mnt/data/copilot", @"\\wsl.localhost\Ubuntu\mnt\data\copilot")]
    [InlineData("Ubuntu", "", null)]
    public void CopilotCanKeepItsFilesElsewhere(string? distro, string value, string? expected)
    {
        Assert.Equal(expected, CopilotHome.Moved($"PATH=x\0MY_COPILOT_HOME=/no\0COPILOT_HOME={value}\0HOME=/home/sam\0", distro));
        Assert.Null(CopilotHome.Moved("PATH=x\0", distro));
    }

    [Fact]
    public void ARunningToolCanAskInTheTerminal()
    {
        string start = Event("tool.execution_start", """{"toolCallId":"a","toolName":"harbor-ask"}""", 0), end = Event("tool.execution_complete", """{"toolCallId":"a"}""", 0);
        string log = Session(1, log: [Begun, Asked, Turn, Tools, start]);
        string? reason = null;
        int reads = 0;
        var home = new CopilotHome(folder, (_, _) => true, asks: _ => { reads++; return reason; });
        (string, DateTimeOffset?) At(double seconds)
        {
            home.Update(Now.AddSeconds(seconds));
            var doing = home.Sessions.Single(s => s.Id == Id(1)).Activity!;
            return (doing.State, doing.Since);
        }
        Assert.Equal("working", At(1).Item1);
        Assert.Equal(0, reads); // Most tools end before it matters.
        Assert.Equal("working", At(2).Item1);
        reason = "question";
        Assert.Equal(("waiting", Now.AddSeconds(3)), At(3));
        reason = null;
        Assert.Equal("working", At(4).Item1);

        int before = reads;
        for (int i = 0; i < 10; i++) At(100 + i);
        Assert.Equal(2, reads - before); // Less often after a minute.

        // Another session in that terminal waits, so what the terminal shows belongs to that one.
        reason = "approval";
        string other = Session(2, log: [Begun, Asked, Event("permission.requested", """{"requestId":"r"}""", 0)]);
        File.SetLastWriteTimeUtc(Path.Combine(Path.GetDirectoryName(other)!, "inuse.7.lock"), Now.AddHours(-2).UtcDateTime);
        Assert.Equal("working", At(120).Item1);
        File.AppendAllLines(other, [Event("permission.completed", """{"requestId":"r"}""", 0)]);
        Assert.Equal("waiting", At(126).Item1);
        File.AppendAllLines(log, [end, Said, TurnEnd]);
        Assert.Equal("idle", At(127).Item1);
    }

    private static string Change(int id, string to, string cause, double secondsAgo) =>
        $$"""{{Now:O}}  INFO task_spawn{task="handle"}:task_spawn{task="log" kind="frontend_log"}: github_app::session_activity: [session-activity] activity session_id={{Id(id)}} state=working->{{to}} turn=working cause={{cause}} cause_session_id={{Id(id)}} frontend_timestamp={{Now.AddSeconds(-secondsAgo):O}}""";

    private string AppLog(string name, params string[] lines)
    {
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "logs")).FullName, name);
        File.WriteAllLines(file, lines);
        return file;
    }

    [Fact]
    public void ARunningToolCanAskInTheApp()
    {
        static string Tool(string type, string id, double secondsAgo, string server = ",\"mcpServerName\":\"harbor\"") => Event("tool.execution_" + type, $$"""{"toolCallId":"{{id}}"{{server}}}""", secondsAgo / 60);
        string log = Session(1, "github/autopilot", log: [Begun, Asked, Turn, Tools, Tool("start", "a", 60)]);
        Session(2, "github/autopilot", log: [Begun, Asked, Turn, Tools, Tool("start", "a", 60)]); // Asks nothing.
        Session(3, "github/autopilot", log: [Begun, Asked, Turn, Tools, Tool("start", "a", 60, "")]); // Not from a server.
        string app = AppLog("github-app.7.log", Change(3, "waiting", "elicitation_request", 50));
        var home = new CopilotHome(folder, (_, _) => true, asksInApp: new CopilotAppLog(folder, (process, _) => process == 7).Asked);
        string Waiting(params string[] more)
        {
            File.AppendAllLines(app, more);
            home.Update(Now);
            return string.Join(' ', home.Sessions.Where(s => s.Activity!.State == "waiting").Select(s => $"{s.Id[^1..]} {s.Activity!.Reason} {(Now - s.Activity.Since)!.Value.TotalSeconds}"));
        }
        Assert.Equal("", Waiting());
        Assert.Equal("1 question 50", Waiting(Change(1, "waiting", "elicitation_request", 50)));
        Assert.False(home.Update(Now));
        Assert.Equal("", Waiting(Change(1, "working", "session_event:elicitation.completed", 40))); // Answered, and the tool goes on.
        Assert.True(home.Sessions.All(s => s.Activity!.State == "working"));

        Assert.Equal("1 question 30", Waiting(Change(1, "waiting", "elicitation_request", 30)));
        File.AppendAllLines(log, [Tool("complete", "a", 20), Tool("start", "b", 10)]);
        Assert.Equal("", Waiting()); // The app never said that the first tool's question ended.
    }

    [Fact]
    public void OnlyTheLogOfTheRunningAppCounts()
    {
        string asks = Change(1, "waiting", "elicitation_request", 9);
        DateTimeOffset? Asked(params string[] lines)
        {
            AppLog("github-app.7.log", lines);
            return new CopilotAppLog(folder, (process, _) => process == 7).Asked(Id(1));
        }
        Assert.Null(new CopilotAppLog(folder, (_, _) => true).Asked(Id(1))); // No log.
        AppLog("github-app.8.log", asks);
        AppLog("github-app.7.1.log", asks);
        Assert.Null(Asked());
        Assert.Equal(Now.AddSeconds(-9), Asked(asks));
        Assert.Null(Asked(Change(1, "waiting", "user_input_request", 9)));

        // While the app is minimized, it notes its changes late.
        string early = $"{Now.AddSeconds(-8):O}  INFO elicitation_callback{{session_id={Id(1)} request_id=r}}: github_app_session::interactions: Forwarding elicitation to frontend session_id={Id(1)} request_id=r";
        string before = Change(1, "working", "session_event:user.message", 20);
        Assert.Null(Asked(early)); // Without changes, nothing would say when it ends.
        Assert.Equal(Now.AddSeconds(-8), Asked(before, early));
        Assert.Equal(Now.AddSeconds(-8), Asked(before, early, before));
        Assert.Null(Asked(before, early, Change(1, "idle", "session_event:elicitation.completed", 7)));

        Assert.Null(Asked($$"""{{Now:O}} DEBUG github_app::websocket: received message text={"prompt":"{{asks}}"}"""));
        Assert.Null(Asked(asks.Replace("frontend_timestamp", "time"))); // A format it doesn't know.

        string file = AppLog("github-app.7.log", asks, asks);
        var app = new CopilotAppLog(folder, (process, _) => process == 7);
        Assert.NotNull(app.Asked(Id(1)));
        using (var locked = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.None))
        {
            locked.Write("more\n"u8);
            locked.Flush();
            Assert.Null(app.Asked(Id(1)));
        }
        Assert.NotNull(app.Asked(Id(1)));
        File.WriteAllLines(file, ["The app began a new log."]);
        Assert.Null(app.Asked(Id(1)));
    }

    [Fact]
    public void AClosedAppSessionRestsAndAClosedTerminalIsGone()
    {
        var report = Read([Saved(1, "app"), Saved(2, "windows"), Saved(3, "wsl", "working")]);
        Assert.Equal(("1 3", true), (Ids(report), report.Sessions[0].Idle));
    }

    [Fact]
    public void ASessionThatIsInTwoPlacesIsListedOnce()
    {
        var report = Read([Saved(1, "app"), Saved(2, "app"), Saved(1, "wsl", "working")]);
        Assert.Equal(("1 2", "wsl"), (Ids(report), report.Sessions.Single(s => s.Id == Id(1)).Source));
    }

    [Fact]
    public void WithoutTheAppItsSessionsGoAndTerminalsCarryOn()
    {
        SavedSession[] saved = [Saved(1, "app"), Saved(2, "windows", "idle")];
        Assert.Equal(("2", true), (Ids(Read(saved, closed: true)), Read(saved, closed: true).Closed));
        Assert.False(Read([.. saved, Saved(3, "app", "working")], closed: true).Closed);
    }


    [Fact]
    public void TheSidebarDecidesNamesNestingAndWhatIsUnread()
    {
        var unread = CopilotReport.Unread(JsonSerializer.Serialize(new[] { Id(1), Id(2), Id(3), Id(4) }), $$"""{"{{Id(3)}}":"coordination"}""");
        // The third only reported to its coordinator in the background.
        var report = Read([Saved(1, "app", "idle"), Saved(2, "app", "working"), Saved(3, "app", "idle"), Saved(4, "windows", "idle")], AppSidebar.Empty with
            { Unread = unread, Names = new Dictionary<string, string> { [Id(1)] = "Renamed", [Id(4)] = "Not the app's" }, Parents = new Dictionary<string, string> { [Id(3)] = Id(1) } });
        Assert.Equal([("Renamed", "Unread"), ("Saved 2", "Working"), ("Saved 3", "Idle"), ("Saved 4", "Idle")], report.Sessions.OrderBy(s => s.Id).Select(s => (s.Name, s.Status)));
        Assert.Equal("1 idle", report.Workers(Id(1)));
    }

    [Fact]
    public void OldChatsStayUntilTheyAreArchivedInTheApp()
    {
        SavedSession[] saved = [Saved(1, "app", hoursAgo: 1000, project: null), Saved(2, "app", hoursAgo: 1000, project: null), Saved(3, "app")];
        Assert.Equal("1 3", Ids(Read(saved, AppSidebar.Empty with { Archived = new Dictionary<string, bool> { [Id(1)] = false, [Id(2)] = true } })));
        Assert.Equal("3", Ids(Read(saved, AppSidebar.Empty)));
    }

    // Session 1 started 2, which is archived. 3 is a chat, 4 an archived one, and 3 started chat 5. 2 only reported to 1 in the background.
    private const string Saves = """
        CREATE TABLE workspaces (id, session_id, name, archived_at, created_pr_number, created_pr_state, created_pr_merged_at, source_pr_number, source_pr_state, source_pr_merged_at);
        INSERT INTO workspaces VALUES ('w1', '1', 'Renamed', NULL, 12, 'open', NULL, 7, 'closed', NULL), ('w2', '2', 'Second', '2026-12-20T10:00:00.000Z', NULL, NULL, NULL, 8, 'merged', '2026-12-20');
        CREATE TABLE sessions (id, title, archived_at, updated_at, model, reasoning_effort, mode, context_current_tokens, context_input_token_limit, context_tier);
        INSERT INTO sessions VALUES ('1', 'First', NULL, '2026-12-25T10:00:00.000Z', 'm', 'high', 'plan', 10, 100, 'long_context'), ('2', 'Second', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL),
            ('3', 'Chat', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL), ('4', 'Old chat', '2026-12-20T10:00:00.000Z', NULL, NULL, NULL, NULL, NULL, NULL, NULL), ('5', '', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL);
        CREATE TABLE workspace_parent_links (child_workspace_id, parent_workspace_id); INSERT INTO workspace_parent_links VALUES ('w2', 'w1');
        CREATE TABLE chat_parent_links (session_id, parent_session_id); INSERT INTO chat_parent_links VALUES ('5', '3');
        CREATE TABLE app_state (key, value, updated_at);
        INSERT INTO app_state VALUES ('workspace-unread', '["w1","w2","3"]', '2026-12-25T09:00:00.000Z'), ('workspace-background-unread-sources', '{"w2":"coordination"}', NULL),
            ('copilot-available-models-v2', '{"models":[{"id":"m","name":"Model","capabilities":{"limits":{"max_prompt_tokens":1000}}}]}', NULL);
        CREATE TABLE projects (id, name, github_repo); INSERT INTO projects VALUES ('p1', 'Harbor app', 'harbor'), ('p2', 'Notes', NULL), ('p3', 'Atlas', 'atlas');
        INSERT INTO app_state VALUES ('project-order', '{"state":{"projectColors":{"p1":"red","p2":"blue","p3":null,"gone":"pink"}}}', NULL);
        CREATE TABLE user_settings (name, value, deleted); INSERT INTO user_settings VALUES ('appearance.theme.name', '"Flexoki"', 0), ('appearance.theme.mode', '"dark"', 0);
        """;

    // Project 6 coordinates 7, which runs in a repository, and chat 8.
    private const string SavesWithProject = Saves + """
        ALTER TABLE sessions ADD COLUMN session_type; ALTER TABLE workspaces ADD COLUMN coordinating_creator_session_id; ALTER TABLE chat_parent_links ADD COLUMN coordinating_creator_session_id;
        INSERT INTO sessions (id, title, session_type) VALUES ('6', 'Launch the new checkout', 'agent'), ('7', 'Update the refund API', 'project'), ('8', 'Draft the launch post', 'general_chat');
        INSERT INTO workspaces (id, session_id, name, coordinating_creator_session_id) VALUES ('w7', '7', 'Update the refund API', '6');
        INSERT INTO chat_parent_links VALUES ('8', NULL, '6'); UPDATE workspaces SET coordinating_creator_session_id = '3' WHERE id = 'w2';
        INSERT INTO app_state VALUES ('agent-visual-identities', '{"state":{"assigned":{"6":{"icon":"Radar","color":"green","label":"Launch"},"9":{"icon":"Cat","color":"neutral"}},"overrides":{"6":{"color":"violet"}}}}', NULL);
        """;

    private void Save(string sql)
    {
        Assert.Equal(0, sqlite3_open(Path.Combine(folder, "data.db"), out nint database));
        Assert.Equal(0, sqlite3_exec(database, sql, 0, 0, 0));
        sqlite3_close_v2(database);
    }

    private static Dictionary<string, string> Told(CopilotSidebar app)
    {
        static string List<T>(IEnumerable<T> all) => string.Join(' ', all.Select(one => $"{one}").Order());
        var known = app.Current();
        return new()
        {
            ["unread"] = List(known.Unread.Where(id => id.Length == 1)), ["names"] = List(known.Names), ["archived"] = List(known.Archived), ["nesting"] = List(known.Parents.Where(p => p.Value != "6")), ["looks"] = List(known.Looks), ["projects"] = List(known.Projects) + List(known.Parents.Where(p => p.Value == "6")), ["used"] = List(known.Used), ["pulls"] = List(known.Pulls), ["colors"] = List(known.Colors),
            ["mode"] = List(known.Facts.Select(f => f.Value.Mode)), ["model"] = List(known.Facts.Select(f => $"{f.Value.Effort}{f.Value.Used}")), ["models"] = List(known.Facts.Select(f => f.Value.Model)),
            ["size"] = List(known.Facts.Select(f => f.Value.ContextSize)), ["theme"] = $"{app.Theme()}"
        };
    }

    [Theory]
    [InlineData("ALTER TABLE workspaces RENAME COLUMN name TO label", "names")]
    [InlineData("ALTER TABLE workspaces RENAME COLUMN archived_at TO hidden_at", "archived")]
    [InlineData("ALTER TABLE workspaces RENAME COLUMN created_pr_state TO pr_state", "pulls")]
    [InlineData("ALTER TABLE sessions RENAME COLUMN updated_at TO used_at", "used")]
    [InlineData("ALTER TABLE sessions RENAME COLUMN mode TO kind", "mode")]
    [InlineData("ALTER TABLE sessions RENAME COLUMN reasoning_effort TO effort", "model models size")]
    [InlineData("DROP TABLE workspace_parent_links", "nesting")]
    [InlineData("ALTER TABLE sessions RENAME COLUMN session_type TO type", "projects")]
    [InlineData("ALTER TABLE workspaces RENAME COLUMN coordinating_creator_session_id TO coordinator", "projects")]
    [InlineData("ALTER TABLE chat_parent_links RENAME COLUMN coordinating_creator_session_id TO coordinator", "projects")]
    [InlineData("DROP TABLE user_settings", "theme")]
    [InlineData("DROP TABLE app_state", "colors looks models size unread")]
    [InlineData("DROP TABLE projects", "colors")]
    [InlineData("UPDATE app_state SET value = '{\"state\":[]}' WHERE key = 'project-order'", "colors")]
    [InlineData("UPDATE app_state SET value = '{\"state\":{\"assigned\":{\"6\":{\"icon\":[]}}}}' WHERE key = 'agent-visual-identities'", "looks")]
    [InlineData("DELETE FROM app_state WHERE key = 'workspace-background-unread-sources'", "unread")]
    [InlineData("UPDATE app_state SET value = '{\"version\":2}' WHERE key = 'workspace-background-unread-sources'", "unread")]
    [InlineData("UPDATE app_state SET value = '[{\"id\":\"w1\"}]' WHERE key = 'workspace-unread'", "unread")]
    [InlineData("UPDATE app_state SET updated_at = '2026-12-17T10:00:00.000Z'", "unread")] // Left behind.
    [InlineData("ALTER TABLE app_state RENAME COLUMN updated_at TO saved_at", "")]
    public void AnAppUpdateCostsOnlyWhatItChanged(string update, string lost)
    {
        Save(SavesWithProject);
        var all = Told(new(folder));
        Save(update);
        var left = Told(new(folder));
        Assert.Equal(lost, string.Join(' ', all.Keys.Where(fact => left[fact] != all[fact]).Order()));
    }

    [Fact]
    public void WhatTheAppNoLongerSaysIsNotGuessedAt()
    {
        Save(Saves);
        var app = new CopilotSidebar(folder);
        var known = app.Current();
        Assert.Equal(("1 3 w1", "Renamed", "1", "3"), (string.Join(' ', known.Unread.Order()), known.Names["1"], known.Parents["2"], known.Parents["5"]));
        Assert.Equal(new Dictionary<string, bool> { ["1"] = false, ["2"] = true, ["3"] = false, ["4"] = true, ["5"] = false }, known.Archived);
        Assert.Equal("[harbor, Red] [Notes, Blue]", string.Join(' ', known.Colors.Order(Comparer<KeyValuePair<string, string>>.Create((a, b) => string.CompareOrdinal(b.Value, a.Value)))));
        Assert.Equal("Red", CopilotReport.Read([], Now, known).Colors["Harbor"]);
        Assert.Equal((new PullRequest(12, "open"), new CopilotFacts(null, "Model", "high", "plan", 10, 100, 1000)), (known.Pulls["1"], known.Facts["1"]));

        Save("UPDATE workspaces SET archived_at = 0; ALTER TABLE workspaces RENAME COLUMN name TO label");
        known = app.Current();
        Assert.Equal(("First", "3 4 5"), (known.Names["1"], string.Join(' ', known.Archived.Keys.Order())));
        Save("DROP TABLE workspaces");
        Assert.Empty(app.Current().Archived); // An archived project session would look like an open chat.

        File.WriteAllText(Path.Combine(folder, "data.db"), new string('x', 5000));
        Assert.Equal(Told(new(Path.Combine(folder, "none"))), Told(app));
    }

    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_open([MarshalAs(UnmanagedType.LPUTF8Str)] string file, out nint database);
    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_exec(nint database, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, nint each, nint with, nint error);
    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_close_v2(nint database);

    [Fact]
    public void PullRequestsReadAsTheAppSavedThem()
    {
        Assert.Equal(new PullRequest(12, "open"), PullRequest.Parse("12 open"));
        Assert.Equal("#12, merged", PullRequest.Parse("12 merged")!.Label);
        Assert.All(["", "12", "12 ", "x open"], bad => Assert.Null(PullRequest.Parse(bad)));
    }


    [Fact]
    public void ProjectsFollowTheAppsOrder()
    {
        var report = Read([Saved(9, "app", "working"), Saved(1, "app", hoursAgo: 90, project: null), Saved(2, "app", hoursAgo: 5, project: null), Saved(3, "app", hoursAgo: 2, project: "Atlas"), Saved(4, "app", hoursAgo: 60)]);
        Assert.Equal(["Chats: 2 1", "Harbor: 9 4", "Atlas: 3"], report.Projects().Select(p => $"{p.Project}: {string.Join(' ', p.Rows.Select(r => int.Parse(r.Session.Id[^3..])))}"));
    }

    [Fact]
    public void AProjectHoldsWhatItCoordinatesInAnyFolder()
    {
        Save(SavesWithProject);
        var sidebar = new CopilotSidebar(folder).Current();
        Assert.Equal("1", sidebar.Parents["2"]); // Only a project replaces the usual links.
        // A session that reports to its project can look like the one that started it. The last one runs in a folder called Projects.
        var report = Read([Saved(1, "app", "idle") with { Id = "6", Project = null, Activity = new("idle") { Parent = "7" } }, Saved(2, "app", "working", project: "payments-api") with { Id = "7" },
            Saved(3, "app", project: null) with { Id = "8" }, Saved(4, "app", project: null) with { Id = "3" }, Saved(5, "windows", "working", project: "Projects") with { Id = "9" }], sidebar);
        static string List(CopilotReport of) => string.Join(", ", of.Projects().Select(p => $"{p.Project}: {Tree(p.Rows)}"));

        // A color someone chose replaces the one the app assigned. Only projects have a look.
        Assert.Equal(new ProjectLook("Radar", "Purple"), Assert.Single(report.Sessions, s => s.Look != null).Look);
        const string shared = CopilotReport.Shared;
        Assert.Equal($"{shared}: 60 71 81, Chats: 30, Projects: 90", List(report));
        Assert.Equal($"{shared}: 60 71 81", List(report.Only(new([shared]), Now)));
        Assert.Equal($"{shared}: 60 71", List(report.Only(new(["payments-api"]), Now)));
        Assert.Equal($"{shared}: 60 71, Chats: 30, Projects: 90", List(report.Only(new(IdleDays: 0), Now)));
        Assert.Equal("Chats: 30, Projects: 90", List(report.Without(new HashSet<string> { shared }).Left));
        Assert.Equal((3, "Launch the new checkout"), (Assert.Single(report.Without(new HashSet<string> { "6" }).Hidden).Sessions.Length, report.Sessions[0].Name));
    }

    private static string Tree(IEnumerable<(CopilotSession Session, int Depth)> rows) => string.Join(' ', rows.Select(r => $"{r.Session.Id}{r.Depth}"));

    [Fact]
    public void AFamilyTakesThePlaceOfItsFirstMember()
    {
        Assert.Equal("lead0 waiting1 other0", Tree(CopilotReport.Nest([New("waiting", parent: "lead"), New("other"), New("lead")])));
        Assert.Equal("top0 lead1 deep2", Tree(CopilotReport.Nest([New("deep", parent: "lead"), New("top"), New("lead", parent: "top")])));
        // An unlisted coordinator adds no indent. Loops keep every session.
        Assert.Equal("worker0", Tree(CopilotReport.Nest([New("worker", parent: "elsewhere")])));
        Assert.Equal(4, CopilotReport.Nest([New("a", parent: "b"), New("b", parent: "a"), New("c", parent: "a"), New("self", parent: "self")]).Length);
    }

    [Fact]
    public void ALongProjectKeepsWhatMattersUnderItsCoordinator()
    {
        var rows = CopilotReport.Nest([New("recent", hoursAgo: 1), New("lead", hoursAgo: 90), New("old", parent: "lead", hoursAgo: 80), New("waiting", "waiting", "lead", hoursAgo: 70),
            New("deep", parent: "old", hoursAgo: 95) with { Unread = true }, New("older", hoursAgo: 85), New("oldest", hoursAgo: 99)]);
        Assert.Equal("lead0 old1 deep2 waiting1", Tree(CopilotReport.Focus(rows, 0)));
        Assert.Equal("recent0 lead0 old1 deep2 waiting1", Tree(CopilotReport.Focus(rows, 3)));
        Assert.Equal("lead0 old1 deep2 waiting1 oldest0", Tree(CopilotReport.Focus(rows, 0, new HashSet<string> { "oldest" })));
        Assert.Equal(7, CopilotReport.Focus(rows, 5).Length);
    }

    [Fact]
    public void AFilterNarrowsTheListButKeepsRecentAndUnreadWork()
    {
        var all = Read([Saved(1, "app", "waiting"), Saved(2, "windows", "working"), Saved(3, "app", hoursAgo: 30), Saved(4, "app", hoursAgo: 90), Saved(5, "app", project: null)], AppSidebar.Empty with { Unread = new HashSet<string> { Id(4) } });
        Assert.Equal("1 2 4 5", Ids(all.Only(new(IdleDays: 1), Now)));
        Assert.Equal("1 2 3 4 5", Ids(all.Only(new(IdleDays: 3), Now)));
        Assert.Equal("5", Ids(all.Only(new(Projects: ["Chats"]), Now)));
        Assert.Equal("2", Ids(all.Only(new(Sources: ["windows"]), Now)));
        Assert.Null(CopilotFilter.Toggle(CopilotFilter.Toggle(null, "Harbor"), "Harbor"));
    }

    [Fact]
    public void HidingTakesEverythingUnderneathAlong()
    {
        var report = new CopilotReport([New("lead"), New("worker", "waiting", "lead", "Atlas"), New("deep", parent: "worker"), New("other"), New("atlas", project: "Atlas"), New("orphan", parent: "archived", project: "Atlas")]);
        string Left(params string[] hidden) => string.Join(' ', report.Without(hidden.ToHashSet()).Left.Sessions.Select(s => s.Id));
        HiddenItem[] Away(params string[] hidden) => report.Without(hidden.ToHashSet()).Hidden;

        Assert.Equal("other atlas orphan", Left("lead"));
        Assert.Equal((3, 1), (Assert.Single(Away("lead")).Sessions.Length, Away("lead")[0].Waiting));
        // A worker from another project goes with its coordinator.
        Assert.Equal("atlas orphan", Left("Harbor"));
        Assert.Equal("Harbor", Assert.Single(Away("Harbor", "deep")).Key);
        Assert.Equal(("archived", "orphan"), (Assert.Single(Away("archived")).Key, Away("archived")[0].Session!.Id));
        Assert.Empty(Away("gone"));
    }

    [Fact]
    public void ASmallWidgetListsOnlyWhatWaitsForAPerson()
    {
        var report = new CopilotReport([New("busy", "working"), New("done", hoursAgo: 1) with { Unread = true }, New("idle"), New("broken", "failed"),
            New("asks", "waiting"), New("newer", hoursAgo: 0) with { Unread = true }, New("later", "unknown"), New("reading", "working") with { Unread = true }]);
        Assert.Equal(["asks", "broken", "newer", "done"], report.Pressing().Select(s => s.Id));
    }

    [Fact]
    public void ChoicesStayWithTheWidgetAndOutOfSharedFiles()
    {
        var store = new Store(folder);
        store.Change(shelf =>
        {
            shelf.Apply(Recipe.Example("copilot"));
            shelf.Replace(shelf.Find("copilot-sessions") with { ProjectColors = new() { ["Harbor"] = "Blue" }, SessionFilter = new(["Harbor"], null, 3), Folds = new() { ["Harbor"] = false }, Hidden = ["Harbor"], Compact = true, Palette = "Flexoki", Dark = false });
        });
        store.Change(shelf => shelf.Apply(shelf.Find("copilot-sessions").Recipe with { Title = "My sessions" }));
        var entry = store.Read().Find("copilot-sessions");
        Assert.Equal(("My sessions", "Blue", 3, false, "Harbor"), (entry.Recipe.Title, entry.ProjectColors!["Harbor"], entry.SessionFilter!.IdleDays, entry.Folds!["Harbor"], Assert.Single(entry.Hidden!)));
        Assert.True(entry.Compact);
        Assert.Equal(("Flexoki", false), (entry.Palette, entry.Dark));
        Assert.DoesNotContain("Harbor", entry.Recipe.Export());
        Assert.DoesNotContain("Flexoki", entry.Recipe.Export());
    }


    [Fact]
    public void ItLooksLikeTheApp()
    {
        Assert.Equal(new AppTheme("Rosé Pine", true, true, "tritanopia"), AppTheme.Read([("appearance.theme.name", "\"Rosé Pine\""), ("appearance.theme.mode", "\"dark\""),
            ("appearance.theme.highContrast", "true"), ("appearance.theme.colorVisionProfile", "\"tritanopia\"")]));
        Assert.Equal(new AppTheme("GitHub", null, false, "none"), AppTheme.Read([("appearance.theme.name", "\"GitHub\""), ("appearance.theme.mode", "\"system\""), ("appearance.theme.colorVisionProfile", "\"none\"")]));
        Assert.Equal(new AppTheme(), AppTheme.Read([("appearance.theme.name", "{}"), ("appearance.theme.mode", "\"dusk\"")]));

        var usual = new Dictionary<string, uint> { ["PinkBrush"] = 0xFFCE2C85 };
        Assert.All(["GitHub", "A palette from next year", null], name => Assert.Same(usual, CopilotPalette.Colors(name, true, new(), usual)));
        Assert.Same(usual, CopilotPalette.Colors("GitHub Dimmed", false, new(), usual));
        Assert.NotSame(usual, CopilotPalette.Colors("GitHub Dimmed", true, new(), usual));
    }

    [Theory]
    [InlineData(4.5, 3)]
    [InlineData(4.5, 3, false, "protanopia")]
    [InlineData(4.5, 3, false, "deuteranopia")]
    [InlineData(4.5, 3, false, "tritanopia")]
    [InlineData(7, 4.5, true)]
    public void EveryPaletteCanBeRead(double words, double marks, bool highContrast = false, string? vision = null)
    {
        const string surfaces = "SurfaceBrush CardBrush SubtleButtonBackgroundPointerOver";
        Assert.Equal(59, CopilotPalette.Names.Length);
        foreach (string name in CopilotPalette.Names)
            foreach (bool dark in new[] { false, true })
            {
                var usual = dark ? new Dictionary<string, uint> { ["PinkBrush"] = 0xFFE57BB2, ["YellowBrush"] = 0xFFD3910D } : new() { ["PinkBrush"] = 0xFFCE2C85, ["YellowBrush"] = 0xFF946A00 };
                var colors = CopilotPalette.Colors(name, dark, new(name, dark, highContrast, vision), usual);
                if (colors == usual) continue;
                void Shows(string brushes, string on, double least)
                {
                    foreach (string brush in brushes.Split(' '))
                        foreach (string under in on.Split(' '))
                            Assert.True(CopilotPalette.Contrast(colors[brush], colors[under]) >= least, $"{name}, dark {dark}: {brush} on {under} is {CopilotPalette.Contrast(colors[brush], colors[under]):0.00}");
                }
                Shows("TextBrush QuietBrush AttentionBrush UnreadBrush", surfaces, words);
                Shows("InkBrush ChatBrush MergedBrush OpenBrush ClosedBrush PinkBrush YellowBrush", surfaces, marks);
                Assert.True(CopilotPalette.Contrast(dark ? 0xFF000000 : 0xFFFFFFFF, colors["AccentButtonBackground"]) >= 4.5, name);
                Assert.True(CopilotPalette.Contrast(colors["RestBrush"], colors["SurfaceBrush"]) * 1.7 < CopilotPalette.Contrast(colors["UnreadBrush"], colors["SurfaceBrush"]), name);
                Assert.NotEqual(colors["AttentionBrush"], colors["TextBrush"]);
            }
    }


    [Fact]
    public void ASessionSaysWhatItNeeds()
    {
        var session = New("a", "waiting") with { Since = Now.AddMinutes(-72), Reason = "plan" };
        Assert.Equal(("Plan approval for 1 hr 12 min", "1 hr"), (session.Summary(Now), session.Age(Now, brief: true)));
        Assert.Equal(("Idle, used 3 hr ago", "Unread, used just now"), (New("b", hoursAgo: 3).Summary(Now), (New("c", hoursAgo: 0) with { Unread = true }).Summary(Now)));
        Assert.Equal(("App", "GitHub Copilot app", "Answer in GitHub Copilot app"), (session.Tag, session.Environment, session.Action));
        var cli = New("b") with { Source = "wsl", Distro = "Ubuntu" };
        Assert.Equal(("CLI", "GitHub Copilot CLI (WSL)", "Open in GitHub Copilot CLI"), (cli.Tag, cli.Environment, cli.Action));
        Assert.Equal(("GitHub Copilot CLI (Windows)", "GitHub Copilot app (WSL)"), ((cli with { Source = "windows" }).Environment, (cli with { Source = "app" }).Environment));
    }

    [Theory]
    [InlineData("GitHub Copilot CLI (WSL)", "wsl")]
    [InlineData("GitHub Copilot CLI", "wsl", "windows")]
    [InlineData("GitHub Copilot app, GitHub Copilot CLI (Windows)", "windows", "app")]
    public void PlacesGoByTheNamesGitHubGivesThem(string name, params string[] sources) => Assert.Equal(name, CopilotNames.Of(sources));

    [Fact]
    public void ASessionSaysWhatRunsInsideAndWhatIsScheduled()
    {
        var session = New("a") with { Agents = 2, Shells = 1, Schedules = 1, NextRun = Now.AddMinutes(28.5) };
        Assert.Equal(("2 subagents, 1 shell command", "Next run in 28 min"), (session.Running, session.Scheduled(Now)));
        Assert.Equal("3 prompts, next in under a minute", (session with { Schedules = 3, NextRun = Now }).Scheduled(Now));
        Assert.Equal("2 prompts", (session with { Schedules = 2, NextRun = null }).Scheduled(Now));
        Assert.Equal((null, null), (New("b").Running, New("b").Scheduled(Now)));
    }

    [Fact]
    public void FactsReadLikeTheAppAndFallBackToTheLastOnesSaved()
    {
        var facts = new CopilotFacts("main", "Example Model 2", "xhigh", "plan", 465_011, 1_000_000);
        Assert.Equal(["Example Model 2", "Extra high", "1M", "Plan", "main"], facts.Rows.Select(r => r.Value));
        Assert.Equal("465K (47%)", facts.Used);
        Assert.Equal(facts, new CopilotFacts("main").Or(facts));
        Assert.Equal(facts, new CopilotFacts("main", ContextUsed: 5).Or(facts));
    }

    [Fact]
    public void EveryCardHasTheSameRows()
    {
        var begun = new CopilotFacts("main", "Claude Opus 5.6", "high", "interactive", 412_000, 968_000, 1_000_000);
        var fresh = new CopilotFacts(null, "GPT-6.1 Sol", "medium", "interactive", 0, 272_000);
        Assert.Equal("1M", begun.Rows[2].Value);
        Assert.Equal(["GPT-6.1 Sol", "Medium", "272K", "Interactive", "None"], fresh.Rows.Select(r => r.Value));
        Assert.Equal(("43%", "None yet", "Unknown"), (begun.Used[^4..^1], fresh.Used, new CopilotFacts().Used));
        Assert.All([fresh, new CopilotFacts()], f => Assert.Equal(begun.Rows.Select(r => r.Label), f.Rows.Select(r => r.Label)));
        Assert.Equal(1_000_000, (begun with { ContextSize = 0 }).Or(begun).ContextSize);
    }

    [Fact]
    public void TheAppsModelListFillsInWhatASessionLeavesOut()
    {
        var models = CopilotModel.Read("""
            {"models":[{"id":"auto","name":"Auto","capabilities":{}},
                       {"id":"big","name":"Big One","defaultReasoningEffort":"medium","capabilities":{"limits":{"max_prompt_tokens":1000000},"supports":{"reasoningEffort":true}}},
                       {"id":"plain","name":"Plain","capabilities":{"limits":{},"supports":{"reasoningEffort":false}}}]}
            """);
        Assert.Equal((new("Auto", null, 0), new("Big One", "medium", 1_000_000), new("Plain", "none", 0)), (models["auto"], models["big"], models["plain"]));
        var known = new SavedSession(Id(1), "wsl", "Any", null, "main", Now, true) { Activity = new("idle") { Model = "big", LongContext = true, Facts = new(Model: "Big") } };
        Assert.Equal(new("main", "Big One", "medium", ContextSize: 1_000_000), Read([known], AppSidebar.Empty with { Models = models }).Sessions[0].Facts);
        Assert.All([null, "[]", "{}", "{"], bad => Assert.Empty(CopilotModel.Read(bad)));
        var odd = CopilotModel.Read("""{"models":[{"id":null,"name":"None"},{"id":"odd","name":"Odd","defaultReasoningEffort":"","capabilities":{"limits":{"max_prompt_tokens":1000.5}}}]}""");
        Assert.Equal(new("Odd", null, 0), Assert.Single(odd).Value);
    }

    [Theory]
    [InlineData("gpt-6.1-sol", "GPT-6.1 Sol")]
    [InlineData("claude-opus-5.6", "Claude Opus 5.6")]
    [InlineData("mai-code-2-flash", "MAI Code 2 Flash")]
    [InlineData("", null)]
    public void SavedModelsReadLikeTheApp(string id, string? name) => Assert.Equal(name, CopilotFacts.ModelName(id));


    private static CopilotSession Held(string name, string state = "idle", int? finished = null) =>
        new(name, "windows", state, name) { Terminal = "one", Finished = finished is { } ago ? Now.AddMinutes(-ago) : null };

    [Fact]
    public void ATerminalShowsOneOfItsSessions()
    {
        var report = new CopilotReport([Held("Tasks"), Held("Tasks (fork)", "waiting"), Held("New session")]);
        CopilotSession[] With(string? title) => report.InTerminals(_ => new(title, false), new Dictionary<string, DateTimeOffset>(), Now, Now).Sessions;
        Assert.Equal(["Tasks (fork)", null, "Tasks (fork)"], With("Tasks (fork) - Asking - GitHub Copilot").Select(s => s.Behind));
        Assert.Equal([null, "Tasks", "Tasks"], With("Tasks - GitHub Copilot").Select(s => s.Behind));
        Assert.Equal(["New session", "New session", null], With("GitHub Copilot").Select(s => s.Behind));
        Assert.All(With("pwsh.exe"), s => Assert.Null(s.Behind));
        Assert.Contains("Press ←", With("Tasks - GitHub Copilot")[1].Hint);
    }

    [Fact]
    public void WhatFinishesOutOfSightIsUnreadUntilSomeoneLooks()
    {
        var seen = new Dictionary<string, DateTimeOffset>();
        var report = new CopilotReport([Held("Front", finished: 2), Held("Back", finished: 1), Held("Busy", "working", 1), Held("Old", finished: 60)]);
        string[] Unread(string title, bool front) =>
            report.InTerminals(_ => new(title, front), seen, Now.AddMinutes(-30), Now).Sessions.Where(s => s.Unread).Select(s => s.Name).ToArray();
        Assert.Equal(["Front", "Back"], Unread("Front - GitHub Copilot", false));
        Assert.Equal(["Back"], Unread("Front - GitHub Copilot", true));
        Assert.Equal(["Back"], Unread("Front - GitHub Copilot", false));
        Assert.Empty(Unread("Back - GitHub Copilot", true));
        Assert.DoesNotContain(report.InTerminals(_ => null, new Dictionary<string, DateTimeOffset>(), Now.AddHours(-1), Now).Sessions, s => s.Unread);
    }
}
