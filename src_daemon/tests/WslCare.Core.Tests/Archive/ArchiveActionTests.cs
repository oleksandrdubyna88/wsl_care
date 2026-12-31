using System.Text;
using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Archive;
using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Json;
using WslCare.Core.Processes;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Archive;

/// <summary>
/// Plan §15r D1, D8, E9.S4 — A13 in the engine: root decides WHEN, the target user's own process does every byte (the product's
/// own binary through the self-invocation templates); its preview is the child's, its trigger the backlog, its budget the run
/// limit's slack; the child's words are data — judged, bounded, and never a session's name in root's world-readable detail.
/// </summary>
public sealed partial class ArchiveActionTests : IDisposable
{
    internal const string Installed = "/opt/wsl-care/bin/wsl-care";
    private const string Boot = "6d1c1c5e-0000-4000-8000-0000000000a1";
    private const string Base = "/mnt/v/ai-archive";
    private const string SessionKey = "projects/p/s1.jsonl";
    private static readonly DateTimeOffset Now = new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);

    private readonly LinuxSandbox _sandbox = new("a13");
    private readonly ManualTimeProvider _clock = new(Now);
    private readonly List<ProcessEntry> _processes = [];

    /// <summary>Ubuntu 24.04's runuser stack — no pam_systemd, no include: what the archive's children start under. The S4 own review
    /// round S-M2: the gate fails closed, so every sandbox that lets a child start holds one.</summary>
    internal const string SafeRunuserStack = "auth sufficient pam_rootok.so\nsession optional pam_keyinit.so revoke\nsession required pam_limits.so\nsession required pam_unix.so\n";

    public ArchiveActionTests()
    {
        _sandbox.Write("/proc/sys/kernel/random/boot_id", Boot + "\n");
        _sandbox.Write("/etc/pam.d/runuser", SafeRunuserStack);
    }

    public void Dispose() => _sandbox.Dispose();

    private static (ConfigLayerFile, FileReadResult) Defaults() => (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults()));

    /// <summary>The machine layer (root's own keys) and the user layer naming the base.</summary>
    private static EffectiveConfig Config(string machine = "", bool withBase = true) =>
        ConfigLoader.Load([
            Defaults(),
            (new ConfigLayerFile(ConfigLayer.Machine, "/etc/wsl-care/config.json"), machine.Length == 0 ? new FileReadResult.Missing() : new FileReadResult.Content(Encoding.UTF8.GetBytes(machine))),
            (new ConfigLayerFile(ConfigLayer.User, "user.json"), new FileReadResult.Content(Encoding.UTF8.GetBytes(withBase ? $$"""{ "archive": { "baseFolder": "{{Base}}" } }""" : "{}"))),
        ]).Config;

    private ActionContext Context(EffectiveConfig? config = null, RunTrigger trigger = RunTrigger.Manual, IFileSystem? files = null) =>
        new(_sandbox.Paths, files ?? _sandbox.Files, _clock, config ?? Config(), trigger, new TargetUserResult.Found(UserWorldMe, "test"))
        {
            Processes = _ => Reading.Of(new ProcessSnapshot(_processes.Count, 0, 0, 0, 0, [.. _processes], [])),
            RunId = "20261006T120000Z-42",
            RunStarted = Now,
        };

    private static readonly TargetUser UserWorldMe = new("me", 1000, "/home/me");

    internal static ActionCommands Commands(ICleanupAction action, ICommandRunner runner, ActionContext context, Func<SelfBinaryResult>? self = null) =>
        new(action, runner, context.TargetUser, []) { Self = self ?? (() => new SelfBinaryResult.Found(Installed)) };

    /// <summary>The verb words after the binary in a recorded request (<c>archive preview --json</c>).</summary>
    private static string Verb(CommandRequest request) => string.Join(' ', request.Argv.Skip(5));

    private static bool Is(IReadOnlyList<string> argv, string verb) => argv.Count > 6 && argv[5] == "archive" && argv[6] == verb;

    // ---- the children's answers, in their real shapes ------------------------------------------------------------------------

    internal static string PreviewJson(int due = 3, long bytes = 3000, double oldestDaysAgo = 20, bool retentionKnown = true, string agent = "claude-code", int removalsDue = 0) =>
        JsonSerializer.Serialize(
            new ArchivePreviewReport(SchemaVersion.Current, "wsl", "wsl-host-distro", Now, "UTC", Base, new InUseReport("complete", 0, 0, string.Empty), [
                new AgentPreviewReport(agent, "Claude Code", true, "/home/me/.claude", new ArchiveRetentionReport("claude-settings", retentionKnown, 30, "the default", []), 14, due, due * 2, bytes, due > 0 ? Now.AddDays(-oldestDaysAgo) : null, 1, [], 0, string.Empty, [],
                    due > 0 ? [new ArchiveUnitReport("session", SessionKey, 2, 200, Now.AddDays(-oldestDaysAgo), "2026/09")] : []),
            ])
            { RemovalsDue = removalsDue },
            WslCareJsonContext.Compact.ArchivePreviewReport);

    internal static ArchiveRunReport RunReport(int copied = 2, long removedBytes = 4096, string outcome = RunOutcomes.Done, string agent = "claude-code") =>
        new(SchemaVersion.Current, "wsl", "wsl-host-distro", "20261006T120000Z-42", Now, Now, Base, outcome, string.Empty, ArchiveReconcileReport.Empty, new InUseReport("complete", 0, 0, string.Empty),
            [new AgentRunReport(agent, true, copied, copied * 2, 8192, 1, removedBytes, 0, 0, 0, 0, [new SkipCount("in-use", 1, SessionKey, "held open")], $"skipped {SessionKey}")], 2.5, 1.25, [$"a note naming {SessionKey} and /etc/shadow, pid 1"]);

    internal static string RunJson(ArchiveRunReport? report = null) => JsonSerializer.Serialize(report ?? RunReport(), WslCareJsonContext.Compact.ArchiveRunReport);

    private static string Progress(int files) => JsonSerializer.Serialize(new ArchiveProgressLine("file", files, files * 100L, files), WslCareJsonContext.Compact.ArchiveProgressLine);

    private static RecordingCommandRunner Children(string? preview = null, int reachExit = 0, IReadOnlyList<string>? runLines = null, CommandOutcome? runOutcome = null)
    {
        var runner = new RecordingCommandRunner()
            .Script(argv => Is(argv, "preview"), RecordingCommandRunner.Exited(0, preview ?? PreviewJson()))
            .Script(argv => Is(argv, "reach"), RecordingCommandRunner.Exited(reachExit, RunJson(RunReport(copied: 0, outcome: reachExit == 0 ? RunOutcomes.Done : RunOutcomes.Unreachable))));
        runner.Stream(new StreamScript(runLines ?? [Progress(1), Progress(2), RunJson()], runOutcome ?? RecordingCommandRunner.Exited(0)));
        return runner;
    }

    private async Task<(ActionPreview Preview, ActionRun Run, RecordingCommandRunner Runner)> PreviewAndRun(RecordingCommandRunner? runner = null, ActionContext? context = null)
    {
        var action = new ArchiveAction();
        var ctx = context ?? Context();
        var children = runner ?? Children();
        var commands = Commands(action, children, ctx);
        var preview = await action.PreviewAsync(ctx, commands, CancellationToken.None);
        var run = await action.RunAsync(ctx, preview, commands, CancellationToken.None);
        return (preview, run, children);
    }

    private async Task<ActionPreview> Previewed(RecordingCommandRunner? runner = null, ActionContext? context = null, Func<SelfBinaryResult>? self = null)
    {
        var action = new ArchiveAction();
        var ctx = context ?? Context();
        return await action.PreviewAsync(ctx, Commands(action, runner ?? Children(), ctx, self), CancellationToken.None);
    }

    // ---- D1: the user's own process does every byte ----------------------------------------------------------------------------

    /// <summary>R2: the ONLY commands A13 starts are the user children — <c>runuser -u me -- &lt;the installed binary&gt; archive …</c> —
    /// and root itself opens nothing under the agent's folder (it reads its own state, the boot id, the PAM stack).</summary>
    [Fact]
    [Critical]
    public async Task The_timer_never_moves_a_session_as_root()
    {
        var reads = new ReadRecordingFiles(_sandbox.Files);
        var (_, run, runner) = await PreviewAndRun(context: Context(files: reads));

        run.Succeeded.Should().BeTrue(run.Failure);
        runner.Requests.Should().NotBeEmpty();
        runner.Requests.Should().OnlyContain(r => r.Argv.Count > 5 && r.Argv[0] == "runuser" && r.Argv[1] == "-u" && r.Argv[2] == "me" && r.Argv[3] == "--" && r.Argv[4] == Installed && r.Argv[5] == "archive");
        runner.Requests.Select(Verb).Should().Equal("archive preview --json", "archive reach --json", "archive run --budget-seconds 1800 --run-id 20261006T120000Z-42 --json");
        runner.Requests.Should().OnlyContain(r => r.Environment is CommandEnvironment.Clean && r.StdinClosed);
        reads.Paths.Should().NotContain(p => p.Contains(".claude", StringComparison.Ordinal) || p.Contains(Base, StringComparison.Ordinal), "root never opens a session file nor the base");
    }

    /// <summary>D8: within <c>archive.urgentWithinDays</c> of the agent's own deletion the timer does not wait for idle.</summary>
    [Theory]
    [Additional]
    [InlineData(25, true, true)]
    [InlineData(10, true, false)]
    [InlineData(25, false, false)]
    public async Task An_urgent_backlog_does_not_wait_for_idle(double oldestDaysAgo, bool retentionKnown, bool urgent)
    {
        var preview = await Previewed(Children(preview: PreviewJson(oldestDaysAgo: oldestDaysAgo, retentionKnown: retentionKnown)));

        (preview.Urgent.Length > 0).Should().Be(urgent, preview.Urgent);
        if (urgent)
        {
            preview.Urgent.Should().Contain("claude-code");
        }
    }

    public static TheoryData<string, string> MalformedAnswers => new()
    {
        { "not json", "{ this is not json" },
        { "another schema", RunJson(RunReport() with { SchemaVersion = 99 }) },
        { "a negative count", RunJson(RunReport(copied: -1)) },
        { "a negative removal count alone", RunJson(RunReport() with { Agents = [RunReport().Agents[0] with { Removed = -1 }] }) },
        { "an agent the archive does not move", RunJson(RunReport(agent: "../evil")) },
        { "an outcome the archive does not answer", RunJson(RunReport(outcome: "exploded")) },
        { "a negative rate", RunJson(RunReport() with { FilesPerSecond = -1 }) },
        { "a count past the session cap", RunJson(RunReport(copied: 1_000_000)) },
    };

    [Theory]
    [Critical]
    [MemberData(nameof(MalformedAnswers))]
    public async Task A_malformed_child_answer_fails_A13_and_records_nothing_from_it(string why, string answer)
    {
        var (_, run, _) = await PreviewAndRun(Children(runLines: [Progress(1), answer]));

        run.Succeeded.Should().BeFalse(why);
        run.Count.Should().Be(0);
        run.FreedBytes.Should().BeNull();
        run.Removed.Should().BeEmpty();
    }

    private static ProcessEntry UserWorldProcess(int pid, long start, char state) =>
        new(pid, 1, "me", "wsl-care", state, 0, 0, Reading.Of(TimeSpan.FromHours(1)), Reading.Of(0.1), Reading.Of("/"), "wsl-care archive run", "other", false, false, false) { StartTicks = Reading.Of(start) };

    /// <summary>S-M1: a whole child killed at its ceiling — its worker stuck in the kernel on the base — leaves that worker in root's
    /// record (looked up while the tree is still whole, right before the kill), so no second child starts beside it.</summary>
    [Fact]
    [Additional]
    public async Task A_whole_child_killed_at_its_ceiling_leaves_its_stuck_worker_recorded_and_no_second_child_starts()
    {
        var runner = new RecordingCommandRunner()
            .Script(argv => Is(argv, "preview"), RecordingCommandRunner.Exited(0, PreviewJson()))
            .Script(argv => Is(argv, "reach"), new CommandOutcome.TimedOut(CapturedText.Empty, CapturedText.Empty, TimeSpan.FromSeconds(10)));

        var (_, run) = await Over(new LiveChildren(runner, _processes) { StuckVerb = "reach" });
        var next = await Previewed(new RecordingCommandRunner());

        run.Succeeded.Should().BeFalse();
        ArchiveChildren.Read(_sandbox.Paths, _sandbox.Files).Children.Should().Contain(c => c.Role == ArchiveChildren.Worker && c.Pid == 4243 && c.StartTicks == 9001);
        next.Skip.Should().Contain("stuck in the kernel");
    }

    // ---- S-m3: no child string reaches root's records unjudged ------------------------------------------------------------------

    /// <summary>S-m3: what root writes from a run's answer is closed — a skip rule is one the archive counts by, the run is ROOT's own
    /// run id; an answer that says otherwise is not believed and nothing of it is recorded.</summary>
    public static TheoryData<string, string> ForeignStrings => new()
    {
        { "a skip rule the archive does not count by", RunJson(RunReport() with { Agents = [RunReport().Agents[0] with { Skipped = [new SkipCount("evil\nrule /etc/shadow", 1, string.Empty, string.Empty)] }] }) },
        { "another run's id", RunJson(RunReport() with { RunId = "20261006T120000Z-99" }) },
        { "a run id that is no run id", RunJson(RunReport() with { RunId = "x\" -- /etc/shadow" }) },
    };

    /// <summary>The recorder's children as LIVE processes of the table: from its start until the call returns, the launcher (the pid
    /// the recorder announces, start 9000) and the product binary under it (the next pid, start 9001). A child of the stuck verb
    /// keeps its worker after the call — in state D, as a reader the share stopped serving is left after the kill.</summary>
    private sealed class LiveChildren(RecordingCommandRunner inner, List<ProcessEntry> table) : ICommandRunner
    {
        public string StuckVerb { get; init; } = string.Empty;

        public async Task<CommandOutcome> RunAsync(CommandRequest request, CancellationToken cancellationToken)
        {
            var outcome = await inner.RunAsync(Live(request), cancellationToken);
            Gone(request);
            return outcome;
        }

        public async Task<CommandOutcome> StreamAsync(CommandRequest request, Action<string> onStdoutLine, CancellationToken cancellationToken)
        {
            var outcome = await inner.StreamAsync(Live(request), onStdoutLine, cancellationToken);
            Gone(request);
            return outcome;
        }

        private CommandRequest Live(CommandRequest request) => request with
        {
            OnStarted = pid =>
            {
                table.Add(UserWorldProcess(pid, 9000, 'S'));
                table.Add(UserWorldProcess(pid + 1, 9001, Stuck(request) ? 'D' : 'S') with { ParentPid = pid });
                request.OnStarted(pid);
            },
        };

        private void Gone(CommandRequest request) =>
            table.RemoveAll(p => p.Pid == inner.StartedPid || (p.Pid == inner.StartedPid + 1 && !Stuck(request)));

        private bool Stuck(CommandRequest request) => StuckVerb.Length > 0 && Is(request.Argv, StuckVerb);
    }

    /// <summary>A13 previewed and run over <paramref name="runner"/> — any runner, a wrapped recorder too.</summary>
    private async Task<(ActionPreview Preview, ActionRun Run)> Over(ICommandRunner runner, ActionContext? context = null)
    {
        var action = new ArchiveAction();
        var ctx = context ?? Context();
        var commands = Commands(action, runner, ctx);
        var preview = await action.PreviewAsync(ctx, commands, CancellationToken.None);
        return (preview, await action.RunAsync(ctx, preview, commands, CancellationToken.None));
    }
}
