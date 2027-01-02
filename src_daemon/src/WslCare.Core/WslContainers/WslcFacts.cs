namespace WslCare.Core.WslContainers;

/// <summary>A volume in a container, and whether the container can only read it.</summary>
/// <param name="Volume">The volume, or <see cref="Every"/>.</param>
/// <param name="Destination">Its folder in the container; empty when that is not the folder of the volume's files.</param>
public sealed record WslcMount(string Volume, string Destination, bool ReadOnly)
{
    /// <summary>A folder that holds the folders of all volumes, mounted by its path. No volume can have this name.</summary>
    public const string Every = "*";

    public bool Holds(string volume) => Volume == volume || Volume == Every;
}

/// <summary>One container of a session.</summary>
/// <param name="Image">The id of its image.</param>
/// <param name="State">Docker's word: <c>running</c>, <c>exited</c>, <c>created</c>, …</param>
/// <param name="LastChange">The newest of its created, started and ended time.</param>
/// <param name="Started">When it was last started; <c>null</c> when it never was.</param>
public sealed record WslcContainer(
    string Id,
    string Name,
    string Image,
    string State,
    DateTimeOffset Created,
    DateTimeOffset LastChange,
    DateTimeOffset? Started,
    IReadOnlyList<WslcMount> Mounts,
    IReadOnlyDictionary<string, string> Labels)
{
    /// <summary>Not at work and never will be by itself. Every other state counts as in use.</summary>
    public bool Stopped => State is "exited" or "created";
}

/// <summary>One image of a session.</summary>
/// <param name="Names">Its names with tags.</param>
/// <param name="Digests">Its names in a registry; none for an image that was built here.</param>
/// <param name="Tagged">When it last got a name; <c>null</c> when Docker has no such time.</param>
/// <param name="Layer">The folder of its top layer; empty when the storage driver is not overlay2.</param>
public sealed record WslcImage(
    string Id,
    IReadOnlyList<string> Names,
    IReadOnlyList<string> Digests,
    DateTimeOffset? Tagged,
    long Bytes,
    string Layer,
    IReadOnlyDictionary<string, string> Labels)
{
    /// <summary>What a person knows it by.</summary>
    public string Shown => Names.Concat(Digests).FirstOrDefault(Id);
}

/// <summary>When the file <c>link</c> of a layer was read and written. Docker reads it when it makes a container or a build step from the
/// layer, and <c>relatime</c> writes the time of the first read in about a day.</summary>
public sealed record LayerUse(DateTimeOffset Read, DateTimeOffset Written);

/// <summary>A volume as Docker itself describes it.</summary>
public sealed record WslcVolume(string Name, string Driver, string Folder, bool HasOptions, IReadOnlyDictionary<string, string> Labels);

/// <summary>What Docker's events still say about one container: also of one that is gone.</summary>
/// <param name="ImageName">The image as it was typed; empty when no event names it.</param>
/// <param name="Created">When it was created; <c>null</c> when that event is gone.</param>
public sealed record WslcEventContainer(string Id, string ImageName, DateTimeOffset? Created, DateTimeOffset LastSeen, IReadOnlyList<WslcMount> Mounts)
{
    /// <summary>Whether its removal is among them.</summary>
    public bool Removed { get; init; }
}

/// <summary>The disk of a session, as <c>df</c> counts it.</summary>
public sealed record WslcSpace(long Total, long Used, long Free);

/// <summary>The size of one volume.</summary>
public sealed record WslcVolumeSize(string Name, long Bytes);

/// <summary>What images and volumes hold.</summary>
public sealed record WslcUse(long ImageBytes, IReadOnlyList<WslcVolumeSize> Largest);

/// <summary>A symbolic link in a volume, with its target as it is written in the link.</summary>
public sealed record WslcLink(string Path, string Target);

/// <summary>What one listing of a volume printed: its large files and those that tell of a database or a repository, every symbolic link, and
/// the folders that tell of a store.</summary>
public sealed record WslcListing(IReadOnlyList<WslcFile> Files, IReadOnlyList<WslcLink> Links, IReadOnlyList<string> Folders)
{
    /// <summary>Every path that was printed.</summary>
    public IReadOnlyList<string> Paths { get; } = [.. Files.Select(f => f.Path), .. Links.Select(l => l.Path), .. Folders];
}

/// <summary>One file that a listing printed. Times as the file system has them.</summary>
public sealed record WslcFile(long Inode, long Links, long Bytes, DateTimeOffset Read, DateTimeOffset Written, DateTimeOffset Changed, string Path)
{
    /// <summary>The newest sign that somebody used it.</summary>
    public DateTimeOffset Newest => new[] { Read, Written, Changed }.Max();
}
