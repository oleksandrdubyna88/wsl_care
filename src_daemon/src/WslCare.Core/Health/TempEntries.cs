using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;

namespace WslCare.Core.Health;

/// <summary>How many entries stand directly in <c>/tmp</c> (#256): names from one listing, nothing opened, nothing below.</summary>
/// <param name="AtLeast">The count stopped one past the limit: how many more there are does not matter.</param>
public sealed record TempEntries(int Count, bool AtLeast)
{
    /// <summary>Counts to one past the warning limit and no further, so a folder of millions costs no more than the limit does.</summary>
    public static Reading<TempEntries> Read(IFileSystem files, string directory, TimeProvider clock, CancellationToken cancellationToken)
    {
        var started = clock.GetTimestamp();
        var enough = Tuning.Current.Int(ConfigKeys.Thresholds.TmpEntriesWarn) + 1;
        return files.ListEntries(directory, new ListingBounds(enough, () => clock.GetElapsedTime(started) > Folders.FolderSizes.Limits.MaxDuration, cancellationToken)) switch
        {
            EntryListing.Listed listed when listed.Complete || listed.Entries.Count >= enough => Reading.Of(new TempEntries(listed.Entries.Count, !listed.Complete)),
            EntryListing.Listed cut => Reading.Missing<TempEntries>(cut.Note),
            EntryListing.Unreadable unreadable => Reading.Missing<TempEntries>($"{directory} could not be listed: {unreadable.Reason}"),
            _ => throw new System.Diagnostics.UnreachableException("EntryListing is a closed set"),
        };
    }
}
