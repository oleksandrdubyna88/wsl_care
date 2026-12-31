using FluentAssertions;

using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Records;
using WslCare.Core.Systemd;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Processes.Policy;

/// <summary>
/// The systemctl commands of a detached run (E6.S1, plan §15j B2 / M4): <c>start --no-block</c>, <c>stop</c> and <c>show</c>,
/// each with a CLOSED unit slot. Hostile unit names — another service, a glob, a path, a second word, a malformed run id, a
/// newline — never match a template and the product policy refuses them; only <c>wsl-care-act@&lt;runId&gt;.service</c> (and,
/// for a stop, <c>wsl-care.service</c>) passes. Plus a seeded property over mutated unit names.
/// </summary>
public sealed partial class UnitCommandsTests
{
    private static readonly RunId Run = RunId.New(new DateTimeOffset(2026, 10, 4, 12, 0, 0, TimeSpan.Zero), 4321);

    private static string Systemctl => UnitCommands.Start(Run).Argv[0];

    private static bool Allowed(params string[] arguments) =>
        CommandPolicy.Product.Review(new CommandRequest([Systemctl, .. arguments], TimeSpan.FromSeconds(1))).IsAllowed;

    public static TheoryData<string> Hostile() => [.. HostileInputs.HostileUnitNames];

    [Fact]
    [Critical]
    public void The_act_unit_of_a_run_is_started_shown_and_stopped_and_the_timer_s_service_only_stopped()
    {
        var unit = SlotKind.ActUnit.Of(Run);

        unit.Should().Be("wsl-care-act@20261004T120000Z-4321.service");
        Allowed("start", "--no-block", unit).Should().BeTrue();
        Allowed("show", "--property=ActiveState", "--property=Job", unit).Should().BeTrue();
        Allowed("stop", unit).Should().BeTrue();
        Allowed("stop", UnitCommands.TimerService).Should().BeTrue("a wedged timer run is stopped through its own unit");
        Allowed("start", "--no-block", UnitCommands.TimerService).Should().BeFalse("the timer's service is started by its timer only");
        Allowed("show", "--property=ActiveState", "--property=Job", UnitCommands.TimerService).Should().BeFalse();
        Allowed("start", unit).Should().BeFalse("a start always queues without waiting (--no-block)");
    }

    [Theory]
    [Critical]
    [MemberData(nameof(Hostile))]
    public void A_hostile_unit_name_matches_no_template_and_the_policy_refuses_it(string name)
    {
        string[][] shapes = [["start", "--no-block", name], ["stop", name], ["show", "--property=ActiveState", "--property=Job", name]];
        UnitCommands.All.SelectMany(t => shapes.Where(t.Matches).Select(s => $"{t.Name}: {string.Join(' ', s)}")).Should().BeEmpty();
        Allowed("start", "--no-block", name).Should().BeFalse();
        Allowed("stop", name).Should().BeFalse();
        Allowed("show", "--property=ActiveState", "--property=Job", name).Should().BeFalse();
    }

    [Theory]
    [Critical]
    [InlineData("ActiveState=inactive\nJob=\n", false)]
    [InlineData("ActiveState=failed\n", false)]
    [InlineData("ActiveState=inactive\nJob=0\n", false)]
    [InlineData("", false)]
    [InlineData("ActiveState=inactive\nJob=12\n", true)]
    [InlineData("ActiveState=activating\n", true)]
    [InlineData("ActiveState=active\n", true)]
    [InlineData("ActiveState=deactivating\n", true)]
    [InlineData("ActiveState=reloading\n", true)]
    public void A_unit_is_busy_while_it_has_a_queued_job_or_any_active_state(string show, bool busy)
    {
        UnitCommands.Busy(show).Should().Be(busy);
    }
}
