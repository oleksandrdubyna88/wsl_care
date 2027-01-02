using WslCare.Core.Collect;

namespace WslCare.Core.Records;

/// <summary>
/// Since when the kernel's signals are counted (#250): the start of the newest full run that completed. Only a
/// completed full run moves it. An <c>act</c> between two full runs must not: a failure before it would be in no verdict. The watch and A2 read
/// failed allocations too, and move nothing here. A run that starts in the future (the clock went back since) says nothing.
/// </summary>
public static class HealthWindow
{
    /// <summary>What a full run reports on: everything since the one before it.</summary>
    public static DateTimeOffset Since(IEnumerable<RunRecord> newestFirst, DateTimeOffset now) => Start(newestFirst.Where(IsFullRun), now);

    /// <summary>What A2 answers: everything since the timer's last pass. A full run that a person started acts on nothing.</summary>
    public static DateTimeOffset SinceTimerPass(IEnumerable<RunRecord> newestFirst, DateTimeOffset now) =>
        Start(newestFirst.Where(r => r.Trigger == RunTrigger.Timer && IsFullRun(r)), now);

    private static DateTimeOffset Start(IEnumerable<RunRecord> newestFirst, DateTimeOffset now) =>
        newestFirst.Where(r => r.StartedAt <= now).Select(r => (DateTimeOffset?)r.StartedAt).FirstOrDefault() ?? now - CollectRun.DefaultWindow;

    private static bool IsFullRun(RunRecord record) => record.Outcome == RunOutcome.Completed && HistoryReasons.IsFullCheck(record);
}
