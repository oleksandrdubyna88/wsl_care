using System.Text.Json.Serialization;

namespace WslCare.Core.Actions.WslContainers;

/// <summary>A volume that a person chooses files from.</summary>
/// <param name="Reads"><c>known</c>, <c>unknown</c> or <c>seenReadOnly</c>: whether a read could have left no date.</param>
/// <param name="ReadsAt">The date behind it; absent when none is known.</param>
/// <param name="Images">The images that were used unseen.</param>
/// <param name="Warning">What the person must read before choosing; empty when reads are known and no database is in it.</param>
public sealed record ListedVolume(string Name, string Reads, DateTimeOffset? ReadsAt, IReadOnlyList<string> Images, string Warning);

/// <summary>A file that may go.</summary>
/// <param name="Key">What <c>--only</c> takes: the file as it is now, with what is known about the reads of its volume.</param>
/// <param name="LastRecordedRead">The date the disk has for its last read.</param>
public sealed record ListedFile(string Key, string Volume, string Path, long Bytes, DateTimeOffset LastRecordedRead)
{
    /// <summary>Held in memory between the preview and the run of one engine call.</summary>
    [JsonIgnore]
    public long Inode { get; init; }
}

/// <summary>The files of an <c>act A27 --preview</c>, the largest first, at most <see cref="ShownList.MaxNames"/>.</summary>
/// <param name="Truncated">Whether there are more.</param>
public sealed record VolumeFileList(IReadOnlyList<ListedVolume> Volumes, IReadOnlyList<ListedFile> Files, bool Truncated);
