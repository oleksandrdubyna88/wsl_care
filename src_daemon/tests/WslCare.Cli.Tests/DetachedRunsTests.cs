using System.Globalization;
using System.Text.Json;

using FluentAssertions;

using WslCare.Cli.Commands;
using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Json;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Records;
using WslCare.Core.Systemd;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// E6.S1 in-process (plan §15j B2, M2, M4, M9; §15k #1 / #2 / #8 / #14 / #17 / #18): <c>act … --confirm --detach</c> and
/// <c>collect --detach</c> (refusals 69 / 73 / 75 / 76 / 79, the request written, the unit started, a failed start removing the
/// request with 71, the <c>accepted</c> answer), <c>--only -</c> (the list on stdin under a byte cap and a time ceiling),
/// <c>act --request</c> (80 for no request, a refused run RECORDED, the run recorded under its request's id, the request gone)
/// and <c>act --stop</c> (only a wedged run, only through systemd, only when its process lives in one of the two units).
/// </summary>
public sealed class DetachedRunsTests : IDisposable
{
    private static readonly DateTimeOffset Now = DetachedRunHarness.Now;

    private readonly DetachedRunHarness _harness = new("detach-cli");

    public void Dispose() => _harness.Dispose();

    private LinuxSandbox Sandbox => _harness.Sandbox;

    private RecordingCommandRunner Runner => _harness.Runner;

    private CliHost Host(ProcessPrivilege? privilege = null, string stdin = "") => _harness.Host(privilege, stdin);

    private static string Names(int count) => string.Concat(Enumerable.Range(0, count).Select(i => i.ToString("x64", CultureInfo.InvariantCulture) + "\n"));

    private IReadOnlyList<RunRequestRead> Requests() => _harness.Requests();

    private IReadOnlyList<RunRecord> History() => _harness.History();

    private IEnumerable<string> Starts() => Runner.Commands.Where(c => c.StartsWith("systemctl start", StringComparison.Ordinal));

    private static HandOffReport HandOff(string stdout) => JsonSerializer.Deserialize(stdout, WslCareJsonContext.Default.HandOffReport)!;

    private RunRequestFile Plant(string kind, IReadOnlyList<string> actions, TimeSpan age, int pid = 77) => _harness.Plant(kind, actions, age, pid);

    // ---------- --detach ----------

    [Fact]
    [Critical]
    public void A_confirmed_detach_writes_the_request_starts_its_unit_and_answers_accepted_at_once()
    {
        var (exit, stdout, stderr) = CliRun.Over(Host(), "act", "A10", "--confirm", "--manual", "--detach", "--json");

        exit.Should().Be((int)ExitCode.Ok, stderr);
        var answer = HandOff(stdout);
        answer.Result.Should().Be("accepted");
        answer.Kind.Should().Be("act");
        answer.Unit.Should().Be($"wsl-care-act@{answer.RunId}.service");
        answer.ProductVersion.Should().Be(Program.VersionText);
        var request = Requests().Should().ContainSingle().Which.Should().BeOfType<RunRequestRead.Parsed>().Subject.File;
        request.RunId.Text.Should().Be(answer.RunId, "the run records itself under the id the panel was given");
        request.Actions.Should().Equal("A10");
        request.Trigger.Should().Be(RunTrigger.Manual);
        Runner.Commands.Should().Equal($"systemctl start --no-block {answer.Unit}");
        History().Should().BeEmpty("nothing ran here: the unit runs it");
    }

    [Fact]
    [Critical]
    public void A_detach_while_a_run_is_queued_is_busy_and_writes_nothing()
    {
        // Within its grace: the unit may not have taken it yet (E6.S1 review D1 — an older one would be swept first).
        var queued = Plant("act", ["A9"], TimeSpan.FromSeconds(10));

        var (exit, _, stderr) = CliRun.Over(Host(), "act", "A10", "--confirm", "--detach");

        exit.Should().Be((int)ExitCode.Busy);
        stderr.Should().Contain("busy:").And.Contain(queued.RunId.Text);
        Requests().Should().ContainSingle();
        Starts().Should().BeEmpty();
    }

    /// <summary>E6.S1 review D1: an ORPHANED request — its unit gone (a distro stop dropped the job, a detach killed before its
    /// start) — blocked every detach, the panel's only remedy, until a root collect swept it hours later. The detach sweeps it
    /// itself, under the lock, once its grace is over.</summary>
    [Fact]
    [Critical]
    public void A_detach_sweeps_an_orphaned_request_whose_unit_is_gone_and_is_accepted()
    {
        var orphan = Plant("act", ["A9"], TimeSpan.FromMinutes(2), pid: 60);
        Runner.Script(UnitCommands.Show(orphan.RunId).Argv, 0, "ActiveState=inactive\nJob=\n");

        var (exit, stdout, stderr) = CliRun.Over(Host(), "act", "A10", "--confirm", "--detach", "--json");

        exit.Should().Be((int)ExitCode.Ok, stderr);
        var answer = HandOff(stdout);
        History().Should().ContainSingle().Which.Should().Match<RunRecord>(r => r.RunId == orphan.RunId && r.Outcome == RunOutcome.Interrupted);
        Requests().Should().ContainSingle().Which.Should().BeOfType<RunRequestRead.Parsed>().Which.File.RunId.Text.Should().Be(answer.RunId);
    }

    /// <summary>E6.S1 review D6: a start that TIMED OUT may have queued the job — the unit is asked before anything is removed.</summary>
    [Theory]
    [Critical]
    [InlineData("ActiveState=inactive\nJob=17\n", 0, (int)ExitCode.Ok, "accepted", true)]
    [InlineData("ActiveState=inactive\nJob=\n", 0, (int)ExitCode.DetachStartFailed, "", false)]
    [InlineData("", 1, (int)ExitCode.Ok, "unknown", true)]
    public void A_timed_out_start_asks_the_unit_before_it_removes_the_request(string show, int showExit, int expected, string result, bool kept)
    {
        Runner.Script(argv => argv is ["systemctl", "start", ..], new CommandOutcome.TimedOut(CapturedText.Empty, CapturedText.Empty, UnitCommands.StartCeiling));
        Runner.Script(argv => argv is ["systemctl", "show", ..], RecordingCommandRunner.Exited(showExit, show, showExit == 0 ? string.Empty : "Failed to connect to bus"));

        var (exit, stdout, stderr) = CliRun.Over(Host(), "act", "A10", "--confirm", "--detach", "--json");

        exit.Should().Be(expected, stderr);
        if (result.Length > 0)
        {
            HandOff(stdout).Result.Should().Be(result);
        }

        Requests().Should().HaveCount(kept ? 1 : 0);
    }

    [Fact]
    [Critical]
    public void A_unit_that_will_not_start_takes_its_request_with_it_and_exits_71()
    {
        Runner.Script(argv => argv is ["systemctl", "start", ..], RecordingCommandRunner.Exited(5, stderr: "Unit wsl-care-act@.service not found."));

        var (exit, stdout, stderr) = CliRun.Over(Host(), "act", "A10", "--confirm", "--detach", "--json");

        exit.Should().Be((int)ExitCode.DetachStartFailed);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("did not succeed").And.Contain("not found").And.Contain("the request was removed");
        Requests().Should().BeEmpty("no orphaned request (plan §15k #1)");
    }

    /// <summary>E7.S2b review A-H1: a detached A18 button run carries the processes its modal showed into the request, and
    /// the template unit's run reads them back.</summary>
    [Fact]
    [Additional]
    public void A_detached_a18_run_carries_its_shown_processes_into_the_request()
    {
        var (exit, _, stderr) = CliRun.Over(Host(), "act", "A18", "--confirm", "--manual", "--detach", "--process", "10:4000");

        exit.Should().Be((int)ExitCode.Ok, stderr);
        Requests().Should().ContainSingle().Which.Should().BeOfType<RunRequestRead.Parsed>().Which.File.ShownProcesses.Should().Equal("10:4000");
    }

    // ---------- --only - (stdin) ----------

    [Fact]
    [Critical]
    public void Ten_thousand_names_on_stdin_reach_the_request_as_the_shown_list()
    {
        var (exit, _, stderr) = CliRun.Over(Host(stdin: Names(ShownList.MaxNames)), "act", "A4", "--confirm", "--detach", "--only", "-");

        exit.Should().Be((int)ExitCode.Ok, stderr);
        Requests().Should().ContainSingle().Which.Should().BeOfType<RunRequestRead.Parsed>().Which.File.Shown.Should().HaveCount(ShownList.MaxNames);
    }

    [Fact]
    [Additional]
    public void Stdin_with_no_end_within_the_ceiling_is_refused_never_waited_on()
    {
        using var never = new NeverEndingStream();
        var host = Host() with { StandardInput = () => never, StdinCeiling = TimeSpan.FromMilliseconds(300) };

        var started = DateTime.UtcNow;
        var (exit, _, stderr) = CliRun.Over(host, "act", "A4", "--confirm", "--detach", "--only", "-");

        (DateTime.UtcNow - started).Should().BeLessThan(TimeSpan.FromSeconds(10));
        exit.Should().Be((int)ExitCode.Usage);
        stderr.Should().Contain("had no end within 0.3 s");
        Requests().Should().BeEmpty();
    }

    [Fact]
    [Critical]
    public void A_request_that_meets_the_lock_is_recorded_refused_and_removed_never_a_silent_busy()
    {
        // The accepted run waits for the lock (retro round over PR #11, O1); a holder that keeps it past the wait still refuses it.
        _harness.MachineLayer("""{ "requests": { "lockWaitSeconds": 1 } }""");
        var request = Plant("act", ["A10"], TimeSpan.FromSeconds(5));
        var held = (ExclusiveLock.Held)RunLock.TryTake(Sandbox.Paths, Sandbox.Files);
        int exit;
        string stderr;
        using (held.Handle)
        {
            (exit, _, stderr) = CliRun.Over(Host(), "act", "--request", request.RunId.Text);
        }

        exit.Should().Be((int)ExitCode.Busy);
        stderr.Should().Contain("refused (recorded)");
        var line = History().Should().ContainSingle().Subject;
        line.RunId.Should().Be(request.RunId);
        line.Outcome.Should().Be(RunOutcome.Refused);
        line.Reason.Should().Contain("busy:");
        line.Actions.Should().ContainSingle().Which.Status.Should().Be(ActionStatus.Refused);
        Requests().Should().BeEmpty("every terminal path removes its request");
    }

    /// <summary>Retro round over PR #11 (O1): a <c>--detach</c> CHECK holds THE run lock while it sweeps, counts and reads the running
    /// state; the run an EARLIER detach accepted took the lock with TryTake (never waiting) — so a second click in that window met
    /// Busy and recorded the ACCEPTED run refused ("another run holds the run lock - a full run (collect), most likely") and
    /// removed its request. An accepted run waits for the lock (<c>requests.lockWaitSeconds</c>), so a check's moment is no
    /// refusal.</summary>
    [Fact]
    [Critical]
    public async Task An_accepted_run_meeting_the_lock_a_detach_check_holds_for_a_moment_waits_and_runs()
    {
        var request = Plant("act", ["A10"], TimeSpan.FromSeconds(5));
        var held = (ExclusiveLock.Held)RunLock.TryTake(Sandbox.Paths, Sandbox.Files);
        var check = Task.Run(
            async () =>
            {
                await Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);
                held.Handle.Dispose();
            },
            TestContext.Current.CancellationToken);

        var (exit, _, stderr) = CliRun.Over(Host(), "act", "--request", request.RunId.Text);
        await check;

        exit.Should().Be((int)ExitCode.Ok, stderr);
        History().Should().ContainSingle().Which.Should().Match<RunRecord>(r => r.RunId == request.RunId && r.Outcome == RunOutcome.Completed);
    }

    /// <summary>Retro round over PR #11 (O2 + the consultation): the engine removed running.json — and the request was already
    /// gone — although the run's line could not be written: nothing named the accepted run. running.json now stays until a
    /// line is written, so <c>runs show</c> answers from it and the next root run's sweep records the run.</summary>
    [Theory]
    [Additional]
    [InlineData("act", "A10")]
    [InlineData("collect", "collect")]
    public void An_accepted_run_whose_line_cannot_be_written_stays_discoverable_and_the_next_root_run_records_it(string kind, string action)
    {
        var request = Plant(kind, [action], TimeSpan.FromSeconds(5));

        var (exit, _, _) = CliRun.Over(_harness.Host(files: new RefusingHistoryAppends(Sandbox.Files)), "act", "--request", request.RunId.Text);

        exit.Should().Be((int)ExitCode.RunFailed);
        var (_, shown, _) = CliRun.Over(Host(), "runs", "show", request.RunId.Text, "--json");
        var show = JsonSerializer.Deserialize(shown, WslCareJsonContext.Default.RunShowReport)!;
        show.State.Should().NotBe(Core.History.RunShowState.Unknown, show.Reason);
        File.Exists(RunningState.File(Sandbox.Paths)).Should().BeTrue("no line was written, so running.json stays for the next root run's sweep");

        var (next, _, nextErr) = CliRun.Over(Host(), "collect");

        next.Should().Be((int)ExitCode.Ok, nextErr);
        History().Should().Contain(r => r.RunId == request.RunId && r.Outcome == RunOutcome.Interrupted, "the sweep records the run that could not record itself");
    }

    /// <summary>History first, for the run's OWN request too (§15k #2): a run that recorded itself and died before removing its
    /// request is never run a second time — no second terminal line under one run id.</summary>
    [Fact]
    [Critical]
    public void A_request_whose_run_already_recorded_itself_is_removed_and_never_run_twice()
    {
        var request = Plant("act", ["A10"], TimeSpan.FromSeconds(5));
        new RunRecordWriter(Sandbox.Paths, Sandbox.Files).Append(new RunRecord(1, request.RunId, RunTrigger.Manual, Now, Now, RunOutcome.Completed, [], null));

        var (exit, _, stderr) = CliRun.Over(Host(), "act", "--request", request.RunId.Text);

        exit.Should().Be((int)ExitCode.RequestGone);
        stderr.Should().Contain("already recorded itself");
        History().Should().ContainSingle("one run id, one terminal line");
        Requests().Should().BeEmpty();
        Runner.Commands.Should().NotContain(c => c.Contains("--vacuum-time", StringComparison.Ordinal));
    }

    // ---------- act --stop ----------

    [Theory]
    [Critical]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void A_wedged_run_in_one_of_the_two_units_is_stopped_through_systemd_and_marked(bool timer, bool ownSlice)
    {
        var runId = RunId.New(Now.AddMinutes(-9), 999);
        var unit = timer ? UnitCommands.TimerService : SlotKind.ActUnit.Of(runId);
        PlantWedged(runId, pid: 999);
        Sandbox.Write("/proc/999/cgroup", $"0::{(ownSlice ? "/system.slice/system-wslcare.slice/" + unit : timer ? RunStops.TimerCgroup : RunStops.ActSlice + unit)}\n");

        var (exit, stdout, stderr) = CliRun.Over(Host() with { Processes = WedgedTable(999) }, "act", "--stop", runId.Text, "--json");

        exit.Should().Be((int)ExitCode.Ok, stderr);
        HandOff(stdout).Should().Match<HandOffReport>(r => r.Result == "stopping" && r.Kind == "stop" && r.RunId == runId.Text && r.Unit == unit);
        Runner.Commands.Should().Equal($"systemctl stop {unit}");
        StopMarkers.List(Sandbox.Paths, Sandbox.Files).Should().Equal(runId);
    }

    /// <summary>E6.S1 review S3: only the last path component was compared — a user's own systemd --user unit named
    /// wsl-care.service (or wsl-care-act@&lt;runId&gt;.service) matched. The whole cgroup path is compared now.</summary>
    [Theory]
    [Critical]
    [InlineData("0::/user.slice/user-1000.slice/user@1000.service/app.slice/wsl-care.service")]
    [InlineData("0::/user.slice/user-1000.slice/user@1000.service/app.slice/wsl-care-act@20261002T115100Z-999.service")]
    [InlineData("0::/system.slice/wsl-care-act@20261002T115100Z-999.service")]
    [InlineData("0::/system-wslcare.slice/wsl-care.service")]
    [InlineData("0::/system.slice/system-wsl\\x2dcare\\x2dact.slice/wsl-care-act@20261002T115100Z-1.service")]
    public void A_wedged_run_in_a_unit_that_only_ends_in_one_of_the_names_is_never_stopped(string cgroup)
    {
        var runId = RunId.New(Now.AddMinutes(-9), 999);
        PlantWedged(runId, pid: 999);
        Sandbox.Write("/proc/999/cgroup", cgroup + "\n");

        var (exit, _, stderr) = CliRun.Over(Host() with { Processes = WedgedTable(999) }, "act", "--stop", runId.Text);

        exit.Should().Be((int)ExitCode.Usage);
        stderr.Should().Contain("nothing was stopped");
        Runner.Requests.Should().BeEmpty();
    }

    [Fact]
    [Critical]
    public void A_live_run_is_not_stopped_and_a_run_that_is_not_wedged_here_is_nothing_to_stop()
    {
        var runId = RunId.New(Now.AddMinutes(-1), 999);
        var live = new RunningFile(1, runId, RunTrigger.Manual, ["A10"], "A10", 999, Now.AddHours(-1), Now.AddMinutes(-1), Now.AddSeconds(-2), RunKind.Act);
        Directory.CreateDirectory(Sandbox.Paths.StateDirectory);
        File.WriteAllText(RunningState.File(Sandbox.Paths), JsonSerializer.Serialize(live, WslCareJsonContext.Default.RunningFile));

        var (liveExit, _, liveErr) = CliRun.Over(Host() with { Processes = WedgedTable(999) }, "act", "--stop", runId.Text);
        var (otherExit, _, otherErr) = CliRun.Over(Host() with { Processes = WedgedTable(999) }, "act", "--stop", "20261004T120000Z-5");

        liveExit.Should().Be((int)ExitCode.Busy);
        liveErr.Should().Contain("is acting, not wedged");
        otherExit.Should().Be((int)ExitCode.Usage);
        otherErr.Should().Contain("is not wedged here");
        Runner.Requests.Should().BeEmpty();
    }

    [Fact]
    [Critical]
    public void The_error_of_systemctl_is_told_without_a_secret() =>
        DetachedRuns.Describe(new CommandOutcome.Exited(1, CapturedText.Empty, new CapturedText("Failed to connect, password: hunter2", false), TimeSpan.Zero))
            .Should().Contain("Failed to connect").And.NotContain("hunter2");

    private static FakeProcessTable WedgedTable(int pid) => new FakeProcessTable().Alive(pid, Now.AddHours(-1));

    private void PlantWedged(RunId runId, int pid)
    {
        var wedged = new RunningFile(1, runId, RunTrigger.Timer, ["A10"], "A10", pid, Now.AddHours(-1), Now.AddMinutes(-9), Now.AddMinutes(-5), RunKind.Act);
        Directory.CreateDirectory(Sandbox.Paths.StateDirectory);
        File.WriteAllText(RunningState.File(Sandbox.Paths), JsonSerializer.Serialize(wedged, WslCareJsonContext.Default.RunningFile));
    }
}
