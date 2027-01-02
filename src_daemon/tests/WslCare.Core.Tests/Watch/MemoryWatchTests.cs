using System.Globalization;
using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Collect;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Json;
using WslCare.Core.Processes;
using WslCare.Core.Records;
using WslCare.Core.Thresholds;
using WslCare.Core.Watch;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Watch;

/// <summary>
/// #250: the kernel's failed allocations. The watch answers one within its five minutes with A2, once in the cooldown, and loses none;
/// an act between two full runs does not take a failure out of the next full run's verdict. The kernel log is a list of instants that
/// answers the real question's <c>--since</c>; A2 runs through the real engine, and <c>sysctl</c> is a recorded command.
/// </summary>
public sealed class MemoryWatchTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 10, 9, 8, 0, 0, TimeSpan.Zero);

    private readonly LinuxSandbox _sandbox = new LinuxSandbox("memory-watch").Load(0.1, 0.1, 0.1, 8).Memory(16_000_000, 12_000_000, 9_000_000, order7Blocks: 40);
    private readonly ManualTimeProvider _clock = new(Start) { SteppedTimestamps = true };
    private readonly List<DateTimeOffset> _failures = [];
    private readonly List<DateTimeOffset> _compacted = [];
    private Func<CommandOutcome>? _journal;
    private int _sysctlExit;

    public MemoryWatchTests() => Configure("""{ "dryRun": false }""");

    public void Dispose() => _sandbox.Dispose();

    private void Configure(string json)
    {
        _sandbox.Write("/etc/wsl-care/config.json", json);
        _sandbox.Write("/var/lib/wsl-care/" + DryRunWindow.FileName, JsonSerializer.Serialize(new FirstTimerRun(SchemaVersion.Current, Start - TimeSpan.FromDays(8)), WslCareJsonContext.Default.FirstTimerRun));
    }

    private RecordingCommandRunner Commands() =>
        new RecordingCommandRunner { Default = new CommandOutcome.FailedToStart("not installed in this test") }
            .ScriptEffect(argv => argv.Contains("--dmesg"), request => _journal?.Invoke() ?? KernelLog(request.Argv))
            .ScriptEffect(argv => argv.Contains("vm.compact_memory=1"), _ =>
            {
                _compacted.Add(_clock.GetUtcNow());
                return RecordingCommandRunner.Exited(_sysctlExit);
            });

    /// <summary>The failures since the asked second; journalctl's "no match" is exit 1 with nothing printed.</summary>
    private CommandOutcome KernelLog(IReadOnlyList<string> argv)
    {
        var since = long.Parse(argv[argv.ToList().IndexOf("--since") + 1].TrimStart('@'), CultureInfo.InvariantCulture);
        var lines = _failures.Where(f => f.ToUnixTimeSeconds() >= since).Select(_ => "kworker/0:1: page allocation failure: order:7, mode:0xdc0\n").ToList();
        return RecordingCommandRunner.Exited(lines.Count == 0 ? 1 : 0, string.Concat(lines));
    }

    private async Task<MemoryWatchResult> Watch(bool timer = true, IFileSystem? through = null)
    {
        var files = through ?? _sandbox.Files;
        var context = new WatchContext(_sandbox.Paths, files, Commands(), _clock, new FakeProbe(HostSide.Wsl, _clock), ConfigLoader.Load(_sandbox.Paths, files),
            new FakeProcessTable().Alive(4242, Start), 4242, ActionRegistry.Product, timer);
        return (await WatchRun.RunAsync(context, CancellationToken.None)).Memory.Should().ContainSingle().Subject;
    }

    private async Task<MemoryWatchResult> WatchAfter(int minutes)
    {
        _clock.Advance(TimeSpan.FromMinutes(minutes));
        return await Watch();
    }

    private void Fails() => _failures.Add(_clock.GetUtcNow());

    private void Recorded(DateTimeOffset at, RecordedKind kind, RunTrigger trigger = RunTrigger.Timer, RunOutcome outcome = RunOutcome.Completed) =>
        new RunRecordWriter(_sandbox.Paths, _sandbox.Files).Append(new RunRecord(SchemaVersion.Current, RunId.New(at, 7), trigger, at, at.AddMinutes(1), outcome, [], kind));

    [Fact]
    [Critical]
    public async Task A_failed_allocation_is_answered_by_one_recorded_compaction_and_a_later_one_waits_for_the_cooldown()
    {
        Fails();
        var first = await WatchAfter(5);
        var quiet = await WatchAfter(5);
        Fails();
        var waiting = await WatchAfter(5);
        var after = await WatchAfter(20);

        first.Acts.Should().ContainSingle(first.Reason).Which.Should().BeOfType<ActResult.Done>();
        quiet.Reason.Should().Contain("no failed allocation");
        waiting.Acts.Should().BeEmpty();
        waiting.Reason.Should().Contain("memory.allocationFailureCooldownMinutes");
        after.Acts.Should().ContainSingle("the failure inside the cooldown was not lost");
        _compacted.Should().Equal([Start.AddMinutes(5), Start.AddMinutes(35)]);
        RunHistory.Read(_sandbox.Paths, _sandbox.Files).Records.Should().HaveCount(2).And.OnlyContain(r => r.Kind == RecordedKind.Act && r.Actions.Single().Id == "A2");
    }

    [Fact]
    [Critical]
    public async Task A_failure_while_A2_is_started_and_one_before_a_check_by_hand_are_still_answered()
    {
        Fails();
        _clock.Advance(TimeSpan.FromMinutes(5));
        var asked = false;
        _journal = () =>
        {
            // The first answer is given, and the next failure comes before A2 runs.
            var answer = RecordingCommandRunner.Exited(0, "page allocation failure: order:7\n");
            if (!asked)
            {
                asked = true;
                _clock.Advance(TimeSpan.FromSeconds(2));
                Fails();
                _clock.Advance(TimeSpan.FromSeconds(2));
            }

            return answer;
        };
        await Watch();
        _journal = null;
        _clock.Advance(TimeSpan.FromMinutes(10));
        Recorded(_clock.GetUtcNow(), RecordedKind.Collect, RunTrigger.Cli);

        var next = await WatchAfter(25);

        next.Acts.Should().ContainSingle(next.Reason);
        _compacted.Should().HaveCount(2);
    }

    [Theory]
    [Critical]
    [InlineData("no timer", "--timer")]
    [InlineData("""{ "dryRun": true }""", "dryRun is on")]
    [InlineData("""{ "dryRun": false, "auto": { "A2": false } }""", "auto.A2 is off")]
    [InlineData("unreadable log", "the kernel log was not read")]
    public async Task Nothing_runs_without_the_timer_in_a_dry_run_with_the_switch_off_or_without_the_kernel_log(string how, string said)
    {
        if (how.StartsWith('{'))
        {
            Configure(how);
        }

        Fails();
        _clock.Advance(TimeSpan.FromMinutes(5));
        _journal = how == "unreadable log" ? () => RecordingCommandRunner.Exited(1, stderr: "No journal files were opened due to insufficient permissions.") : null;

        var result = await Watch(timer: how != "no timer");

        result.Acts.Should().BeEmpty();
        result.Reason.Should().Contain(said);
        _compacted.Should().BeEmpty();
    }

    [Fact]
    [Additional]
    public async Task It_needs_no_switch_of_the_MCP_servers()
    {
        Configure("""{ "dryRun": false, "auto": { "A19": false, "A21": false } }""");
        Fails();

        (await WatchAfter(5)).Acts.Should().ContainSingle();
    }

    /// <summary>The run lock, busy from its second take on: another run took it between the watch's sample and its act.</summary>
    private sealed class LockTakenLater(IFileSystem inner) : DelegatingFileSystem(inner)
    {
        private int _takes;

        public override ExclusiveLock TryLockExclusive(string lockPath) =>
            ++_takes >= 2 ? new ExclusiveLock.Busy("a full run took it (a test)") : base.TryLockExclusive(lockPath);
    }

    [Fact]
    [Additional]
    public async Task A_lost_lock_uses_up_neither_the_failure_nor_the_cooldown()
    {
        Fails();
        _clock.Advance(TimeSpan.FromMinutes(5));

        var lost = await Watch(through: new LockTakenLater(_sandbox.Files));
        var next = await WatchAfter(5);

        lost.Acts.Should().BeEmpty();
        lost.Reason.Should().Contain("lock");
        next.Acts.Should().ContainSingle(next.Reason);
    }

    [Theory]
    [Critical]
    [InlineData("act")]
    [InlineData("interrupted full run")]
    [InlineData("full run before the clock went back")]
    public async Task A_full_run_reports_a_failure_that_came_before_another_run_since_the_last_full_run(string between)
    {
        Recorded(Start, RecordedKind.Collect);
        _failures.Add(Start.AddMinutes(10));
        Recorded(
            between.Contains("clock", StringComparison.Ordinal) ? Start.AddHours(6) : Start.AddMinutes(15),
            between == "act" ? RecordedKind.Act : RecordedKind.Collect,
            outcome: between.StartsWith("interrupted", StringComparison.Ordinal) ? RunOutcome.Interrupted : RunOutcome.Completed);
        _clock.Advance(TimeSpan.FromHours(4));
        var context = new CollectContext(_sandbox.Paths, _sandbox.Files, Commands(), _clock, new FakeProbe(HostSide.Wsl, _clock), ConfigLoader.Load(_sandbox.Paths, _sandbox.Files), 4242, RunTrigger.Cli);

        var run = await CollectRun.RunAsync(context, CancellationToken.None);

        run.Detail!.Thresholds.Single(v => v.Id == "kernel.allocationFailures").Level.Should().Be(Level.Critical);
    }

    private async Task<CollectResult> FullRun(RunTrigger trigger) =>
        await CollectRun.RunAsync(new CollectContext(_sandbox.Paths, _sandbox.Files, Commands(), _clock, new FakeProbe(HostSide.Wsl, _clock), ConfigLoader.Load(_sandbox.Paths, _sandbox.Files), 4242, trigger) { Actions = ActionRegistry.Product, Processes = new FakeProcessTable().Alive(4242, Start) }, CancellationToken.None);

    [Fact]
    [Critical]
    public async Task A_compaction_that_failed_has_answered_nothing_and_is_tried_again_after_the_cooldown()
    {
        _sysctlExit = 1;
        Fails();
        var failed = await WatchAfter(5);
        _sysctlExit = 0;
        var waiting = await WatchAfter(5);
        var again = await WatchAfter(30);
        var quiet = await WatchAfter(35);

        failed.Reason.Should().Contain("did not succeed");
        waiting.Acts.Should().BeEmpty();
        again.Reason.Should().Contain("A2 ran");
        quiet.Reason.Should().Contain("no failed allocation");
        _compacted.Should().HaveCount(2);
    }

    /// <summary>The limit is judged over DMA32 and Normal together; the sandbox's DMA32 is empty and its DMA is not.</summary>
    [Theory]
    [Critical]
    [InlineData("""{ "dryRun": false }""", 3, true)]
    [InlineData("""{ "dryRun": false }""", 4, false)]
    [InlineData("""{ "dryRun": false, "thresholds": { "order7ActBlocks": 2 } }""", 1, true)]
    [InlineData("""{ "dryRun": false, "thresholds": { "order7ActBlocks": 2 } }""", 2, false)]
    public async Task The_timers_full_run_compacts_at_once_below_the_limit_of_large_blocks(string config, int blocks, bool compacts)
    {
        Configure(config);
        _sandbox.Memory(16_000_000, 12_000_000, 9_000_000, blocks);

        await FullRun(RunTrigger.Timer);

        _compacted.Should().HaveCount(compacts ? 1 : 0);
    }

    [Fact]
    [Critical]
    public async Task The_full_run_reports_a_failure_the_watch_has_answered_and_does_not_compact_for_it_again()
    {
        Fails();
        await WatchAfter(5);
        _clock.Advance(TimeSpan.FromHours(1));

        var run = await FullRun(RunTrigger.Timer);

        run.Detail!.Thresholds.Single(v => v.Id == "kernel.allocationFailures").Level.Should().Be(Level.Critical);
        _compacted.Should().ContainSingle();
    }

    [Theory]
    [Critical]
    [InlineData("""{ "dryRun": true }""", "the setting dryRun is on")]
    [InlineData("""{ "dryRun": false }""", "the dry-run week has not started")]
    [InlineData("""{ "dryRun": false, "auto": { "A2": false } }""", "auto.A2 is off")]
    public async Task A_check_by_hand_says_why_the_timer_may_not_compact_and_does_not_start_the_first_week(string config, string why)
    {
        Configure(config);
        var stamp = _sandbox.Paths.DistroPath("/var/lib/wsl-care/" + DryRunWindow.FileName);
        File.Delete(stamp);
        Fails();
        _clock.Advance(TimeSpan.FromMinutes(5));

        var run = await FullRun(RunTrigger.Cli);

        run.Detail!.Thresholds.Single(v => v.Id == "kernel.allocationFailures").Reason.Should().Contain(why);
        File.Exists(stamp).Should().BeFalse();
    }
}
