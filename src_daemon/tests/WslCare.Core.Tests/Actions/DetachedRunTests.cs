using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Collect;
using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Records;
using WslCare.Core.Systemd;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Actions;

/// <summary>
/// The Core half of a DETACHED run (E6.S1, plan §15j B2, §15k #1 / #2 / #8 / #15 / #18): the request written exclusively, the
/// ownership-checked request sweep (history first; a young request left alone; a unit with a queued job or an active state
/// still pending; otherwise ONE <c>interrupted</c> line and the request gone; the run's own request never swept), the stop
/// marker that turns a SIGKILLed run's sweep reason into the truth, and the engine running under a pre-allocated run id with
/// the request removed only once <c>running.json</c> stands.
/// </summary>
public sealed class DetachedRunTests : IDisposable
{
    private const int Pid = 4242;
    private static readonly DateTimeOffset Now = FixedTimeProvider.DefaultNow;
    private static readonly DateTimeOffset OwnStart = Now.AddMinutes(-1);

    private readonly LinuxSandbox _sandbox = new("detached");
    private readonly RecordingCommandRunner _runner = new() { Policy = CommandPolicy.Product };
    private readonly List<string> _journal = [];

    public DetachedRunTests()
    {
        _sandbox.Write("/etc/passwd", "root:x:0:0::/root:/bin/bash\nme:x:1000:1000::/home/me:/bin/bash\n");
        _sandbox.Load(0.1, 0.1, 0.1, cpus: 4);
    }

    public void Dispose() => _sandbox.Dispose();

    private static RunRequestFile Request(int pid, TimeSpan age) =>
        new(1, RunId.New(Now - age, pid), "act", ["A10"], RunTrigger.Manual, Now - age);

    private RunRequestFile Plant(RunRequestFile request)
    {
        RunRequests.Create(_sandbox.Paths, _sandbox.Files, request).Should().BeOfType<ExclusiveCreate.Created>();
        return request;
    }

    private bool Queued(RunRequestFile request) => File.Exists(RunRequests.File(_sandbox.Paths, request.RunId));

    private IReadOnlyList<RunRecord> History() => RunHistory.Read(_sandbox.Paths, _sandbox.Files).Records;

    private void UnitAnswers(RunRequestFile request, string showOutput, int exit = 0) =>
        _runner.Script(UnitCommands.Show(request.RunId).Argv, exit, showOutput, exit == 0 ? string.Empty : "Failed to connect to bus");

    private FakeProcessTable _table = new();

    private Task<IReadOnlyList<string>> Sweep(RunId? own = null) =>
        RequestSweep.ApplyAsync(_sandbox.Paths, _sandbox.Files, _runner, _table, Now, own);

    [Fact]
    [Critical]
    public void A_request_folder_and_file_are_made_world_readable_and_only_owner_writable()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("mode bits are the distro's: run in WSL or on the Linux legs");
            return;
        }

        var request = Plant(Request(2, TimeSpan.Zero));

        File.GetUnixFileMode(RunRequests.Directory(_sandbox.Paths)).Should().Be(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute,
            "requests/ is 0755 (plan §15k #14)");
        File.GetUnixFileMode(RunRequests.File(_sandbox.Paths, request.RunId)).Should().Be(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead, "a request is 0644 — the unprivileged status reads it");
    }

    [Theory]
    [Additional]
    [InlineData("ActiveState=inactive\nJob=91\n")]
    [InlineData("ActiveState=activating\nJob=\n")]
    [InlineData("ActiveState=active\n")]
    [InlineData("ActiveState=deactivating\n")]
    public async Task An_old_request_whose_unit_has_a_queued_job_or_is_still_active_is_pending_and_kept(string showOutput)
    {
        var request = Plant(Request(5, TimeSpan.FromHours(1)));
        UnitAnswers(request, showOutput);

        (await Sweep()).Should().BeEmpty();

        Queued(request).Should().BeTrue("a queued start has no active state yet (plan §15k #2)");
        History().Should().BeEmpty();
        _runner.Commands.Should().Equal($"systemctl show --property=ActiveState --property=Job wsl-care-act@{request.RunId}.service");
    }

    [Theory]
    [Critical]
    [InlineData("ActiveState=failed\nJob=\n", "failed")]
    [InlineData("ActiveState=inactive\nJob=0\n", "inactive")]
    [InlineData("", "unknown to systemd")]
    public async Task An_old_request_whose_unit_is_done_gets_one_interrupted_line_naming_why_then_goes(string showOutput, string state)
    {
        var request = Plant(Request(6, TimeSpan.FromMinutes(40)));
        UnitAnswers(request, showOutput);

        var notes = await Sweep();

        Queued(request).Should().BeFalse();
        var line = History().Should().ContainSingle().Subject;
        line.RunId.Should().Be(request.RunId);
        line.Outcome.Should().Be(RunOutcome.Interrupted);
        line.Reason.Should().Contain("swept: the detached run never recorded itself").And.Contain($"is {state} with no queued job").And.Contain("40 min old");
        line.Actions.Should().ContainSingle().Which.Should().Match<ActionRecord>(a => a.Id == "A10" && a.Status == ActionStatus.Interrupted);
        notes.Should().ContainSingle().Which.Should().Contain("recorded as interrupted");
    }

    // ---------- the engine under a pre-allocated run id ----------

    [Fact]
    [Critical]
    public async Task A_detached_act_records_under_the_run_id_its_request_was_filed_under_and_hears_running_json_first()
    {
        var runId = RunId.New(Now.AddSeconds(-3), 77);
        var runningAtCallback = false;
        var sweptUnderLock = new List<RunId>();
        var request = new ActRequest([ActionId.Find("A10")!], RunTrigger.Manual, Execute: true)
        {
            RunId = runId,
            OnRunningWritten = () => runningAtCallback = RunningState.Read(_sandbox.Paths, _sandbox.Files, Processes(), Now) is RunningStatus.Live live && live.File.RunId == runId,
            UnderLock = (own, _) =>
            {
                sweptUnderLock.Add(own);
                return Task.FromResult<IReadOnlyList<string>>(["a sweep note"]);
            },
        };

        var result = await Engine().ExecuteAsync(request, CancellationToken.None);

        var done = result.Should().BeOfType<ActResult.Done>().Subject;
        done.Detail.RunId.Should().Be(runId, "the panel follows the run id --detach answered");
        History().Should().ContainSingle().Which.RunId.Should().Be(runId);
        runningAtCallback.Should().BeTrue("the request goes only once running.json stands (E6.S0 review round)");
        sweptUnderLock.Should().Equal(runId);
        done.Detail.Notes.Should().Contain("a sweep note");
    }

    /// <summary>D5: a request that cannot be used is recorded refused naming why, then removed — it held the state unreadable and
    /// refused every detach forever.</summary>
    [Fact]
    [Additional]
    public async Task An_unusable_request_is_recorded_refused_with_its_reason_and_removed()
    {
        var runId = RunId.New(Now, 25);
        var path = RunRequests.File(_sandbox.Paths, runId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $$"""{"schemaVersion":1,"runId":"{{runId}}","kind":"act","actions":["A99"],"trigger":"manual","createdAt":"2026-10-02T12:00:00+00:00"}""");

        await Sweep();

        File.Exists(path).Should().BeFalse();
        var line = History().Should().ContainSingle().Subject;
        line.RunId.Should().Be(runId);
        line.Outcome.Should().Be(RunOutcome.Refused);
        line.Reason.Should().Contain("could not be used").And.Contain("action");
    }

    // ---------- a detached collect ----------

    [Fact]
    [Additional]
    public async Task A_detached_collect_records_under_its_request_s_run_id_and_hears_running_json_first()
    {
        var runId = RunId.New(Now.AddSeconds(-2), 79);
        var heard = false;
        var context = CollectContextFor(new RecordingCommandRunner { Default = new CommandOutcome.FailedToStart("not installed in this test") }) with
        {
            RunId = runId,
            OnRunningWritten = () => heard = RunningState.Read(_sandbox.Paths, _sandbox.Files, Processes(), Now) is RunningStatus.Live live && live.File.RunId == runId,
        };

        var result = await CollectRun.RunAsync(context, CancellationToken.None);

        result.Recording.Should().Be(Recording.Recorded, result.Reason);
        result.Detail!.RunId.Should().Be(runId);
        History().Should().ContainSingle().Which.RunId.Should().Be(runId);
        heard.Should().BeTrue();
    }

    private CollectContext CollectContextFor(ICommandRunner runner) =>
        new(_sandbox.Paths, _sandbox.Files, runner, new FixedTimeProvider(), new FakeProbe(_sandbox.Paths.Side, new FixedTimeProvider()), ConfigLoader.Load(_sandbox.Paths, _sandbox.Files), Pid, RunTrigger.Manual)
        {
            Processes = Processes(),
        };

    private FakeProcessTable Processes() => new FakeProcessTable().Alive(Pid, OwnStart);

    private ActionEngine Engine() =>
        new(new EngineContext(_sandbox.Paths, _sandbox.Files, _runner, new FixedTimeProvider(), new LinuxProbe(_sandbox.Files, _sandbox.Paths, new FixedTimeProvider()),
            ConfigLoader.Load(_sandbox.Paths, _sandbox.Files), Processes(), Pid, new ActionRegistry([new ScriptedAction("A10", _journal)])));
}
