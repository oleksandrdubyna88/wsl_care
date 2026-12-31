using System.Globalization;

using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Suspects;
using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Config;
using WslCare.Core.Mcp;
using WslCare.Core.Processes;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Actions;

/// <summary>
/// A19 (plan E14 S2a, the owner's decision of 2026-10-08): stop the target user's IDLE MCP servers — no CPU for
/// <c>mcpWatchdog.idleMinutes</c> measured by identity over the timer's CPU history (the one A18 uses), an orphaned one after
/// <c>mcpWatchdog.orphanIdleMinutes</c>; by pid AND start through the shared signal path; a button bound to what its modal showed,
/// and automatic (on by default) under the daemon's dry-run rules.
/// </summary>
public sealed class McpServerStopTests : IDisposable
{
    private const string Boot = "6d1c1c5e-0000-4000-8000-000000000001";
    private const string Coai = "/home/me/.vscode-server/data/User/globalStorage/remsoftdev.connect-other-ais/coai-mcp";
    private const long Start = 4000;

    private readonly LinuxSandbox _sandbox = new("a19");
    private readonly ManualTimeProvider _clock = new(FixedTimeProvider.DefaultNow) { SteppedTimestamps = true };

    public McpServerStopTests() => _sandbox.Write("/proc/sys/kernel/random/boot_id", Boot + "\n");

    public void Dispose() => _sandbox.Dispose();

    private sealed class RecordingSignals : IProcessSignals
    {
        public List<ProcessIdentity> Asked { get; } = [];

        public Task<IReadOnlyList<SignalOutcome>> TerminateAllAsync(IReadOnlyList<ProcessIdentity> processes, TimeSpan grace, CancellationToken cancellationToken)
        {
            Asked.AddRange(processes);
            return Task.FromResult<IReadOnlyList<SignalOutcome>>([.. processes.Select(_ => new SignalOutcome.Ended(NeededKill: false))]);
        }
    }

    /// <summary>One process's <c>stat</c> and <c>status</c> as /proc answers them.</summary>
    private void Stat(int pid, long cpuTicks, int parent = 200, long start = Start, int tty = 0, int uid = 1000, string name = "coai-mcp")
    {
        _sandbox.Write($"/proc/{pid}/stat", string.Create(CultureInfo.InvariantCulture, $"{pid} ({name}) S {parent} {pid} {pid} {tty} -1 0 0 0 0 0 {cpuTicks} 0 0 0 20 0 1 0 {start} 0 0\n"));
        _sandbox.Write($"/proc/{pid}/status", string.Create(CultureInfo.InvariantCulture, $"Name:\t{name}\nState:\tS (sleeping)\nPPid:\t{parent}\nUid:\t{uid}\t{uid}\t{uid}\t{uid}\nRssAnon:\t30000 kB\nRssShmem:\t0 kB\n"));
    }

    /// <summary>The Claude Code session the servers run under (an AI agent of the target user).</summary>
    private static ProcessEntry Agent(int pid = 200) =>
        UserWorld.Process(pid, "/home/me/.local/bin/claude --resume", cwd: "/home/me/git/p", family: ProcessFamilies.AiAgents, ageHours: 48) with { StartTicks = Reading.Of(Start) };

    /// <summary>A coai-mcp server under <paramref name="parent"/> (pid 1 = re-parented to init).</summary>
    private static ProcessEntry Server(int pid = 300, int parent = 200, string user = "me", bool tty = false, long start = Start, bool orphaned = false) =>
        UserWorld.Process(pid, Coai, family: "vscode-server", user: user, tty: tty, ageHours: 6, orphaned: orphaned) with { ParentPid = parent, StartTicks = Reading.Of(start) };

    private ActionContext Context(IReadOnlyList<ProcessEntry> processes, IProcessSignals? signals = null, RunTrigger trigger = RunTrigger.Cli, ShownList? shown = null)
    {
        var config = ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config;
        return new ActionContext(_sandbox.Paths, _sandbox.Files, _clock, config, trigger, new TargetUserResult.Found(new TargetUser("me", 1000, "/home/me"), "test"))
        {
            Processes = _ => Reading.Of(UserWorld.Snapshot(processes)),
            Signals = signals ?? new RecordingSignals(),
            ShownProcesses = shown ?? ShownList.None,
        };
    }

    private async Task<ActionPreview> Preview(IReadOnlyList<ProcessEntry> processes, RunTrigger trigger = RunTrigger.Cli, ShownList? shown = null)
    {
        var action = new McpServerStop();
        var context = Context(processes, trigger: trigger, shown: shown);
        return await action.PreviewAsync(context, new ActionCommands(action, new RecordingCommandRunner(), context.TargetUser, []), CancellationToken.None);
    }

    /// <summary>What every timer run does: record the CPU ticks of the AI-agent processes AND the WATCHED MCP servers (the
    /// configuration's, as <c>ActionEngine</c> passes them) by identity.</summary>
    private void Record(IReadOnlyList<ProcessEntry> processes) =>
        AgentCpuHistory.Record(_sandbox.Paths, _sandbox.Files, processes, SampleTime.Of(_clock), ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config).Should().BeEmpty();

    private const string CredsPath = "/home/me/.local/bin/creds-mcp";

    /// <summary>A user-added MCP program (<c>mcpServers.programs</c>, plan E14 S2c) under <paramref name="parent"/>.</summary>
    private static ProcessEntry Creds(int pid, int parent = 200, string user = "me", bool orphaned = false) =>
        UserWorld.Process(pid, CredsPath, user: user, ageHours: 6, orphaned: orphaned) with { ParentPid = parent, StartTicks = Reading.Of(Start) };

    private void Programs(string json) => _sandbox.Write("/etc/wsl-care/config.json", $"{{ \"mcpServers\": {{ \"programs\": {json} }} }}");

    [Fact]
    [Critical]
    public async Task A_user_program_is_watched_measured_and_stopped_when_idle_like_a_catalogue_server()
    {
        Stat(200, cpuTicks: 9000, parent: 100, name: "claude");
        Stat(330, cpuTicks: 500, name: "creds-mcp");
        var processes = new[] { Agent(), Creds(330) };

        var unlisted = await IdleFor(TimeSpan.FromHours(2), processes);
        Programs("[\"creds-mcp\"]");
        var listed = await IdleFor(TimeSpan.FromHours(2), processes);

        unlisted.Count.Should().Be(0, "a program nobody listed is no MCP server");
        var target = listed.Targets.Should().ContainSingle().Subject;
        target.Key.Should().Be("330:4000:500:1000", "the same identity the signal path re-checks as for a catalogue server");
        target.Note.Should().Contain("creds-mcp").And.Contain("Claude Code").And.Contain("/mcp");
        McpSettings.From(ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config).Watched.Should().Contain(s => s.Name == "creds-mcp")
            .Which.Logs.Should().BeOfType<McpLogLayout.None>("its log layout is unknown: starts are the live-younger lower bound");
    }

    [Fact]
    [Additional]
    public async Task An_orphaned_instance_of_a_user_program_is_never_stopped()
    {
        // coai plan round 2026-10-08 (session 563a1e95): a user-chosen file name is not as specific as a catalogue server's, so
        // once no agent holds the process it may be an unrelated program of the same name.
        Programs("[\"creds-mcp\"]");
        Stat(300, cpuTicks: 500, parent: 1);
        Stat(330, cpuTicks: 500, parent: 1, name: "creds-mcp");
        Stat(340, cpuTicks: 500, parent: 900, name: "creds-mcp");

        var preview = await IdleFor(TimeSpan.FromHours(2), [Server(300, parent: 1, orphaned: true), Creds(330, parent: 1, orphaned: true), Creds(340, parent: 900, orphaned: true)]);

        preview.Targets.Select(t => SuspectSignals.Shown(t.Key)).Should().Equal(["300:4000"], "the catalogue server's orphan is still a target");
        preview.Basis.Should().Contain($"2 because {McpServerStop.UserProgramOrphan}");
    }

    /// <summary>The server idle across two timer sightings <paramref name="apart"/> apart.</summary>
    private async Task<ActionPreview> IdleFor(TimeSpan apart, IReadOnlyList<ProcessEntry> processes)
    {
        Record(processes);
        _clock.Advance(apart);
        Record(processes);
        return await Preview(processes);
    }

    [Fact]
    [Critical]
    public async Task An_mcp_server_idle_for_longer_than_the_key_is_a_target_by_pid_and_start()
    {
        Stat(200, cpuTicks: 9000, parent: 100, name: "claude");
        Stat(300, cpuTicks: 500);

        var early = await IdleFor(TimeSpan.FromMinutes(30), [Agent(), Server()]);
        _clock.Advance(TimeSpan.FromMinutes(31));
        var late = await Preview([Agent(), Server()]);

        early.Count.Should().Be(0, "30 minutes without CPU is under the default 60");
        var target = late.Targets.Should().ContainSingle().Subject;
        target.Key.Should().Be("300:4000:500:1000", "the identity the signal path re-checks: pid, start ticks, CPU ticks, uid");
        target.Note.Should().Contain("coai-mcp").And.Contain("Claude Code").And.Contain("/mcp");
    }

    [Fact]
    [Additional]
    public async Task An_orphaned_mcp_server_needs_only_the_orphan_idle_minutes_and_a_user_manager_child_is_not_orphaned_enough()
    {
        Stat(300, cpuTicks: 500, parent: 1);
        Stat(310, cpuTicks: 500, parent: 900);
        Stat(320, cpuTicks: 500);
        Stat(200, cpuTicks: 9000, parent: 100, name: "claude");
        var orphan = Server(300, parent: 1, orphaned: true);
        var userManagerChild = Server(310, parent: 900, orphaned: true);
        var underAgent = Server(320);

        var preview = await IdleFor(TimeSpan.FromMinutes(11), [Agent(), orphan, userManagerChild, underAgent]);

        preview.Targets.Select(t => SuspectSignals.Shown(t.Key)).Should().Equal(["300:4000"],
            "a server re-parented to INIT is orphaned after 10 min; one started by the user's systemd manager (the consultation: an 'orphan' by the snapshot's rule, but its client may live) and one under its agent need the full 60");
    }

    [Fact]
    [Critical]
    public async Task Another_users_or_roots_server_and_agent_processes_are_never_targets()
    {
        Stat(200, cpuTicks: 9000, parent: 100, name: "claude");
        Stat(300, cpuTicks: 500, uid: 1001);
        Stat(310, cpuTicks: 500, uid: 0);
        var processes = new[] { Agent(), Server(300, user: "other"), Server(310, user: "root") };

        var preview = await IdleFor(TimeSpan.FromHours(2), processes);

        preview.Count.Should().Be(0, "only the target user's servers, never root's, and an agent (idle as it is) is never an MCP server");
    }

    [Fact]
    [Critical]
    public async Task A_server_with_a_terminal_or_a_child_or_a_stale_snapshot_is_kept()
    {
        // The risk consultation (2026-10-08): a server waiting on a child (coai-mcp's reviewers run as child CLIs) spends no CPU
        // of its own; a pid whose snapshot start differs from /proc is another process; a terminal is the shared path's guard.
        Stat(200, cpuTicks: 9000, parent: 100, name: "claude");
        Stat(300, cpuTicks: 500, tty: 34816);
        Stat(310, cpuTicks: 500);
        Stat(311, cpuTicks: 100, parent: 310, name: "codex");
        Stat(320, cpuTicks: 500);
        var processes = new[]
        {
            Agent(), Server(300, tty: true), Server(310),
            UserWorld.Process(311, "/usr/bin/codex exec", ageHours: 1) with { ParentPid = 310 },
            Server(320, start: Start + 5),
        };

        var preview = await IdleFor(TimeSpan.FromHours(2), processes);

        preview.Count.Should().Be(0);
        preview.Basis.Should().Contain(McpServerStop.HasTerminal).And.Contain(McpServerStop.HasChild).And.Contain(McpServerStop.NotTheSnapshot);
    }

    [Fact]
    [Critical]
    public async Task A_button_run_ends_only_what_its_modal_showed()
    {
        Stat(200, cpuTicks: 9000, parent: 100, name: "claude");
        Stat(300, cpuTicks: 500);
        Stat(310, cpuTicks: 500);
        var processes = new[] { Agent(), Server(300), Server(310) };
        await IdleFor(TimeSpan.FromHours(2), processes);

        var unbound = await Preview(processes, RunTrigger.Manual);
        var bound = await Preview(processes, RunTrigger.Manual, new ShownList(Given: true, new HashSet<string>(["310:4000"], StringComparer.Ordinal)));
        var signals = new RecordingSignals();
        var action = new McpServerStop();
        var context = Context(processes, signals, RunTrigger.Manual, new ShownList(Given: true, new HashSet<string>(["310:4000"], StringComparer.Ordinal)));
        var run = await action.RunAsync(context, bound, new ActionCommands(action, new RecordingCommandRunner(), context.TargetUser, []), CancellationToken.None);

        unbound.Refusal.Should().Be(McpServerStop.ButtonNeedsShownProcesses);
        bound.Targets.Select(t => SuspectSignals.Shown(t.Key)).Should().Equal(["310:4000"]);
        signals.Asked.Should().Equal([new ProcessIdentity(310, Start)], "by pid AND start, and only what the modal showed");
        run.Removed.Should().ContainSingle().Which.Note.Should().StartWith("ended on SIGTERM");
    }

    [Fact]
    [Additional]
    public async Task A_server_that_started_a_child_after_the_preview_is_not_signalled()
    {
        // coai code round 2026-10-08, finding 2: the child guard ran at the preview only; a server that started work since then
        // (a child it waits on, spending no CPU of its own) passed every re-check of the signal path.
        Stat(200, cpuTicks: 9000, parent: 100, name: "claude");
        Stat(300, cpuTicks: 500);
        var processes = new[] { Agent(), Server() };
        var preview = await IdleFor(TimeSpan.FromHours(2), processes);
        var signals = new RecordingSignals();
        var action = new McpServerStop();
        var now = Context([.. processes, UserWorld.Process(311, "/usr/bin/codex exec", ageHours: 0.01) with { ParentPid = 300 }], signals);

        var run = await action.RunAsync(now, preview, new ActionCommands(action, new RecordingCommandRunner(), now.TargetUser, []), CancellationToken.None);

        preview.Count.Should().Be(1, "it was idle and childless at the preview");
        signals.Asked.Should().BeEmpty("a child appeared since: it may be waiting on that work");
        run.NotRemoved.Should().ContainSingle().Which.Note.Should().Contain(McpServerStop.HasChild);
    }

    // ---------- E14 S2b: A19's BUSY half — busy without a log write for mcpWatchdog.busyMinutes, by ROOT's ledger ----------

    /// <summary>A ledger holding pid <paramref name="pid"/>'s busy streak, <paramref name="busyFor"/> long, its newest point
    /// <paramref name="newest"/> old — written as root's (the state directory) or, with <paramref name="users"/>, as an
    /// unprivileged status's own.</summary>
    private void BusyLedger(TimeSpan busyFor, TimeSpan newest, int pid = 300, long start = Start, string boot = Boot, bool users = false)
    {
        _clock.Advance(TimeSpan.FromHours(3));
        var now = SampleTime.Of(_clock);
        var entry = new McpCpuEntry(pid, start, [new McpCpuPoint(400, now.Wall - newest, now.MonotonicMs - (long)newest.TotalMilliseconds)])
        {
            BusySinceWall = now.Wall - busyFor,
            BusySinceMs = now.MonotonicMs - (long)busyFor.TotalMilliseconds,
        };
        var folder = users ? _sandbox.Paths.UserStateDirectory : _sandbox.Paths.StateDirectory;
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(_sandbox.Paths.Rules.Join(folder, McpCpuLedger.FileName), McpCpuLedger.Serialise(new McpCpuFile(SchemaVersion.Current, boot, [entry])));
    }

    [Theory]
    [Critical]
    [InlineData("shorter than the key")]
    [InlineData("stale evidence")]
    [InlineData("another boot")]
    [InlineData("another process")]
    [InlineData("a user's own ledger")]
    public async Task Busy_evidence_older_than_the_interval_maximum_or_from_a_users_ledger_or_another_boot_selects_nothing(string change)
    {
        Stat(200, cpuTicks: 9000, parent: 100, name: "claude");
        Stat(300, cpuTicks: 500);
        BusyLedger(
            change == "shorter than the key" ? TimeSpan.FromMinutes(20) : TimeSpan.FromMinutes(40),
            change == "stale evidence" ? TimeSpan.FromMinutes(25) : TimeSpan.FromMinutes(5),
            start: change == "another process" ? Start + 1 : Start,
            boot: change == "another boot" ? "6d1c1c5e-0000-4000-8000-000000000002" : Boot,
            users: change == "a user's own ledger");

        var preview = await Preview([Agent(), Server()]);

        preview.Targets.Should().BeEmpty($"{change}: no evidence A19 may act on");
    }

    [Fact]
    [Critical]
    public async Task A_busy_target_is_signalled_although_its_cpu_moved_and_A11_A18_and_idle_targets_still_refuse_a_moved_cpu()
    {
        Stat(200, cpuTicks: 9000, parent: 100, name: "claude");
        Stat(300, cpuTicks: 500);
        Stat(310, cpuTicks: 500);
        var processes = new[] { Agent(), Server(300), Server(310) };
        Record(processes);
        _clock.Advance(TimeSpan.FromHours(2));
        Record(processes);
        BusyLedger(TimeSpan.FromMinutes(40), newest: TimeSpan.FromMinutes(5), pid: 310);
        // 310 burns: its ticks moved since the history's last sighting, so it is no IDLE target — only the busy evidence selects it.
        Stat(310, cpuTicks: 600);
        var preview = await Preview(processes);
        Stat(300, cpuTicks: 900);
        Stat(310, cpuTicks: 900);
        var signals = new RecordingSignals();
        var action = new McpServerStop();
        var context = Context(processes, signals);

        var run = await action.RunAsync(context, preview, new ActionCommands(action, new RecordingCommandRunner(), context.TargetUser, []), CancellationToken.None);

        preview.Targets.Select(t => (t.Key, t.Kind)).Should().BeEquivalentTo([("300:4000:500:1000", "process"), ("310:4000:600:1000", McpServerStop.BusyKind)]);
        signals.Asked.Should().Equal([new ProcessIdentity(310, Start)], "a busy server moves its CPU by definition; the idle one that moved is kept");
        run.NotRemoved.Should().ContainSingle().Which.Note.Should().Contain("used CPU");
    }
}
