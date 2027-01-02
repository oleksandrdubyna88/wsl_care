using FluentAssertions;

using WslCare.Core.Actions.Engine;
using WslCare.Core.Collectors;
using WslCare.Core.Health;
using WslCare.Core.Hosting;
using WslCare.Core.Records;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Thresholds;

/// <summary>#250: failures met three times in a day warn, what the watch and the full runs met is never added together, and the advice is the
/// step that is still open on this machine.</summary>
public sealed class AllocationVerdictsTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly WarningRecord Found = new(AllocationVerdicts.Id, "critical", "a test");

    private static RunRecord Run(double hoursAgo, RecordedKind kind, RunTrigger trigger, RunOutcome outcome = RunOutcome.Completed, string status = "", bool found = false)
    {
        var at = Now.AddHours(-hoursAgo);
        return new RunRecord(SchemaVersion.Current, RunId.New(at, 7), trigger, at, at, outcome, status.Length == 0 ? [] : [new ActionRecord("A2", 1, 0) { Status = status }], kind) { Warnings = found ? [Found] : null };
    }

    private static RunRecord Watch(double hoursAgo, string status = ActionStatus.Ran, RunTrigger trigger = RunTrigger.Timer) => Run(hoursAgo, RecordedKind.Act, trigger, status: status);

    private static RunRecord Check(double hoursAgo, bool found = true, RunOutcome outcome = RunOutcome.Completed) => Run(hoursAgo, RecordedKind.Collect, RunTrigger.Timer, outcome, found: found);

    private static WslConfigAudit File(string reclaim, bool present = true, bool read = true) =>
        new("C:/Users/x/.wslconfig", present, new WslConfigSettings("16GB", string.Empty, reclaim, string.Empty), read ? [] : ["the file could not be read"]) { Read = read };

    private static IReadOnlyList<Verdict> Judge(IReadOnlyList<RunRecord> earlier, int now = 0, string held = "", WslConfigAudit? file = null, HostKind host = HostKind.Wsl)
    {
        var health = HealthSample.Unavailable(Now, "not read", new WindowsClockSample(Now, 0, 0, "not read"), Reading.Missing<string>("n/a"), Reading.Of(file ?? File("dropCache")));
        return AllocationVerdicts.Evaluate(health with { Kernel = Reading.Of(new KernelSignals(now, OomKills.None, [])) }, new AllocationHistory(Now, Reading.Of(earlier), held), host);
    }

    private static Verdict Recurring(IReadOnlyList<Verdict> verdicts) => verdicts.Single(v => v.Id == AllocationVerdicts.RecurringId);

    public static TheoryData<string, RunRecord[], int, Level> Days => new()
    {
        { "the watch compacted twice", [Watch(5), Watch(1)], 0, Level.Ok },
        { "the watch compacted three times", [Watch(9), Watch(5), Watch(1)], 0, Level.Warn },
        { "a machine in a dry run: two checks found failures, and this one", [Check(9), Check(5)], 2, Level.Warn },
        { "each failure was met by a check by hand and then by the watch", [Check(5), Watch(4.9), Check(1), Watch(0.9)], 0, Level.Ok },
        { "one of them is a day old", [Watch(24), Watch(5), Watch(1)], 0, Level.Ok },
        { "a button's compactions, a failed one and a check that did not end", [Watch(9, trigger: RunTrigger.Manual), Watch(5, ActionStatus.Failed), Check(3, outcome: RunOutcome.Interrupted)], 1, Level.Ok },
        { "checks that found nothing", [Check(9, found: false), Check(5, found: false), Check(1, found: false)], 0, Level.Ok },
    };

    [Theory]
    [Critical]
    [MemberData(nameof(Days))]
    public void Failures_met_three_times_in_a_day_warn_and_the_two_witnesses_are_not_added_together(string day, RunRecord[] earlier, int now, Level expected) =>
        Recurring(Judge(earlier, now)).Level.Should().Be(expected, day);

    public static TheoryData<string, WslConfigAudit, HostKind, string, string> Machines => new()
    {
        { "no file", File(string.Empty, present: false), HostKind.Wsl, string.Empty, "set autoMemoryReclaim=dropcache" },
        { "switched off", File("disabled"), HostKind.Wsl, string.Empty, "set autoMemoryReclaim=dropcache" },
        { "already on, in small letters", File("dropcache"), HostKind.Wsl, string.Empty, "raise memory=" },
        { "a file that was not read", File(string.Empty, read: false), HostKind.Wsl, string.Empty, "the file could not be read" },
        { "a server", File(string.Empty), HostKind.Linux, string.Empty, "this machine needs more memory" },
        { "a dry run", File("dropCache"), HostKind.Wsl, "the setting dryRun is on", "let the timer compact the memory (A2) first" },
    };

    [Theory]
    [Critical]
    [MemberData(nameof(Machines))]
    public void The_advice_is_the_step_still_open_on_this_machine(string machine, WslConfigAudit file, HostKind host, string held, string expected) =>
        Recurring(Judge([Watch(9), Watch(5), Watch(1)], file: file, host: host, held: held)).Reason.Should().Contain(expected, machine);

    [Fact]
    [Critical]
    public void A_history_that_was_not_read_is_unknown()
    {
        var health = HealthSample.Unavailable(Now, "not read", new WindowsClockSample(Now, 0, 0, "not read"), Reading.Missing<string>("n/a"), Reading.Of(File("dropCache")));

        var verdicts = AllocationVerdicts.Evaluate(health with { Kernel = Reading.Of(new KernelSignals(1, OomKills.None, [])) }, AllocationHistory.NotRead, HostKind.Wsl);

        Recurring(verdicts).Level.Should().Be(Level.Unknown);
        verdicts[0].Level.Should().Be(Level.Critical);
    }
}
