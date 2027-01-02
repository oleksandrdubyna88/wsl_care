using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using WslCare.Core.Archive;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Json;

namespace WslCare.Core.BuildOutput;

/// <summary>How many projects stay for one reason of <see cref="KeepReasons"/>.</summary>
public sealed record BuildOutputKept(string Reason, int Projects, long Bytes);

/// <summary>One project whose build output is old.</summary>
/// <param name="Project">The project's folder, from the repositories folder on.</param>
public sealed record BuildOutputFolder(string Project, long Bytes, DateTimeOffset NewestUtc);

/// <summary><c>build-output scan --json</c>: what a cleaning run would remove now.</summary>
/// <param name="StoppedBy">The configuration key of the limit that ended the look at <c>~/git</c>; empty when all of it was looked at.</param>
/// <param name="Largest">At most <see cref="MaxLargest"/> of them, the largest first.</param>
/// <param name="UnreadableProcesses">Processes of the account that hide what they use.</param>
/// <param name="UnreadStartFile">The start-up file that could not be read, so that everything stays; empty when there is none.</param>
public sealed record BuildOutputScanReport(
    int SchemaVersion, string StoppedBy, int OlderThanDays, int Projects, long Bytes, int Files, IReadOnlyList<BuildOutputFolder> Largest, IReadOnlyList<BuildOutputKept> Kept, int UnreadableProcesses, string UnreadStartFile)
{
    public const int MaxLargest = 20;

    public static BuildOutputScanReport Of(BuildOutputFindings found, BuildOutputSettings settings, LinuxHostPaths paths) => new(
        Core.SchemaVersion.Current,
        found.StoppedBy,
        (int)settings.OlderThan.TotalDays,
        found.Old.Count,
        found.Old.Sum(u => u.Bytes),
        found.Old.Sum(u => u.Files),
        [.. found.Old.Take(MaxLargest).Select(u => new BuildOutputFolder(Shown(paths, u.Project.Folder), u.Bytes, u.Newest))],
        KeptOf(found),
        found.Around.Use.Unreadable,
        found.Around.References.Unread);

    internal static IReadOnlyList<BuildOutputKept> KeptOf(BuildOutputFindings found) =>
        [.. found.Units.Where(u => u.Kept.Length > 0).GroupBy(u => u.Kept).Select(g => new BuildOutputKept(g.Key, g.Count(), g.Sum(u => u.Bytes))).OrderByDescending(k => k.Bytes)];

    private static string Shown(LinuxHostPaths paths, string project) =>
        paths.GitRoots.Where(r => project.StartsWith(r + "/", StringComparison.Ordinal)).Select(r => project[(r.Length + 1)..]).FirstOrDefault(string.Empty);
}

/// <summary><c>build-output clean --json</c>: what one cleaning run removed.</summary>
/// <param name="Projects">Projects whose folders are gone.</param>
/// <param name="StoppedBy">As in the scan: the limit that ended the look at <c>~/git</c>.</param>
/// <param name="Left">Old ones that the time of the run did not reach, or not to their end.</param>
/// <param name="Changed">Old ones that changed, or came into use, between the judgement and the removal.</param>
/// <param name="Failed">Old ones that could not be removed whole.</param>
public sealed record BuildOutputCleanReport(int SchemaVersion, string RunId, string StoppedBy, int Projects, long Bytes, int Files, int Left, int Changed, int Failed, IReadOnlyList<BuildOutputKept> Kept);

/// <summary>The answers of the account's own process, judged before root takes one figure from them: they are data, never an instruction.</summary>
public static class BuildOutputAnswers
{
    private const int MaxPath = 4096;

    /// <summary>What may have ended a look: a CLOSED set.</summary>
    private static readonly string[] Limits = [string.Empty, ConfigKeys.BuildOutput.ScanMaxSeconds.Name, ConfigKeys.BuildOutput.ScanMaxEntries.Name];

    public static ChildAnswer<BuildOutputScanReport> Scan(string json) =>
        Parsed(json, WslCareJsonContext.Default.BuildOutputScanReport, r =>
            r.SchemaVersion == SchemaVersion.Current && Limits.Contains(r.StoppedBy) && AllCounts(r.OlderThanDays, r.Projects, r.Bytes, r.Files, r.UnreadableProcesses) && IsKept(r.Kept)
            && r.Largest is { Count: <= BuildOutputScanReport.MaxLargest } && r.Largest.Count <= r.Projects && r.Largest.All(IsFolder)
            && r.UnreadStartFile is { Length: <= MaxPath } && !r.UnreadStartFile.Any(char.IsControl));

    public static ChildAnswer<BuildOutputCleanReport> Clean(string json, string runId) =>
        Parsed(json, WslCareJsonContext.Default.BuildOutputCleanReport, r =>
            r.SchemaVersion == SchemaVersion.Current && r.RunId == runId && Limits.Contains(r.StoppedBy) && AllCounts(r.Projects, r.Bytes, r.Files, r.Left, r.Changed, r.Failed) && IsKept(r.Kept));

    private static ChildAnswer<T> Parsed<T>(string json, JsonTypeInfo<T> type, Func<T, bool> holds)
    {
        try
        {
            return JsonSerializer.Deserialize(json, type) is { } value && holds(value)
                ? new ChildAnswer<T>.Valid(value)
                : new ChildAnswer<T>.Invalid("it is not an answer of this version, or a figure in it is out of range");
        }
        catch (JsonException)
        {
            return new ChildAnswer<T>.Invalid("it is not valid JSON");
        }
    }

    private static bool AllCounts(params long[] figures) => figures.All(f => f >= 0);

    private static bool IsKept(IReadOnlyList<BuildOutputKept>? kept) =>
        kept is not null && kept.Count <= KeepReasons.All.Count && kept.All(k => k is not null && KeepReasons.All.Contains(k.Reason) && AllCounts(k.Projects, k.Bytes));

    private static bool IsFolder(BuildOutputFolder folder) =>
        folder is { Project.Length: > 0 and <= MaxPath, Bytes: >= 0 } && !folder.Project.StartsWith('/') && !folder.Project.Any(char.IsControl) && !folder.Project.Split('/').Any(s => s is "" or "." or "..");
}
