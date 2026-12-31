using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Records;

namespace WslCare.Core.Thresholds;

/// <summary>
/// The verdicts a look by hand at three machines found missing (#256), PURE: whose memory ran out (<c>kernel.oomKills</c>), a restart
/// the system asks for (<c>host.rebootRequired</c>) and build output that grew without a word (<c>disk.buildOutput</c>). They report;
/// no action reads them.
/// </summary>
public static class MissedChecks
{
    public const string OomId = "kernel.oomKills";
    public const string RebootId = "host.rebootRequired";
    public const string BuildOutputId = "disk.buildOutput";

    private const double Gb = 1e9;
    private const int GroupsShown = 5;
    private const int PackagesShown = 10;
    private const string OomLimit = "critical when the machine ran out of memory, warn when only a limited group did";
    private const string RebootLimit = "warn when the system asks for a restart";

    public static Verdict Oom(Reading<KernelSignals> kernel) => kernel switch
    {
        Reading<KernelSignals>.Available { Value.Kills: var kills } => new(OomId, OomLevel(kills), Number(kills.Total), OomLimit, OomReason(kills)),
        var unread => Unknown(OomId, OomLimit, unread.ReasonOrEmpty),
    };

    private static Level OomLevel(OomKills kills) => kills switch
    {
        { Machine: > 0 } => Level.Critical,
        { Total: > 0 } => Level.Warn,
        _ => Level.Ok,
    };

    private static string OomReason(OomKills kills)
    {
        var groups = kills.Groups.Count > 0
            ? $"groups that hit their own memory limit: {Shown([.. kills.Groups.Select(g => $"{g.Name} ({Number(g.Kills)})")], GroupsShown)}"
            : "no limited group hit its own limit";
        return $"OOM kills since the last run: {Number(kills.Machine)} of the whole machine; {groups}";
    }

    public static Verdict Reboot(Reading<RebootNotice> notice) => notice switch
    {
        Reading<RebootNotice>.Available { Value: { Required: true } asked } => new(RebootId, Level.Warn, "yes", RebootLimit, asked.Packages.Count > 0
            ? $"updates take effect after a restart: {Shown(asked.Packages, PackagesShown)}"
            : "updates take effect after a restart"),
        Reading<RebootNotice>.Available => new(RebootId, Level.Ok, "no", RebootLimit, "the system asks for no restart"),
        var unread => Unknown(RebootId, RebootLimit, unread.ReasonOrEmpty),
    };

    /// <summary>An incomplete walk proves "too much" and never "little enough".</summary>
    public static Verdict BuildOutput(Reading<FolderSize> folder, EffectiveConfig config)
    {
        var warn = config.Int(ConfigKeys.Thresholds.BuildOutputWarnGb);
        var limit = $"warn > {Number(warn)} GB";
        return folder switch
        {
            Reading<FolderSize>.Available { Value: { DoesNotExist: true } none } => new(BuildOutputId, Level.Ok, "0 GB", limit, none.Unavailable),
            Reading<FolderSize>.Available { Value: { Measured: true } size } => BuildOutput(size, size.Bytes > warn * Gb, limit),
            Reading<FolderSize>.Available { Value: var failed } => Unknown(BuildOutputId, limit, failed.Unavailable),
            var unread => Unknown(BuildOutputId, limit, unread.ReasonOrEmpty),
        };
    }

    private static Verdict BuildOutput(FolderSize size, bool above, string limit)
    {
        var value = string.Create(CultureInfo.InvariantCulture, $"{(size.Complete ? string.Empty : "at least ")}{size.Bytes / Gb:0.0} GB");
        return (above, size.Complete) switch
        {
            (true, _) => new(BuildOutputId, Level.Warn, value, limit, "bin and obj folders under ~/git (thresholds.buildOutputWarnGb): a build makes them again"),
            (_, true) => new(BuildOutputId, Level.Ok, value, limit, "bin and obj folders under ~/git (thresholds.buildOutputWarnGb)"),
            _ => new(BuildOutputId, Level.Unknown, value, limit, "the walk of ~/git reached its ceiling, so the whole size is not known"),
        };
    }

    /// <summary>The first <paramref name="most"/> of <paramref name="items"/>, and how many more there are.</summary>
    internal static string Shown(IReadOnlyList<string> items, int most) =>
        string.Join(", ", items.Take(most)) + (items.Count > most ? $" and {Number(items.Count - most)} more" : string.Empty);

    internal static Verdict Unknown(string id, string limit, string reason) => new(id, Level.Unknown, string.Empty, limit, reason);

    internal static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
