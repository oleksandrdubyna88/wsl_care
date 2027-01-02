using System.Text.Json;
using System.Text.Json.Serialization;

using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;
using WslCare.Core.Json;

namespace WslCare.Core.WslContainers;

/// <summary>A container that some look saw, or that Docker's events named, also after it is gone.</summary>
/// <param name="Image">The id of its image; empty when only a name of it was known that is no longer there.</param>
/// <param name="CreatedAt">When it was created; <c>null</c> when nobody saw that.</param>
/// <param name="LastUse">When it was last in use. For one that is gone: the first look that missed it, because until then it could have been
/// started again.</param>
/// <param name="LastSign">The last use that was really seen: a look that found it, or an event.</param>
public sealed record SeenContainer(string Id, string Image, DateTimeOffset? CreatedAt, DateTimeOffset LastUse, DateTimeOffset LastSign, bool Gone, IReadOnlyList<WslcMount> Mounts);

/// <summary>The last time the timer may have started the session's virtual machine, and the run that did.</summary>
public sealed record WslcWake(DateTimeOffset At, string RunId);

/// <summary>When the timer's first look of an action, or at one volume, was: for a week after it nothing is removed.</summary>
public sealed record WslcFirstLook(string Of, DateTimeOffset At);

/// <summary>What the last look saw of the session's disk.</summary>
public sealed record WslcDiskSample(DateTimeOffset At, long Total, long Free, long ImageBytes, IReadOnlyList<WslcVolumeSize> Largest);

/// <summary><c>wsl-containers.json</c>: what the looks at WSL containers leave for the next one. Docker keeps no last use of a container that
/// is gone, and nothing keeps a read through a read-only mount.</summary>
/// <param name="ForgottenUntil">The newest last use among the entries that had to be left out for the cap: before this date something may be
/// missing here.</param>
public sealed record WslcState(
    int SchemaVersion,
    WslcWake? Wake,
    IReadOnlyList<WslcFirstLook> FirstLooks,
    IReadOnlyList<SeenContainer> Containers,
    DateTimeOffset? ForgottenUntil,
    WslcDiskSample? Disk)
{
    /// <summary>The most containers that are kept; not configurable.</summary>
    public const int MaxContainers = 512;

    public static readonly WslcState Empty = new(Core.SchemaVersion.Current, null, [], [], null, null);

    /// <summary>The state after one whole look at the containers and the events, at <paramref name="now"/>. Pure.</summary>
    public WslcState Observe(IReadOnlyList<WslcContainer> live, IReadOnlyList<WslcEventContainer> events, IReadOnlyList<WslcImage> images, DateTimeOffset now)
    {
        var seen = Containers.GroupBy(c => c.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var past = events.Where(e => live.All(l => l.Id != e.Id)).ToDictionary(e => e.Id, StringComparer.Ordinal);
        foreach (var gone in seen.Values.Where(c => !c.Gone && !past.ContainsKey(c.Id) && live.All(l => l.Id != c.Id)).ToList())
        {
            seen[gone.Id] = gone with { Gone = true, LastUse = now };
        }

        foreach (var container in live)
        {
            var before = seen.GetValueOrDefault(container.Id);
            var last = container.Stopped ? container.LastChange : now;
            seen[container.Id] = new SeenContainer(container.Id, container.Image, container.Created, last, last, false, AllMounts(before, container.Mounts));
        }

        // The events of a container that is gone end with its removal, so its last one is its last use.
        foreach (var last in past.Values)
        {
            var before = seen.GetValueOrDefault(last.Id);
            seen[last.Id] = new SeenContainer(
                last.Id,
                before is { Image.Length: > 0 } ? before.Image : IdOf(last.ImageName, images),
                before?.CreatedAt ?? last.Created,
                before is { Gone: true } && before.LastUse > last.LastSeen ? before.LastUse : last.LastSeen,
                last.LastSeen,
                true,
                AllMounts(before, last.Mounts));
        }

        var newest = seen.Values.OrderByDescending(c => c.LastUse).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
        return this with
        {
            Containers = [.. newest.Take(MaxContainers)],
            ForgottenUntil = newest.Count > MaxContainers ? Later(ForgottenUntil, newest[MaxContainers].LastUse) : ForgottenUntil,
        };
    }

    /// <summary>The first look of <paramref name="name"/>, or <paramref name="now"/> when this is it.</summary>
    public DateTimeOffset FirstLook(string name, DateTimeOffset now) => FirstLooks.FirstOrDefault(f => f.Of == name)?.At is { } at && at <= now ? at : now;

    /// <summary>The first looks of <paramref name="names"/> written down; those of names that begin with <paramref name="prefix"/> and are not
    /// among them are dropped, so a volume that leaves the list and comes back starts again.</summary>
    public WslcState WithFirstLooks(IReadOnlyList<string> names, string prefix, DateTimeOffset now) => this with
    {
        FirstLooks = [.. FirstLooks.Where(f => !f.Of.StartsWith(prefix, StringComparison.Ordinal)), .. names.Select(n => new WslcFirstLook(n, FirstLook(n, now)))],
    };

    private static IReadOnlyList<WslcMount> AllMounts(SeenContainer? before, IReadOnlyList<WslcMount> mounts) =>
        [.. (before?.Mounts ?? []).Concat(mounts).Distinct()];

    /// <summary>The id of the image that <paramref name="name"/> means now; empty when none does.</summary>
    private static string IdOf(string name, IReadOnlyList<WslcImage> images) =>
        images.FirstOrDefault(i => i.Id == name || i.Names.Contains(name, StringComparer.Ordinal) || i.Names.Contains(name + ":latest", StringComparer.Ordinal) || i.Digests.Contains(name, StringComparer.Ordinal))?.Id ?? string.Empty;

    private static DateTimeOffset Later(DateTimeOffset? a, DateTimeOffset b) => a is { } at && at > b ? at : b;

    /// <summary>Whether everything that a reader needs is there: the file is the product's own, but a cut or changed one must not read as
    /// "nothing was seen".</summary>
    [JsonIgnore]
    public bool IsWhole =>
        FirstLooks is not null && Containers is not null && FirstLooks.All(f => f is { Of: not null }) && Containers.All(c => c is { Id: not null, Image: not null, Mounts: not null } && c.Mounts.All(m => m is { Volume: not null, Destination: not null }))
        && Disk is null or { Largest: not null };
}

/// <summary>The state and why it could not be read, when it could not.</summary>
public sealed record WslcStateLoad(WslcState State, string Problem);

/// <summary>Reads and writes <c>{state}/wsl-containers.json</c>. Only a recorded run writes it, never a preview.</summary>
public sealed class WslcStateStore(IHostPaths paths, IFileSystem files)
{
    public const string FileName = "wsl-containers.json";

    private const string Action = "wsl-containers";

    public string File => paths.Rules.Join(paths.StateDirectory, FileName);

    public WslcStateLoad Read() => files.ReadFile(File, RootFileCaps.State) switch
    {
        FileReadResult.Content content => Parse(content.Bytes),
        FileReadResult.Missing => new WslcStateLoad(WslcState.Empty, string.Empty),
        FileReadResult.Unreadable u => new WslcStateLoad(WslcState.Empty, $"{File} could not be read: {u.Reason}"),
        _ => throw new System.Diagnostics.UnreachableException("FileReadResult is a closed set"),
    };

    /// <summary>Empty when it was written, otherwise why not.</summary>
    public string Write(WslcState state)
    {
        try
        {
            files.CreateDirectory(paths.StateDirectory);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(state, WslCareJsonContext.Default.WslcState);
            return files.WriteFileAtomically(File, bytes, new DeletionScope(paths.StateDirectory, Action)) is DeletionVerdict.Refused refused ? $"{File} could not be written: {refused.Reason}" : string.Empty;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return $"{File} could not be written: {e.Message}";
        }
    }

    private WslcStateLoad Parse(byte[] bytes)
    {
        try
        {
            return JsonSerializer.Deserialize(bytes, WslCareJsonContext.Default.WslcState) is { IsWhole: true } state
                ? new WslcStateLoad(state, string.Empty)
                : new WslcStateLoad(WslcState.Empty, $"{File} is not whole");
        }
        catch (JsonException e)
        {
            return new WslcStateLoad(WslcState.Empty, $"{File} is not the state of WSL containers: {e.Message}");
        }
    }
}
