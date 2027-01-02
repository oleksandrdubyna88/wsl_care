using WslCare.Core.Files.Deletion;

namespace WslCare.Core.Files;

/// <summary>One entry below a build folder, as <c>statx</c> described it: what a removal compares before it takes the entry away.</summary>
/// <param name="Path">Relative to the folder, <c>/</c>-separated.</param>
/// <param name="NewestUtc">The later of the last write and the creation: a file copied in with an old write time is still new.</param>
public sealed record BuildEntry(string Path, bool IsFolder, long Length, DateTimeOffset LastWriteUtc, DateTimeOffset NewestUtc, FileIdentity Identity);

/// <summary>Everything below one build folder at one moment, each folder before what it holds.</summary>
/// <param name="Problem">Why the folder cannot be judged as a whole (a link inside, another file system, a limit); empty when it was read to its end.</param>
public sealed record BuildInventory(FileIdentity Folder, IReadOnlyList<BuildEntry> Entries, string Problem)
{
    public static BuildInventory Unusable(string problem) => new(default, [], problem);
}

/// <summary>What a removal took away, and why it stopped; <paramref name="Stopped"/> is empty when the folder is gone.</summary>
public sealed record BuildFolderRemoval(long Bytes, int Files, string Stopped)
{
    /// <summary>Why a removal stopped when its time was used up: the next run goes on.</summary>
    public const string TimeIsUp = "the time of this run was used up";
}

/// <summary>
/// The file system as the cleanup of old build output needs it (A24, #241). Folders are held by descriptor and never followed through
/// a link, and a removal takes only the entries that an inventory named, each compared right before it goes: the same file, size and write
/// time. What appeared, was replaced or was moved in since the inventory stops it.
/// </summary>
/// <remarks>Linux removes by name: a file that another program renames over the name BETWEEN the comparison and the removal is lost. Moving each
/// file aside first would not close this (a program may hold the folder open) and would leave strange names after a crash.</remarks>
public interface IBuildFolderFiles
{
    /// <summary>The inventory of the folder at the real path <paramref name="folder"/>, at most <paramref name="maxEntries"/> entries.</summary>
    BuildInventory Inventory(string folder, int maxEntries, CancellationToken cancellationToken);

    /// <summary>Removes what <paramref name="inventory"/> holds and then the folder itself, if the deletion policy allows it for <paramref name="scope"/>. What is
    /// in one folder goes in the order of the inventory, a folder in it as a whole.</summary>
    BuildFolderRemoval RemoveInventory(string folder, BuildInventory inventory, DeletionScope scope, CancellationToken cancellationToken);

    /// <summary>Whether two files hold the same bytes; <c>false</c> when one cannot be read.</summary>
    bool SameBytes(string first, string second, CancellationToken cancellationToken);

    /// <summary>Whether a file begins with the mark of a Linux program or library.</summary>
    bool IsElf(string path);
}
