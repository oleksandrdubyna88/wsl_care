using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.History;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.Core.Status;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.History;

/// <summary>
/// <c>runs show &lt;runId&gt;</c> (plan §15j M3) over a sandbox: the history decides first (done with its full detail —
/// every removed and not-removed object, the commands and their exits — refused, interrupted), then <c>running.json</c>
/// (running; a dead process is interrupted, never "running"), then the request folder (queued); nothing naming the run is
/// unknown. Read-only: nothing is swept.
/// </summary>
public sealed class RunShowTests : IDisposable
{
    private const int Pid = 4343;
    private static readonly DateTimeOffset Now = FixedTimeProvider.DefaultNow;
    private static readonly RunningReadRetry NoWait = new(3, TimeSpan.Zero, _ => { });

    private readonly SandboxHost _sandbox = new("runs-show");

    public void Dispose() => _sandbox.Dispose();

    private RunShowReport Show(RunId runId, IProcessTable? processes = null) =>
        RunShow.Read(_sandbox.Paths, _sandbox.Files, processes ?? new FakeProcessTable(), Now, NoWait, runId);

    private static ActionOutcome A4Ran() =>
        new("A4", "A4 summary", ActionStatus.Ran, "ran", null, new ActionRun(
            2, 2_000, "measured", 9_000, 7_000,
            [new ActionItem("volume", "aaa", 1_000), new ActionItem("volume", "bbb", 1_000)],
            [new ActionCommandRecord("docker volume rm <names>", "docker volume rm aaa bbb ccc", "exited", 1, "Error: volume ccc is in use")],
            "one volume was in use")
        {
            NotRemoved = [new ActionItem("volume", "ccc", 500, "in use since the preview")],
            Notes = ["sightings recorded"],
        });

    private RunId ActRun(RunOutcome outcome, ActionOutcome action, DateTimeOffset at)
    {
        var id = RunId.New(at, 9);
        var detail = new ActRunDetail(1, id, RunTrigger.Manual, at, at.AddSeconds(30), false, "act", outcome, "wsl", "a button never dry-runs", new TargetUserReport(true, "me", "/home/me", "test"), [action], ["a note"]);
        RunDetailStore.Write(_sandbox.Paths, _sandbox.Files, id, JsonSerializer.SerializeToUtf8Bytes(detail, WslCareJsonContext.Default.ActRunDetail));
        Line(new RunRecord(1, id, RunTrigger.Manual, at, at.AddSeconds(30), outcome, [ActionRecords.Of(action)], null) { Detail = RunDetailStore.RelativePath(id), DryRun = false });
        return id;
    }

    private void Line(RunRecord record) => new RunRecordWriter(_sandbox.Paths, _sandbox.Files).Append(record);

    [Fact]
    [Critical]
    public void A_recorded_run_is_done_with_its_history_line_and_its_full_detail_removed_not_removed_commands_and_exits()
    {
        var id = ActRun(RunOutcome.Failed, A4Ran(), Now.AddHours(-1));

        var show = Show(id);

        show.SchemaVersion.Should().Be(1);
        show.State.Should().Be(RunShowState.Done);
        show.Run!.Outcome.Should().Be("failed");
        show.Run.FreedBytes.Should().Be(2_000);
        show.DetailState.Should().Be("present");
        show.Detail!.Kind.Should().Be("act");
        var a4 = show.Detail.Actions.Should().ContainSingle().Subject;
        a4.Run!.Removed.Select(i => i.Name).Should().Equal("aaa", "bbb");
        a4.Run.NotRemoved.Should().ContainSingle().Which.Note.Should().Be("in use since the preview");
        a4.Run.Commands.Should().ContainSingle().Which.Exit.Should().Be(1);
        show.Detail.Notes.Should().Equal("a note");
    }

    [Fact]
    [Additional]
    public void A_run_holding_running_json_with_a_live_process_is_running_with_its_running_block()
    {
        var file = new RunningFile(1, RunId.New(Now.AddMinutes(-1), Pid), RunTrigger.Manual, ["A4"], "A4", Pid, Now.AddMinutes(-2), Now.AddMinutes(-1), Now.AddSeconds(-3), RunKind.Act);
        RunningState.Write(_sandbox.Paths, _sandbox.Files, file);

        var show = Show(file.RunId, new FakeProcessTable().Alive(Pid, Now.AddMinutes(-2)));

        show.State.Should().Be(RunShowState.Running);
        show.Running!.State.Should().Be(RunningStateName.Live);
        show.Running.Current.Should().Be("A4");
    }

    [Fact]
    [Additional]
    public void A_run_holding_running_json_whose_process_is_gone_is_interrupted_never_running_and_is_not_swept()
    {
        var file = new RunningFile(1, RunId.New(Now.AddMinutes(-1), Pid), RunTrigger.Manual, ["A4"], "A4", Pid, Now.AddMinutes(-2), Now.AddMinutes(-1), Now.AddMinutes(-1), RunKind.Act);
        RunningState.Write(_sandbox.Paths, _sandbox.Files, file);

        var show = Show(file.RunId);

        show.State.Should().Be(RunShowState.Interrupted);
        show.Running!.State.Should().Be(RunningStateName.Dead);
        File.Exists(RunningState.File(_sandbox.Paths)).Should().BeTrue("runs show is a reader: the next root run sweeps it");
        File.Exists(RunHistory.File(_sandbox.Paths)).Should().BeFalse();
    }
}
