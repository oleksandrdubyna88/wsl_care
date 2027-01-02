using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;

namespace WslCare.Core.Thresholds;

/// <summary>What wsl-care itself costs against four limits, PURE (#230): a tool that looks after a machine must not be its next problem.</summary>
public static class SelfCostVerdicts
{
    public const string Cpu = "selfCost.cpu";
    public const string Memory = "selfCost.memory";
    public const string State = "selfCost.state";
    public const string Calls = "selfCost.calls";

    private const double Mib = 1024d * 1024;
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    public static IReadOnlyList<Verdict> Evaluate(SelfCost cost, Reading<SelfFiles> files, EffectiveConfig config) =>
    [
        CpuOf(cost, config.Int(ConfigKeys.Thresholds.SelfCpuSecondsWarn)),
        MemoryOf(cost, config.Int(ConfigKeys.Thresholds.SelfMemoryPercentWarn)),
        StateOf(files, cost.Earlier, config.Int(ConfigKeys.Thresholds.SelfStateMbWarn)),
        CallsOf(files, config.Int(ConfigKeys.Thresholds.SelfCallsPerHourWarn)),
    ];

    private static Verdict CpuOf(SelfCost cost, int warn)
    {
        var limit = $"warn > {VerdictText.Number(warn)} s of CPU in 24 h (thresholds.selfCpuSecondsWarn)";
        return cost.Cpu.Map(cpu => CpuDay.Of(cost.Earlier, cost.At, cpu)) switch
        {
            Reading<CpuDay>.Available { Value: var day } => new(
                Cpu,
                day.Seconds > warn ? Level.Warn : Level.Ok,
                Invariant($"{day.Seconds:0.#} s in {day.Covered.TotalHours:0.#} h"),
                limit,
                "the CPU time of wsl-care's own units; commands that a person or the extension starts are not in it"),
            var unread => VerdictText.Unknown(Cpu, limit, unread.ReasonOrEmpty),
        };
    }

    private static Verdict MemoryOf(SelfCost cost, int warn)
    {
        var limit = $"warn > {VerdictText.Number(warn)} % of a unit's own memory limit (thresholds.selfMemoryPercentWarn)";
        var earlier = cost.Earlier.Where(r => r.At > cost.At - Day && r.At <= cost.At).Select(r => r.Memory).OfType<UnitMemory>();
        var nearest = earlier.Concat(cost.Memory is { } now ? [now] : []).MaxBy(m => m.Share);
        var above = nearest?.Share * 100 > warn;
        return nearest is null || (!above && cost.MemoryNotRead.Length > 0) // a calm reading says nothing about what was not read
            ? VerdictText.Unknown(Memory, limit, cost.MemoryNotRead)
            : new(
                Memory,
                above ? Level.Warn : Level.Ok,
                Invariant($"{nearest.Bytes / Mib:0} MiB of {nearest.LimitBytes / Mib:0} MiB ({nearest.Share * 100:0.#} %)"),
                limit,
                $"{nearest.Unit} came nearest to its limit in the last 24 h; read once a second during a full run, without the cache that the kernel gives back");
    }

    private static Verdict StateOf(Reading<SelfFiles> files, IReadOnlyList<SelfCostRecord> earlier, int warn)
    {
        var limit = $"warn > {VerdictText.Number(warn)} MB (thresholds.selfStateMbWarn)";
        var disk = earlier.Where(r => r.Disk is not null).MaxBy(r => r.At)?.Disk;
        var traffic = disk is null ? string.Empty : Invariant($"; the last full run with disk figures read {disk.Read / 1e6:0} MB from the disk and wrote {disk.Written / 1e6:0} MB");
        return files switch
        {
            Reading<SelfFiles>.Available { Value: var f } => Judged(State, limit, f.Bytes > warn * 1e6, Invariant($"{f.Bytes / 1e6:0.#} MB"), Invariant($"wsl-care's own records and logs, {f.Largest.Bytes / 1e6:0.#} MB of them in {f.Largest.Folder}") + traffic, f.SizeNotRead),
            var unread => VerdictText.Unknown(State, limit, unread.ReasonOrEmpty),
        };
    }

    private static Verdict CallsOf(Reading<SelfFiles> files, int warn)
    {
        var limit = $"warn > {VerdictText.Number(warn)} runs in 60 minutes (thresholds.selfCallsPerHourWarn)";
        return files switch
        {
            Reading<SelfFiles>.Available { Value: var f } => Judged(Calls, limit, f.Busiest.Runs > warn, VerdictText.Number(f.Busiest.Runs),
                $"the busiest 60 minutes of the last 24 h, counted from the log files in {f.Busiest.Folder}; the logs do not say if the extension, a timer or a person started a run", f.RunsNotRead),
            var unread => VerdictText.Unknown(Calls, limit, unread.ReasonOrEmpty),
        };
    }

    /// <summary>A figure above its limit warns whatever else was not read; below it, a part that was not read leaves the answer open.</summary>
    private static Verdict Judged(string id, string limit, bool above, string value, string reason, IReadOnlyList<string> notRead) => (above, notRead.Count) switch
    {
        (true, 0) => new(id, Level.Warn, value, limit, reason),
        (true, _) => new(id, Level.Warn, "at least " + value, limit, reason),
        (false, > 0) => VerdictText.Unknown(id, limit, notRead[0]),
        _ => new(id, Level.Ok, value, limit, reason),
    };

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
