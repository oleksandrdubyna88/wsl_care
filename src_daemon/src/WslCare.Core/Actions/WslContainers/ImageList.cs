using System.Text.Json.Serialization;

namespace WslCare.Core.Actions.WslContainers;

/// <summary>An image that may go.</summary>
/// <param name="Key">What <c>--only</c> takes: the image, its name and its last known use as they are now, and whether later uses are known.</param>
/// <param name="LastKnownUse">The newest use that is known.</param>
/// <param name="Watched">Whether a later use would be known. <c>false</c>: the image may have been used after <paramref name="LastKnownUse"/>.</param>
public sealed record ListedImage(string Key, string Name, long Bytes, DateTimeOffset LastKnownUse, bool Watched)
{
    /// <summary>Held in memory between the preview and the run of one engine call.</summary>
    [JsonIgnore]
    public string Id { get; init; } = string.Empty;
}

/// <summary>The images of an <c>act A26 --preview</c>, the largest first, at most <see cref="ShownList.MaxNames"/>.</summary>
/// <param name="Warning">What the person must read before choosing; empty when the uses of all are known.</param>
/// <param name="Truncated">Whether there are more.</param>
public sealed record ImageList(string Warning, IReadOnlyList<ListedImage> Images, bool Truncated);
