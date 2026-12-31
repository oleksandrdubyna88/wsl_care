using WslCare.Core.Collectors;
using WslCare.Core.Health;

namespace WslCare.Core.Thresholds;

/// <summary><c>kernel.oomKills</c>, PURE: critical when the machine ran out of memory, a warning when only a limited group did (#256).</summary>
public static class OomVerdict
{
    public const string Id = "kernel.oomKills";

    private const int GroupsShown = 5;
    private const string Limit = "critical when the machine ran out of memory, warn when only a limited group did";

    public static Verdict Evaluate(Reading<KernelSignals> kernel) => kernel switch
    {
        Reading<KernelSignals>.Available { Value.Kills: var kills } => new(Id, LevelOf(kills), VerdictText.Number(kills.Total), Limit, Reason(kills)),
        var unread => VerdictText.Unknown(Id, Limit, unread.ReasonOrEmpty),
    };

    private static Level LevelOf(OomKills kills) => kills switch
    {
        { Machine: > 0 } => Level.Critical,
        { Total: > 0 } => Level.Warn,
        _ => Level.Ok,
    };

    private static string Reason(OomKills kills)
    {
        var groups = kills.Groups.Count > 0
            ? $"groups that hit their own memory limit: {VerdictText.Shown(kills.Groups, GroupsShown, g => $"{g.Name} ({VerdictText.Number(g.Kills)})")}"
            : "no limited group hit its own limit";
        return $"OOM kills since the last run: {VerdictText.Number(kills.Machine)} of the whole machine; {groups}";
    }
}
