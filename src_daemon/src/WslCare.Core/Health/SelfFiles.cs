using System.Globalization;
using System.Text.RegularExpressions;

using WslCare.Core.Collectors;
using WslCare.Core.Files;
using WslCare.Core.Folders;
using WslCare.Core.Hosting;

namespace WslCare.Core.Health;

/// <summary>The most runs of the program that one log folder shows in any 60 minutes of the last day.</summary>
public sealed record BusiestHour(int Runs, string Folder);

/// <summary>The folder that holds the most of them.</summary>
public sealed record FolderBytes(string Folder, long Bytes);

/// <summary>
/// What wsl-care keeps on the disk, and how often it was started (#230): the state and the logs of the system and of each account. Every
/// run leaves one log file with its start in the name, so the runs are counted from names alone and no call writes more than before.
/// The names do not tell who started a run.
/// </summary>
/// <param name="SizeNotRead">Why <paramref name="Bytes"/> is only a lower bound, one line each.</param>
/// <param name="RunsNotRead">Why <paramref name="Busiest"/> is only a lower bound, one line each.</param>
public sealed partial record SelfFiles(long Bytes, FolderBytes Largest, BusiestHour Busiest, IReadOnlyList<string> SizeNotRead, IReadOnlyList<string> RunsNotRead)
{
    /// <summary>The listing of one day stops here, and its figure is then only a lower bound.</summary>
    private const int MaxNames = 50000;

    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly IReadOnlySet<string> Any = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>One deadline bounds the walks and the listings together.</summary>
    public static SelfFiles Read(IFileSystem files, LinuxHostPaths paths, TimeProvider clock, CancellationToken cancellationToken)
    {
        var started = clock.GetTimestamp();
        TimeSpan Left() => FolderSizes.Limits.MaxDuration - clock.GetElapsedTime(started);
        var own = paths.Homes.Select(home => paths.Rules.Join(home, ".local", "state", "wsl-care")).ToList();

        var logs = own.Select(folder => paths.Rules.Join(folder, "logs")).Prepend(paths.LogDirectory).ToList();
        var bounds = new ListingBounds(MaxNames, () => Left() <= TimeSpan.Zero, cancellationToken);
        var runs = logs.Select(folder => Runs(files, paths, folder, clock.GetUtcNow(), bounds)).ToList();

        var sizes = own.Prepend(paths.LogDirectory).Prepend(paths.StateDirectory).Select(folder => Size(files, folder, Left(), cancellationToken)).ToList();
        return new SelfFiles(
            sizes.Aggregate(0L, (sum, s) => long.MaxValue - sum < s.Bytes ? long.MaxValue : sum + s.Bytes), // sparse files of an account can claim any size
            sizes.Select(s => new FolderBytes(s.Folder, s.Bytes)).MaxBy(f => f.Bytes) ?? new FolderBytes(paths.StateDirectory, 0),
            runs.Select(r => r.Busiest).MaxBy(b => b.Runs) ?? new BusiestHour(0, paths.LogDirectory),
            [.. sizes.Select(s => s.NotRead).Where(why => why.Length > 0)],
            [.. runs.SelectMany(r => r.NotRead)]);
    }

    private static (string Folder, long Bytes, string NotRead) Size(IFileSystem files, string folder, TimeSpan left, CancellationToken cancellationToken) =>
        left <= TimeSpan.Zero ? (folder, 0, $"{folder} was not measured: the time limit was used up")
        : files.WalkTree(folder, FolderSizes.Limits with { MaxDuration = left }, new TreeRules(Any, Any) { CountDenied = true }, cancellationToken) switch
        {
            TreeMeasure.Measured m => (folder, m.Bytes, !m.Complete ? m.Note : m.Denied > 0 ? $"a part of {folder} could not be read" : string.Empty),
            TreeMeasure.Unreadable u => (folder, 0, u.Reason),
            _ => (folder, 0, string.Empty),
        };

    private static (BusiestHour Busiest, IReadOnlyList<string> NotRead) Runs(IFileSystem files, LinuxHostPaths paths, string folder, DateTimeOffset now, ListingBounds bounds)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var days = new[] { today.AddDays(-1), today }.Select(day => (Day: day, Listing: files.ListEntries(paths.Rules.Join(folder, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), bounds))).ToList();
        var starts = days.SelectMany(d => d.Listing is EntryListing.Listed listed ? listed.Entries.SelectMany(e => Start(d.Day, e.Name)) : [])
            .Where(start => start > now - TimeSpan.FromDays(1) && start <= now).Order().ToList();
        return (new BusiestHour(MostInAnHour(starts), folder), [.. days.Select(d => Cut(d.Listing)).Where(why => why.Length > 0)]);
    }

    private static string Cut(EntryListing listing) => listing switch
    {
        EntryListing.Listed { Complete: false } cut => cut.Note,
        EntryListing.Unreadable unreadable => unreadable.Reason,
        _ => string.Empty,
    };

    private static int MostInAnHour(List<DateTimeOffset> starts)
    {
        var (most, first) = (0, 0);
        for (var last = 0; last < starts.Count; last++)
        {
            while (starts[last] - starts[first] >= Hour)
            {
                first++;
            }

            most = Math.Max(most, last - first + 1);
        }

        return most;
    }

    /// <summary>When the run of this log file started; nothing for another name.</summary>
    private static IEnumerable<DateTimeOffset> Start(DateOnly day, string name) =>
        LogName().Match(name) is { Success: true } match && TimeOnly.TryParseExact(match.Groups[1].ValueSpan, "HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? [new DateTimeOffset(day.ToDateTime(time), TimeSpan.Zero)]
            : [];

    [GeneratedRegex(@"^wsl-care-(\d\d-\d\d-\d\d)-\d+\.log$")]
    private static partial Regex LogName();
}
