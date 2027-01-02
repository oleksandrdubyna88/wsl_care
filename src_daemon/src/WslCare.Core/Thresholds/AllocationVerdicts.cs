using WslCare.Core.Actions.Engine;
using WslCare.Core.Collectors;
using WslCare.Core.Health;
using WslCare.Core.Hosting;
using WslCare.Core.Records;

namespace WslCare.Core.Thresholds;

/// <summary>What the run knows about failed allocations besides the kernel log's count (#250).</summary>
/// <param name="At">The instant the run began.</param>
/// <param name="Earlier">The runs before this one; unavailable when the history could not be read.</param>
/// <param name="Held">Why the timer may not compact the memory now (A2) - a dry run, or its switch; empty when it may.</param>
public sealed record AllocationHistory(DateTimeOffset At, Reading<IReadOnlyList<RunRecord>> Earlier, string Held)
{
    public static readonly AllocationHistory NotRead = new(DateTimeOffset.UnixEpoch, Reading.Missing<IReadOnlyList<RunRecord>>("not read"), string.Empty);
}

/// <summary>
/// The kernel's failed allocations, PURE (#250): that there were some since the last run, and that one check after another meets
/// them - then the reason names the step that is still open: A2 when the timer may not run it, otherwise what helps beside it. Shown only: <c>.wslconfig</c> is never written.
/// </summary>
public static class AllocationVerdicts
{
    public const string Id = "kernel.allocationFailures";
    public const string RecurringId = "kernel.allocationFailuresRecurring";

    private const string Limit = "critical at 1 or more";
    private const string Compaction = "A2";

    /// <summary>Met so often in <see cref="Window"/>, they are no single event (ARCHITECTURE.md, "Facts that were measured").</summary>
    private const int ComesBack = 3;

    private static readonly TimeSpan Window = TimeSpan.FromHours(24);

    private static string RecurringLimit => $"warn at {VerdictText.Number(ComesBack)} or more times in {VerdictText.Number((int)Window.TotalHours)} h";

    public static IReadOnlyList<Verdict> Evaluate(HealthSample health, AllocationHistory history, HostKind host)
    {
        var failures = health.Kernel.Map(k => k.AllocationFailures);
        return [SinceTheLastRun(failures, history, host), Recurring(failures, history, health.WslConfig, host)];
    }

    private static Verdict SinceTheLastRun(Reading<int> failures, AllocationHistory history, HostKind host) => failures switch
    {
        Reading<int>.Available { Value: 0 } => new(Id, Level.Ok, "0", Limit, "no failed allocation in the kernel log since the last run"),
        Reading<int>.Available { Value: var n } => new(Id, Level.Critical, VerdictText.Number(n), Limit, $"the kernel asked for memory in one large block and did not get it; {CanRefuse(host)}{HeldSentence(history.Held)}"),
        var unread => VerdictText.Unknown(Id, Limit, unread.ReasonOrEmpty),
    };

    /// <summary>What such a failure can cost. The count does not say which request it was.</summary>
    private static string CanRefuse(HostKind host) =>
        host == HostKind.Wsl ? "a connection between Windows and WSL or a file request under /mnt can fail from that" : "a device or a file request can fail from that";

    private static string HeldSentence(string held) => held.Length == 0 ? string.Empty : $"; the timer may not compact the memory (A2): {held}";

    private static Verdict Recurring(Reading<int> now, AllocationHistory history, Reading<WslConfigAudit> wslConfig, HostKind host) =>
        Reading.Combine(now, history.Earlier, (n, earlier) => Occasions.Of(n, earlier, history.At)) switch
        {
            Reading<Occasions>.Available { Value: var seen } when seen.Count >= ComesBack => new(
                RecurringId, Level.Warn, Times(seen.Count), RecurringLimit,
                $"large blocks of memory keep running out{(seen.Compacted > 0 ? $", although A2 compacted the memory {Times(seen.Compacted)}" : string.Empty)}: {Advice(history.Held, wslConfig, host)}"),
            Reading<Occasions>.Available { Value: var seen } => new(RecurringId, Level.Ok, Times(seen.Count), RecurringLimit, "failed allocations do not keep coming back"),
            var unread => VerdictText.Unknown(RecurringId, RecurringLimit, unread.ReasonOrEmpty),
        };

    private static string Times(int count) => count == 1 ? "1 time" : $"{VerdictText.Number(count)} times";

    /// <summary>The next step, by the setting in force: A2 first, then the page cache, then more memory.</summary>
    private static string Advice(string held, Reading<WslConfigAudit> wslConfig, HostKind host) => (held, host, wslConfig) switch
    {
        ({ Length: > 0 }, _, _) => $"let the timer compact the memory (A2) first; it may not now: {held}",
        (_, HostKind.Linux, _) => "this machine needs more memory, or fewer programs at the same time",
        (_, _, Reading<WslConfigAudit>.Available { Value: { Read: false } audit }) => $"whether WSL gives its page cache back is not known: {string.Join("; ", audit.Warnings)}",
        (_, _, Reading<WslConfigAudit>.Available { Value: var audit }) when GivesCacheBack(audit) => "raise memory= in .wslconfig if Windows can spare it, or run fewer programs at the same time",
        (_, _, Reading<WslConfigAudit>.Available) => "set autoMemoryReclaim=dropcache under [experimental] in .wslconfig, so WSL gives its page cache back",
        _ => $"what .wslconfig sets is not known: {wslConfig.ReasonOrEmpty}",
    };

    /// <summary>The modes WSL knows; any other word, <c>disabled</c> and no file at all give nothing back.</summary>
    private static bool GivesCacheBack(WslConfigAudit audit) =>
        audit.Present && (Says(audit, "dropcache") || Says(audit, "gradual"));

    private static bool Says(WslConfigAudit audit, string mode) => audit.Settings.AutoMemoryReclaim.Equals(mode, StringComparison.OrdinalIgnoreCase);

    /// <summary>How often failures were met in <see cref="Window"/>, by two witnesses: the watch compacted for a new failure, and a completed full
    /// run found some (the only witness while A2 is held). Both can speak of ONE failure - a check by hand just before the watch - so the larger
    /// count is taken, never the sum.</summary>
    private sealed record Occasions(int Count, int Compacted)
    {
        public static Occasions Of(int now, IReadOnlyList<RunRecord> earlier, DateTimeOffset at)
        {
            var recent = earlier.Where(r => r.StartedAt > at - Window && r.StartedAt <= at).ToList();
            var compacted = recent.Count(IsTheWatchs);
            var found = recent.Count(FoundSome) + (now > 0 ? 1 : 0);
            return new Occasions(Math.Max(compacted, found), compacted);
        }

        /// <summary>A timer's act of A2 alone: only the five-minute watch makes one (<see cref="Watch.MemoryWatch"/>).</summary>
        private static bool IsTheWatchs(RunRecord run) =>
            run.Kind == RecordedKind.Act && run.Trigger == RunTrigger.Timer && run.Actions is [{ Id: Compaction, Status: ActionStatus.Ran }];

        private static bool FoundSome(RunRecord run) =>
            run.Outcome == RunOutcome.Completed && HistoryReasons.IsFullCheck(run) && (run.Warnings ?? []).Any(w => w.Id == Id && w.Level == "critical");
    }
}
