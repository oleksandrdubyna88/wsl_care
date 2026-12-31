using FluentAssertions;

using WslCare.Cli;
using WslCare.Core.Docker;
using WslCare.Core.Events;
using WslCare.Core.Files;
using WslCare.FakeTool;
using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// <c>wsl-care events follow [--once]</c> end to end (plan §4.3, §15b #0 and #8): the BUILT CLI with a fake
/// <c>docker</c> whose event lines are SYNTHETIC in the captured shape (<see cref="DockerEventLines"/> — Docker's buffer
/// held no start on 2026-10-02): a daemon restart that lost the buffer, a daemon that is down, and — on Linux, where
/// a signal can be sent — a socket down then up, a live start, and SIGTERM.
/// </summary>
public sealed class EventsFlows
{
    private const string Down = "failed to connect to the docker API at unix:///var/run/docker.sock; check if the path is correct and if the daemon is running";

    private static ContainerStartsStore Store(ScenarioHome home) => new(home.Paths, new PhysicalFileSystem(home.Paths));

    private static FakeAnswer Version(int upTo = 0, bool down = false) =>
        down
            ? new FakeAnswer(DockerCommands.Executable, DockerCommands.Version.Arguments, 1, string.Empty, Down) { UpTo = upTo }
            : new FakeAnswer(DockerCommands.Executable, DockerCommands.Version.Arguments, 0, ScenarioHome.Fixture($"docker/{DockerFixture.Name}/version.out"), string.Empty) { UpTo = upTo };

    [Fact]
    [Additional]
    public async Task Followed_live_it_waits_for_the_socket_in_process_records_a_start_and_stops_clean_on_SIGTERM()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "SIGTERM is sent on Linux (the wsl-care-events unit's stop); the backoff and the stop are proved in-process on every OS (EventsFollowerTests, FullRunCommandTests)");
        using var home = new ScenarioHome("events-live");
        var now = DateTimeOffset.UtcNow;
        Store(home).Append(new CoverageLine.Covered(now.AddHours(-1)));
        var buffer = home.WriteFile("buffer.jsonl", DockerEventLines.Text(DockerEventLines.Exec("h", now)));
        var live = home.WriteFile("live.jsonl", DockerEventLines.Text(DockerEventLines.Start(new string('b', 64), "live-one", "postgres:17", now.AddSeconds(30))));
        home.Answer(Version(upTo: 1, down: true)).Answer(Version())
            .Answer(new FakeAnswer(DockerCommands.Executable, ["events", "--since"], 0, buffer, string.Empty) { Prefix = true, UpTo = 1 })
            .Answer(new FakeAnswer(DockerCommands.Executable, ["events", "--since"], 0, live, string.Empty) { Prefix = true, HangAfterMilliseconds = 120_000 });

        using var follower = home.Start("events", "follow");
        var recorded = await RunningChild.WaitUntilAsync(() => Store(home).ReadAll().OfType<CoverageLine.Start>().Any(s => s.Name == "live-one"), TimeSpan.FromSeconds(30));
        recorded.Should().BeTrue("the live start reaches the day file while the stream is still open");
        follower.Terminate();
        var result = await follower.WaitAsync(TimeSpan.FromSeconds(20));

        result.Exit.Should().Be((int)ExitCode.Ok, $"SIGTERM is the follower's normal end; stderr: {result.Stderr}");
        result.Stderr.Should().Contain("waiting 5 s", "the first wait for the socket is 5 s, in the process");
        var lines = Store(home).ReadAll();
        lines.OfType<CoverageLine.Gap>().Should().ContainSingle("one outage, one gap marker");
        lines[^1].Should().BeOfType<CoverageLine.FollowerStopped>().Which.Reached.Should().Be(now.AddSeconds(30));
        home.Calls.Count(c => c.Argv.SequenceEqual(DockerCommands.Version.Arguments)).Should().Be(2, "down once, then up");
    }
}
