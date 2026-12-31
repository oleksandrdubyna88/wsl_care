using WslCare.Core.Collectors;
using WslCare.Core.Files;
using WslCare.Core.Folders;
using WslCare.Core.Hosting;

namespace WslCare.Core.Health;

/// <summary>One folder where a tool that updates itself keeps each version, and how many stand there.</summary>
/// <param name="Cut">Why the listing stopped early, so there are at least <paramref name="Count"/>; empty for a whole one.</param>
public sealed record VersionFolder(string Path, int Count, string Cut);

/// <summary>The versions that agent CLIs and editor servers leave behind (#256): names from one listing per folder. Nothing in them is
/// opened, moved or deleted.</summary>
/// <param name="NotRead">Why a folder could not be counted, one line each.</param>
public sealed record ToolVersions(IReadOnlyList<VersionFolder> Folders, IReadOnlyList<string> NotRead)
{
    /// <summary>It bounds one listing, above the largest <c>thresholds.toolVersionsWarn</c>. One deadline bounds all of them together.</summary>
    private const int MaxNames = 2000;

    /// <summary>Below a home: where the versions stand, and what one version is there. Each entry of that kind counts, except one whose name starts with a dot.</summary>
    private static readonly (string[] Path, EntryKind Version)[] Known =
    [
        ([".local", "share", "claude", "versions"], EntryKind.File),
        ([".codex", "packages", "standalone", "releases"], EntryKind.Directory),
        ([".vscode-server", "cli", "servers"], EntryKind.Directory),
        ([".cursor-server", "cli", "servers"], EntryKind.Directory),
    ];

    public static ToolVersions Read(IFileSystem files, LinuxHostPaths paths, TimeProvider clock, CancellationToken cancellationToken)
    {
        var started = clock.GetTimestamp();
        var bounds = new ListingBounds(MaxNames, () => clock.GetElapsedTime(started) > FolderSizes.Limits.MaxDuration, cancellationToken);
        var read = paths.Homes
            .SelectMany(home => Known.Select(known => (Path: known.Path.Aggregate(home, (path, part) => paths.Rules.Join(path, part)), known.Version)))
            .Select(folder => Count(folder.Path, folder.Version, files.ListEntries(folder.Path, bounds)))
            .ToList();
        return new ToolVersions(
            [.. read.OfType<Reading<VersionFolder>.Available>().Select(r => r.Value)],
            [.. read.Where(r => r is not Reading<VersionFolder>.Available).Select(r => r.ReasonOrEmpty)]);
    }

    private static Reading<VersionFolder> Count(string path, EntryKind version, EntryListing listing) => listing switch
    {
        EntryListing.Listed listed => Reading.Of(new VersionFolder(path, listed.Entries.Count(e => e.Kind == version && !e.Name.StartsWith('.')), listed.Complete ? string.Empty : listed.Note)),
        EntryListing.Unreadable unreadable => Reading.Missing<VersionFolder>(unreadable.Reason),
        _ => throw new System.Diagnostics.UnreachableException("EntryListing is a closed set"),
    };
}
