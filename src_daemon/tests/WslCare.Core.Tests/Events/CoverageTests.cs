using FluentAssertions;
using WslCare.Core.Docker;
using WslCare.Core.Events;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Events;

/// <summary>Plan §15b #0 and #8 as pure rules: what a backfill can prove, what a 24-hour count may claim, how long
/// the next wait for Docker is. Event lines are SYNTHETIC in the captured shape (<see cref="DockerEventLines"/>).</summary>
public sealed class CoverageTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);

    private static DockerEvent Start(string id, DateTimeOffset at, bool tc = false) =>
        DockerEventLines.Parsed(DockerEventLines.Start(id, "c-" + id, tc ? "testcontainers/ryuk" : "postgres:17", at, tc));

    private static DockerEvent Exec(DateTimeOffset at) => DockerEventLines.Parsed(DockerEventLines.Exec("e", at));

    [Fact]
    [Additional]
    public void A_daemon_restart_that_lost_the_buffer_is_ONE_unrecoverable_gap_from_the_marker_to_the_oldest_buffered_event()
    {
        var anchor = Now.AddHours(-2);
        var restartedAt = Now.AddMinutes(-20);
        IReadOnlyList<DockerEvent> buffered = [Start("a", restartedAt), Exec(Now.AddMinutes(-15)), Start("b", Now.AddMinutes(-5))];

        var plan = Coverage.Plan(anchor, buffered, Now);

        plan.Gap.Should().NotBeNull();
        plan.Gap!.From.Should().Be(anchor);
        plan.Gap.To.Should().Be(restartedAt);
        plan.Gap.Reason.Should().Contain("reaches back only to");
        plan.Starts.Select(s => s.Id).Should().Equal("a", "b");
    }
}
