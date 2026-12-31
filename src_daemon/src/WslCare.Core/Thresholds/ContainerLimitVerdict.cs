using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;

namespace WslCare.Core.Thresholds;

/// <summary>
/// <c>containers.noMemoryLimit</c>, PURE (#256): a container without a memory limit that already holds a large part of the machine can
/// take the rest of it. A small one without a limit is common and no fault: it is counted in the reason and does not warn.
/// </summary>
public static class ContainerLimitVerdict
{
    public const string Id = "containers.noMemoryLimit";

    private const int Shown = 5;
    private const int IdShown = 12;
    private const double Gib = 1024d * 1024 * 1024;

    public static Verdict Evaluate(Reading<ContainerSet> containers, Reading<long> machineBytes, EffectiveConfig config)
    {
        var percent = config.Int(ConfigKeys.Containers.NoLimitWarnPercent);
        var limit = $"warn when a container without a memory limit holds > {VerdictText.Number(percent)} % of the memory (containers.noLimitWarnPercent)";
        return containers switch
        {
            Reading<ContainerSet>.Available { Value.Containers: var list } => Judged([.. list.Select(c => (c, IsThreat(c, machineBytes, percent)))], limit),
            var unread => VerdictText.Unknown(Id, limit, unread.ReasonOrEmpty),
        };
    }

    /// <summary>A known threat wins over a container that could not be read, whatever their order.</summary>
    private static Verdict Judged(IReadOnlyList<(ContainerMemory Container, Reading<bool> Threat)> judged, string limit)
    {
        var threats = judged.Where(j => j.Threat.ValueOr(false)).Select(j => j.Container).OrderByDescending(Held).ToList();
        var unread = judged.Where(j => !j.Threat.IsAvailable).Select(j => j.Threat.ReasonOrEmpty).ToList();
        return (threats.Count, unread.Count) switch
        {
            ( > 0, _) => new(Id, Level.Warn, VerdictText.Number(threats.Count), limit, $"without a limit: {VerdictText.Shown(threats, Shown, Line)}"),
            (_, > 0) => VerdictText.Unknown(Id, limit, $"{VerdictText.Number(unread.Count)} could not be judged ({unread[0]})"),
            _ => new(Id, Level.Ok, "0", limit, Counted([.. judged.Select(j => j.Container)])),
        };
    }

    /// <summary>One "no" settles it: a limited container is no threat whatever it holds, and neither is a small one.</summary>
    private static Reading<bool> IsThreat(ContainerMemory container, Reading<long> machineBytes, int percent)
    {
        var isLarge = Reading.Combine(container.AnonShmemBytes, machineBytes, (held, total) => held * 100d > total * (double)percent);
        return !container.Unlimited.ValueOr(true) || !isLarge.ValueOr(true)
            ? Reading.Of(false)
            : Reading.Combine(container.Unlimited, isLarge, (unlimited, large) => unlimited && large);
    }

    private static string Counted(IReadOnlyList<ContainerMemory> all)
    {
        var unlimited = all.Count(c => c.Unlimited.ValueOr(false));
        var unread = all.Count(c => !c.Unlimited.IsAvailable);
        var note = unread > 0 ? $"; the limit of {VerdictText.Number(unread)} could not be read" : string.Empty;
        return $"{VerdictText.Number(unlimited)} of {VerdictText.Number(all.Count)} containers have no memory limit, and none of them is large{note}";
    }

    private static long Held(ContainerMemory c) => c.AnonShmemBytes.ValueOr(0);

    private static string Line(ContainerMemory c) => string.Create(CultureInfo.InvariantCulture, $"{c.Id[..Math.Min(IdShown, c.Id.Length)]} holds {Held(c) / Gib:0.0} GiB");
}
