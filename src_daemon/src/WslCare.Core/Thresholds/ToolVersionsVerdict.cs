using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;

namespace WslCare.Core.Thresholds;

/// <summary><c>tools.oldVersions</c>, PURE: a tool that updates itself left more than <c>thresholds.toolVersionsWarn</c> versions in one
/// folder (#256). Each is some hundred megabytes, and no cleanup takes them: they stand in the folders of agents.</summary>
public static class ToolVersionsVerdict
{
    public const string Id = "tools.oldVersions";

    public static Verdict Evaluate(Reading<ToolVersions> versions, EffectiveConfig config)
    {
        var warn = config.Int(ConfigKeys.Thresholds.ToolVersionsWarn);
        var limit = $"warn > {VerdictText.Number(warn)} versions in one folder (thresholds.toolVersionsWarn)";
        return versions switch
        {
            Reading<ToolVersions>.Available { Value: var read } => Judged(read, warn, limit),
            var unread => VerdictText.Unknown(Id, limit, unread.ReasonOrEmpty),
        };
    }

    private static Verdict Judged(ToolVersions read, int warn, string limit)
    {
        var most = read.Folders.Select(f => f.Count).DefaultIfEmpty(0).Max();
        var above = read.Folders.Where(f => f.Count > warn).OrderByDescending(f => f.Count).ThenBy(f => f.Path, StringComparer.Ordinal).ToList();
        return (above.Count, read.NotRead.Count) switch
        {
            ( > 0, _) => new(Id, Level.Warn, VerdictText.Number(most), limit, "old versions are kept, and nothing deletes them: " + string.Join(", ", above.Select(f => $"{VerdictText.Number(f.Count)} in {f.Path}"))),
            (0, > 0) => VerdictText.Unknown(Id, limit, read.NotRead[0]),
            _ => new(Id, Level.Ok, VerdictText.Number(most), limit, "the most versions of one agent CLI or editor server in one folder"),
        };
    }
}
