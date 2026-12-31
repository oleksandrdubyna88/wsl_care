using WslCare.Core.Collectors;
using WslCare.Core.Health;
using WslCare.Core.Records;
using WslCare.Core.Status;
using WslCare.Core.Systemd;

namespace WslCare.Core.Collect;

// The wire shape of the health part of a run detail (and of `collect --json`). As in `status`, a figure is
// `"available": true` with its value, or `"available": false` with a `reason` and NO value key (plan §15b #7);
// the nullable members exist only here, at the JSON edge.

/// <summary>An instant, or why it is unknown.</summary>
public sealed record InstantFigure(bool Available, DateTimeOffset? Value, string? Reason);

/// <summary>A count, or why it is unknown.</summary>
public sealed record CountFigure(bool Available, int? Value, string? Reason);

/// <summary>A yes/no, or why it is unknown.</summary>
public sealed record FlagFigure(bool Available, bool? Value, string? Reason);

public sealed record FailedUnitsReport(bool Available, string? Reason, int? Count, IReadOnlyList<FailedUnit>? Units);

public sealed record KernelReport(bool Available, string? Reason, int? AllocationFailures, int? OomKills, IReadOnlyList<string>? Lines);

public sealed record TimeSyncReport(bool Available, string? Reason, bool? Ntp, bool? Synchronized);

public sealed record UnitReport(bool Available, string? Reason, string? Unit, string? LoadState, string? ActiveState, string? UnitFileState);

public sealed record FreshnessReport(bool Available, string? Reason, string? File, DateTimeOffset? LastWrite);

/// <param name="OffsetSeconds">Windows' clock minus the distro's, the probe's launch latency subtracted.</param>
public sealed record ClockReport(bool Available, string? Reason, DateTimeOffset? SampledAt, double? OffsetSeconds, double? LaunchLatencySeconds)
{
    /// <summary>The Windows Time service the probe printed (PLAN_windows_time_guard.md D1); absent when it printed none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WindowsTimeService? TimeService { get; init; }
}

/// <summary>The independent clock reference (D2) and the judgement of which clock is wrong (D3).</summary>
/// <param name="ReferenceMinusWslSeconds">The reference minus the distro's clock; absent when there is none.</param>
public sealed record ClockReferenceReport(bool Available, string? Reason, string? Source, double? ReferenceMinusWslSeconds, ClockStanding Standing, string Judgement);

/// <param name="RecommendedMemory">The owner's recommendation, SHOWN and never written: <c>memory=36GB</c>.</param>
public sealed record WslConfigReport(bool Available, string? Reason, string? File, bool? Present, string? Memory, string? Swap, string? AutoMemoryReclaim, string? SparseVhd, IReadOnlyList<string>? Warnings, string RecommendedMemory)
{
    /// <summary>E14 S5: the advice — shown, NEVER written (<see cref="Health.WslConfigAdvice"/>); empty when the file was not read.
    /// The source generator sets an init property it did not find to null, so the getter answers empty for it.</summary>
    public IReadOnlyList<Health.WslConfigAdviceLine> Advice { get => field ?? []; init; } = [];
}

/// <summary>The health of plan §4.5 as one full run read it.</summary>
public sealed record HealthReport(
    DateTimeOffset Since,
    FailedUnitsReport FailedUnits,
    ByteFigure JournalBytes,
    InstantFigure JournalOldestEntry,
    CountFigure ClockJumps,
    KernelReport Kernel,
    TimeSyncReport TimeSync,
    UnitReport WslPro,
    UnitReport FstrimTimer,
    FlagFigure RootDiscard,
    NumberFigure UptimeSeconds,
    FreshnessReport Sysstat,
    FreshnessReport Atop,
    FlagFigure OomDaemon,
    ClockReport WindowsClock,
    TextFigure WindowsProfile,
    WslConfigReport WslConfig,
    ClockReferenceReport ClockReference,
    CountFigure TimeJumpsBack)
{
    /// <summary>The Windows disk facts of the second fixed script (E15.S1) — recorded, judged by no verdict yet; absent on a detail
    /// written before it (the source generator leaves a missing member null).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WindowsDiskReport? WindowsDisk { get; init; }
}

/// <summary>The domain health sample turned into its wire shape — the one place it becomes available + value or reason.</summary>
public static class HealthReports
{
    public static HealthReport From(HealthSample h) =>
        new(
            h.Since,
            h.FailedUnits is Reading<IReadOnlyList<FailedUnit>>.Available { Value: var units } ? new(true, null, units.Count, units) : new(false, h.FailedUnits.ReasonOrEmpty, null, null),
            StatusReports.Bytes(h.JournalBytes),
            Instant(h.JournalOldestEntry),
            Count(h.ClockJumps),
            h.Kernel is Reading<KernelSignals>.Available { Value: var k } ? new(true, null, k.AllocationFailures, k.Kills.Total, k.Lines) : new(false, h.Kernel.ReasonOrEmpty, null, null, null),
            h.TimeSync is Reading<TimeSync>.Available { Value: var t } ? new(true, null, t.Ntp, t.Synchronized) : new(false, h.TimeSync.ReasonOrEmpty, null, null),
            Unit(h.WslPro),
            Unit(h.FstrimTimer),
            Flag(h.RootDiscard),
            StatusReports.Number(h.Uptime.Map(u => Math.Round(u.TotalSeconds))),
            Freshness(h.Sysstat),
            Freshness(h.Atop),
            Flag(h.OomDaemon),
            Clock(h.WindowsClock),
            h.WindowsProfile is Reading<string>.Available { Value: var p } ? new(true, p, null) : new(false, null, h.WindowsProfile.ReasonOrEmpty),
            WslConfig(h.WslConfig),
            Reference(h),
            Count(h.TimeJumpsBack))
        {
            WindowsDisk = WindowsDiskReports.From(h.WindowsDisk),
        };

    public static ClockReport Clock(WindowsClockSample c)
    {
        var report = c.Measured
            ? new ClockReport(true, null, c.SampledAt, Math.Round(c.OffsetSeconds, 3), Math.Round(c.LaunchLatencySeconds, 3))
            : new ClockReport(false, c.Unavailable, c.SampledAt, null, null);
        return report with { TimeService = c.TimeService };
    }

    private static ClockReferenceReport Reference(HealthSample h)
    {
        var judgement = h.ClockJudgement;
        return h.ClockReference is Reading<ClockReference>.Available { Value: var r }
            ? new(true, null, r.Source, Math.Round(r.ReferenceMinusWslSeconds, 3), judgement.Standing, judgement.Reason)
            : new(false, h.ClockReference.ReasonOrEmpty, null, null, judgement.Standing, judgement.Reason);
    }

    private static UnitReport Unit(Reading<SystemdUnit> unit) => unit switch
    {
        Reading<SystemdUnit>.Available { Value: var u } => new(true, null, u.Id, u.LoadState, u.ActiveState, u.UnitFileState.Length == 0 ? null : u.UnitFileState),
        _ => new(false, unit.ReasonOrEmpty, null, null, null, null),
    };

    internal static FlagFigure Flag(Reading<bool> flag) =>
        flag is Reading<bool>.Available { Value: var v } ? new(true, v, null) : new(false, null, flag.ReasonOrEmpty);

    internal static CountFigure Count(Reading<int> count) =>
        count is Reading<int>.Available { Value: var v } ? new(true, v, null) : new(false, null, count.ReasonOrEmpty);

    internal static InstantFigure Instant(Reading<DateTimeOffset> instant) =>
        instant is Reading<DateTimeOffset>.Available { Value: var v } ? new(true, v, null) : new(false, null, instant.ReasonOrEmpty);

    private static FreshnessReport Freshness(Reading<CollectorFreshness> f) =>
        f is Reading<CollectorFreshness>.Available { Value: var v } ? new(true, null, v.File, v.LastWrite) : new(false, f.ReasonOrEmpty, null, null);

    private static WslConfigReport WslConfig(Reading<WslConfigAudit> audit)
    {
        var recommended = $"memory={Thresholds.ThresholdRules.RecommendedMemoryGb}GB";
        return audit is Reading<WslConfigAudit>.Available { Value: var a }
            ? new(true, null, a.File, a.Present, Text(a.Settings.Memory), Text(a.Settings.Swap), Text(a.Settings.AutoMemoryReclaim), Text(a.Settings.SparseVhd), a.Warnings, recommended)
            {
                // E14 S5: shown, NEVER written (Q5) — no product code writes .wslconfig (ArchitectureTests.No_product_code_writes_wslconfig).
                Advice = Health.WslConfigAdvice.For(a, Health.WslConfigAdvice.Configured),
            }
            : new(false, audit.ReasonOrEmpty, null, null, null, null, null, null, null, recommended);
    }

    private static string? Text(string value) => value.Length == 0 ? null : value;
}
