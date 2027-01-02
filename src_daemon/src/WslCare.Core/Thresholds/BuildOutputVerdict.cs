using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Records;

namespace WslCare.Core.Thresholds;

/// <summary><c>disk.buildOutput</c>, PURE: the <c>bin</c> and <c>obj</c> folders under <c>~/git</c> grew past
/// <c>thresholds.buildOutputWarnGb</c> (#256). An incomplete walk proves "too much" and never "little enough".
/// Where the repositories are somewhere else, the value says that there is no such folder: "0 GB" would read as measured.</summary>
public static class BuildOutputVerdict
{
    public const string Id = "disk.buildOutput";

    private const double Gb = 1e9;
    private const string What = "bin and obj folders under ~/git (thresholds.buildOutputWarnGb)";

    public static Verdict Evaluate(Reading<FolderSize> folder, EffectiveConfig config)
    {
        var warn = config.Int(ConfigKeys.Thresholds.BuildOutputWarnGb);
        var limit = $"warn > {VerdictText.Number(warn)} GB";
        return folder switch
        {
            Reading<FolderSize>.Available { Value: { DoesNotExist: true } none } => new(Id, Level.Ok, "no ~/git folder", limit, $"nothing was measured: {none.Unavailable}"),
            Reading<FolderSize>.Available { Value: { Measured: true } size } => Judged(size, size.Bytes > warn * Gb, limit),
            Reading<FolderSize>.Available { Value: var failed } => VerdictText.Unknown(Id, limit, failed.Unavailable),
            var unread => VerdictText.Unknown(Id, limit, unread.ReasonOrEmpty),
        };
    }

    private static Verdict Judged(FolderSize size, bool above, string limit) => (above, size.Complete) switch
    {
        (true, true) => new(Id, Level.Warn, Text(Math.Ceiling(Tenths(size))), limit, $"{What}: a build makes them again"),
        (true, false) => new(Id, Level.Warn, AtLeast(size), limit, $"{What}: a build makes them again"),
        (false, true) => new(Id, Level.Ok, Text(Math.Floor(Tenths(size))), limit, What),
        _ => new(Id, Level.Unknown, AtLeast(size), limit, "the walk of ~/git reached its ceiling, so the whole size is not known"),
    };

    private static double Tenths(FolderSize size) => size.Bytes / Gb * 10;

    private static string AtLeast(FolderSize size) => "at least " + Text(Math.Floor(Tenths(size)));

    /// <summary>Rounded away from the limit, so the figure never contradicts the level beside it.</summary>
    private static string Text(double tenths) => string.Create(CultureInfo.InvariantCulture, $"{tenths / 10:0.0} GB");
}
