using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;

namespace WslCare.Core.Thresholds;

/// <summary><c>tmp.entries</c>, PURE: <c>/tmp</c> overflows (#256). Its size is in the folder sizes; this is the number of names, which
/// a cleanup by age leaves behind when something keeps touching them.</summary>
public static class TempEntriesVerdict
{
    public const string Id = "tmp.entries";

    public static Verdict Evaluate(Reading<TempEntries> entries, EffectiveConfig config)
    {
        var warn = config.Int(ConfigKeys.Thresholds.TmpEntriesWarn);
        var limit = $"warn > {VerdictText.Number(warn)} entries (thresholds.tmpEntriesWarn)";
        return entries switch
        {
            Reading<TempEntries>.Available { Value: { AtLeast: true } cut } when cut.Count <= warn =>
                VerdictText.Unknown(Id, limit, $"the listing stopped at {VerdictText.Number(cut.Count)}, under another limit; the next full run counts again"),
            Reading<TempEntries>.Available { Value: var t } => new(Id, t.Count > warn ? Level.Warn : Level.Ok, t.AtLeast ? $"more than {VerdictText.Number(t.Count - 1)}" : VerdictText.Number(t.Count), limit, "files and folders directly in /tmp"),
            var unread => VerdictText.Unknown(Id, limit, unread.ReasonOrEmpty),
        };
    }
}
