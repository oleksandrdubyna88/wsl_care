using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Records;

namespace WslCare.Core.Thresholds;

/// <summary><c>disk.buildOutput</c>, PURE: the <c>bin</c> and <c>obj</c> folders under <c>~/git</c> grew past
/// <c>thresholds.buildOutputWarnGb</c> (#256). An incomplete walk proves "too much" and never "little enough".
/// Where the repositories are somewhere else, the value says that there is no such folder: "0 GB" would read as measured. With folders
/// of <c>walk.repositoryFolders</c> it judges the sum, and one that was not measured to its end leaves the size unknown.</summary>
public static class BuildOutputVerdict
{
    public const string Id = "disk.buildOutput";

    private const double Gb = 1e9;
    private const string What = "bin and obj folders under ~/git (thresholds.buildOutputWarnGb)";
    private const string Cut = "the walk of ~/git reached its ceiling, so the whole size is not known";
    private const int MostNamed = 3;

    /// <param name="named">The rows of the named folders; with none of them the answer is the one of <c>~/git</c> alone.</param>
    public static Verdict Evaluate(Reading<FolderSize> git, IReadOnlyList<FolderSize> named, EffectiveConfig config)
    {
        if (named.Count == 0)
        {
            return Evaluate(git, config);
        }

        var (warn, own) = (config.Int(ConfigKeys.Thresholds.BuildOutputWarnGb), git.Map(g => new[] { g }).ValueOr([]));
        IReadOnlyList<string> gaps = [.. new[] { git.ReasonOrEmpty }.Concat(own.Where(g => !g.DoesNotExist).Concat(named).Select(Gap)).Where(gap => gap.Length > 0)];
        IReadOnlyList<FolderSize> measured = [.. own.Concat(named).Where(f => f.Measured)];
        var (limit, unknown) = ($"warn > {VerdictText.Number(warn)} GB", VerdictText.Shown(gaps, MostNamed, gap => gap));
        var what = $"bin and obj folders under {VerdictText.Shown(measured, MostNamed, f => f.Path)} (thresholds.buildOutputWarnGb)";
        var size = new FolderSize(Id, string.Empty, measured.Sum(f => f.Bytes), 0, gaps.Count == 0, string.Empty);
        return measured.Count == 0
            ? VerdictText.Unknown(Id, limit, unknown)
            : Judged(size, size.Bytes > warn * Gb, limit, gaps.Count == 0 ? what : $"{unknown}; {what}", $"the whole size is not known: {unknown}");
    }

    /// <summary>What is not known of a folder; empty for one that was read to its end, or whose bytes are in another one's row.</summary>
    private static string Gap(FolderSize folder) => folder switch
    {
        { CountedIn: not null } or { Measured: true, Complete: true } => string.Empty,
        { Measured: false } => folder.Unavailable,
        { Denied: { } denied } => $"{folder.Path}: {VerdictText.Number(denied)} of its folders could not be opened",
        _ => $"{folder.Path} was not read to its end",
    };

    public static Verdict Evaluate(Reading<FolderSize> folder, EffectiveConfig config)
    {
        var warn = config.Int(ConfigKeys.Thresholds.BuildOutputWarnGb);
        var limit = $"warn > {VerdictText.Number(warn)} GB";
        return folder switch
        {
            Reading<FolderSize>.Available { Value: { DoesNotExist: true } none } => new(Id, Level.Ok, "no ~/git folder", limit, $"nothing was measured: {none.Unavailable}"),
            Reading<FolderSize>.Available { Value: { Measured: true } size } => Judged(size, size.Bytes > warn * Gb, limit, What, Cut),
            Reading<FolderSize>.Available { Value: var failed } => VerdictText.Unknown(Id, limit, failed.Unavailable),
            var unread => VerdictText.Unknown(Id, limit, unread.ReasonOrEmpty),
        };
    }

    private static Verdict Judged(FolderSize size, bool above, string limit, string what, string gap) => (above, size.Complete) switch
    {
        (true, true) => new(Id, Level.Warn, Text(Math.Ceiling(Tenths(size))), limit, $"{what}: a build makes them again"),
        (true, false) => new(Id, Level.Warn, AtLeast(size), limit, $"{what}: a build makes them again"),
        (false, true) => new(Id, Level.Ok, Text(Math.Floor(Tenths(size))), limit, what),
        _ => new(Id, Level.Unknown, AtLeast(size), limit, gap),
    };

    private static double Tenths(FolderSize size) => size.Bytes / Gb * 10;

    private static string AtLeast(FolderSize size) => "at least " + Text(Math.Floor(Tenths(size)));

    /// <summary>Rounded away from the limit, so the figure never contradicts the level beside it.</summary>
    private static string Text(double tenths) => string.Create(CultureInfo.InvariantCulture, $"{tenths / 10:0.0} GB");
}
