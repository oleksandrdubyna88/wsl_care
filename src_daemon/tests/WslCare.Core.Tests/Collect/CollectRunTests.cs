using FluentAssertions;

using WslCare.Core.Collect;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Processes;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Collect;

/// <summary>
/// Plan §15b #1 and #3 for <c>collect</c>: the write order (detail, then the history line naming it), a failed write
/// is a <c>failed</c> run with its reason, the startup reconcile, one run at a time, and an unprivileged run that
/// measures and writes NOTHING. Docker and the tools are a recording runner that starts nothing (every tool "not
/// installed"), the probe a fixed one: these tests are about what is recorded, not what is measured.
/// </summary>
public sealed class CollectRunTests : IDisposable
{
    private readonly SandboxHost _sandbox = new("collect");
    private readonly FixedTimeProvider _clock = new();

    public void Dispose() => _sandbox.Dispose();

    private CollectContext Context(IFileSystem files, int pid = 4242) =>
        new(_sandbox.Paths, files, new RecordingCommandRunner { Default = new CommandOutcome.FailedToStart("not installed in this test") }, _clock,
            new FakeProbe(_sandbox.Paths.Side, _clock), ConfigLoader.Load(_sandbox.Paths, _sandbox.Files), pid, RunTrigger.Timer);

    private IReadOnlyList<RunRecord> History() => RunHistory.Read(_sandbox.Paths, _sandbox.Files).Records;

    [Fact]
    [Critical]
    public async Task A_detail_that_cannot_be_written_makes_the_run_failed_with_the_reason_on_its_history_line()
    {
        var files = new RefusingDetailWrites(_sandbox.Files);

        var result = await CollectRun.RunAsync(Context(files), CancellationToken.None);

        result.Recording.Should().Be(Recording.Failed);
        result.Reason.Should().Contain("the run detail could not be written").And.Contain("disk full (test)");
        var line = History().Should().ContainSingle().Subject;
        line.Outcome.Should().Be(RunOutcome.Failed, "never a silent success");
        line.Reason.Should().Contain("disk full (test)");
        line.Detail.Should().BeNull();
    }

    [Fact]
    [Additional]
    public async Task A_history_line_that_cannot_be_written_fails_the_run_and_the_next_run_records_it_as_interrupted()
    {
        var first = await CollectRun.RunAsync(Context(new RefusingHistoryAppends(_sandbox.Files), pid: 1), CancellationToken.None);

        first.Recording.Should().Be(Recording.Failed);
        first.Reason.Should().Contain("the history line could not be written");
        History().Should().BeEmpty();
        File.Exists(RunDetailStore.Absolute(_sandbox.Paths, first.DetailFile)).Should().BeTrue("the detail was written first");

        var second = await CollectRun.RunAsync(Context(_sandbox.Files, pid: 2), CancellationToken.None);

        second.Detail!.Housekeeping.Reconcile.Interrupted.Should().Equal(first.Detail!.RunId.Text);
        var lines = History();
        lines.Should().HaveCount(2);
        lines[0].Should().Match<RunRecord>(r => r.RunId == first.Detail.RunId && r.Outcome == RunOutcome.Interrupted && r.Detail == first.DetailFile);
        lines[0].Reason.Should().Be(RunReconcile.InterruptedReason);
    }

    [Fact]
    [Critical]
    public async Task A_second_run_while_one_holds_the_lock_is_busy_and_does_nothing()
    {
        _sandbox.Files.CreateDirectory(_sandbox.Paths.StateDirectory);
        var held = (ExclusiveLock.Held)RunLock.TryTake(_sandbox.Paths, _sandbox.Files);
        using (held.Handle)
        {
            var context = Context(_sandbox.Files);

            var result = await CollectRun.RunAsync(context, CancellationToken.None);

            result.Recording.Should().Be(Recording.Busy);
            result.Detail.Should().BeNull();
            ((FakeProbe)context.Probe).Samples.Should().Be(0);
        }

        History().Should().BeEmpty();
    }

    /// <summary>What an unprivileged process meets on the installed layout: the probe answers no.</summary>
    private sealed class NotWritable(IFileSystem inner) : DelegatingFileSystem(inner)
    {
        public override WriteAccess ProbeWriteAccess(string directory) => new WriteAccess.NotWritable($"{directory}: permission denied (test)");

        public override DeletionVerdict WriteFileAtomically(string path, ReadOnlySpan<byte> content, DeletionScope scope) =>
            throw new UnauthorizedAccessException($"{path}: permission denied (test)");
    }
}
