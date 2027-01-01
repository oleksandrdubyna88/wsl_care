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
public sealed record BuildFolderRemoval(long Bytes, int Files, string Stopped);

/// <summary>
/// The file system as the cleanup of old build output needs it (A24, #241). Folders are held by descriptor and never followed through
/// a link, and a removal takes only the entries that an inventory named, each still the same file: nothing that appeared, was
/// replaced or was moved in since the inventory is ever removed.
/// </summary>
public interface IBuildFolderFiles
{
    /// <summary>The inventory of the folder at the real path <paramref name="folder"/>, at most <paramref name="maxEntries"/> entries.</summary>
    BuildInventory Inventory(string folder, int maxEntries, CancellationToken cancellationToken);

    /// <summary>Removes what <paramref name="inventory"/> holds and then the folder itself, if the deletion policy allows it for <paramref name="scope"/>.</summary>
    BuildFolderRemoval RemoveInventory(string folder, BuildInventory inventory, DeletionScope scope, CancellationToken cancellationToken);

    /// <summary>Whether two files hold the same bytes; <c>false</c> when one cannot be read.</summary>
    bool SameBytes(string first, string second);

    /// <summary>Whether a file begins with the mark of a Linux program or library.</summary>
    bool IsElf(string path);
}
