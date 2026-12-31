using FluentAssertions;

using WslCare.Core.Docker;
using WslCare.Core.Events;
using WslCare.Core.Processes;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Events;

/// <summary>
/// The follower over a scripted docker (<see cref="RecordingCommandRunner"/>: the version probe, the backfill and the
/// stream segments) and a clock the test moves (<see cref="ManualTimeProvider"/>), so the backoff of plan §15b #8 is
/// asserted to the second without a real wait. Event lines are SYNTHETIC in the captured shape.
/// </summary>
public sealed class EventsFollowerTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);
    private const string Down = "failed to connect to the docker API at unix:///var/run/docker.sock; check if the path is correct and if the daemon is running";

    private readonly SandboxHost _sandbox = new("follower");
    private readonly ManualTimeProvider _clock = new(Start);
    private readonly List<TimeSpan> _waits = [];
    private readonly List<string> _notes = [];

    public void Dispose() => _sandbox.Dispose();

    private ContainerStartsStore Store => new(_sandbox.Paths, _sandbox.Files);

    private EventsFollower Follower(RecordingCommandRunner docker) => new(docker, Store, _clock, _clock.RecordingWait(_waits), _notes.Add);

    private static bool IsVersion(IReadOnlyList<string> argv) => argv.SequenceEqual(DockerCommands.Version.Argv);

    private static bool IsBackfill(IReadOnlyList<string> argv) => argv is ["docker", "events", "--since", _, "--until", _, "--format", _];

    private static CommandOutcome Reachable() => RecordingCommandRunner.Exited(0, DockerFixture.Read("version.out"));

    private static CommandOutcome Unreachable() => RecordingCommandRunner.Exited(1, stderr: Down);

    private static CommandOutcome Buffer(params string[] lines) => RecordingCommandRunner.Exited(0, DockerEventLines.Text(lines));

    [Fact]
    [Additional]
    public async Task Docker_down_then_up_waits_in_process_with_backoff_and_writes_ONE_gap_marker_for_the_outage()
    {
        using var stop = new CancellationTokenSource();
        Store.Append(new CoverageLine.Covered(Start.AddHours(-1)));
        var docker = new RecordingCommandRunner()
            .Script(IsVersion, Unreachable(), Unreachable(), Unreachable(), Reachable())
            // The daemon restarted: its buffer begins after the last marker, so the gap cannot be filled.
            .Script(IsBackfill, Buffer(DockerEventLines.Start("a", "after-restart", "redis:7", Start.AddSeconds(20))))
            .Stream(new StreamScript([DockerEventLines.Start("b", "live", "postgres:17", Start.AddSeconds(60))], RecordingCommandRunner.Exited(0)) { Then = stop.Cancel });

        var run = () => Follower(docker).RunAsync(once: false, processId: 7, stop.Token);

        await run.Should().ThrowAsync<OperationCanceledException>();
        _waits.Select(w => w.TotalSeconds).Should().Equal(5, 10, 20);
        var lines = Store.ReadAll();
        lines.OfType<CoverageLine.Gap>().Should().ContainSingle("one outage, one gap marker — never one per retry")
            .Which.Should().Match<CoverageLine.Gap>(g => g.From == Start.AddHours(-1) && g.To == Start.AddSeconds(20));
        lines.OfType<CoverageLine.Start>().Select(s => (s.Id, s.Backfilled)).Should().Equal(("a", true), ("b", false));
        lines[^1].Should().BeOfType<CoverageLine.FollowerStopped>().Which.Reached.Should().Be(Start.AddSeconds(60), "the stop marker carries how far coverage reached");
    }

    [Fact]
    [Additional]
    public async Task Day_files_older_than_14_days_are_pruned_at_start_through_the_file_system_seam()
    {
        var old = Start.AddDays(-(ContainerStartsStore.RetentionDays + 1));
        Store.Append(new CoverageLine.Covered(old));
        Store.Append(new CoverageLine.Covered(Start.AddDays(-1)));
        var docker = new RecordingCommandRunner().Script(IsVersion, Unreachable());

        await Follower(docker).RunAsync(once: true, processId: 7, CancellationToken.None);

        _sandbox.Files.ListFiles(Store.Directory).Select(Path.GetFileName).Should().NotContain($"{old:yyyy-MM-dd}.jsonl").And.Contain($"{Start.AddDays(-1):yyyy-MM-dd}.jsonl");
    }
}
