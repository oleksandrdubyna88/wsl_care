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
/// <param name="Starts">The starts that were seen, each after the other.</param>
/// <param name="LastUse">When it was last in use. For one that is gone: the first look that missed it, because until then it could have been
/// started again.</param>
/// <param name="LastSign">The last use that was really seen: a look that found it, or an event.</param>
public sealed record SeenContainer(
    string Id, string Image, DateTimeOffset? CreatedAt, IReadOnlyList<DateTimeOffset> Starts, DateTimeOffset LastUse, DateTimeOffset LastSign, bool Gone, IReadOnlyList<WslcMount> Mounts)
{
    /// <summary>
    /// Until when it may have held a file open that was last read at <paramref name="read"/>; <c>null</c> when it cannot have. A program that
    /// maps a file moves its read date once, at the mapping (measured on ext4 <c>relatime</c>, 2027-01-02): what it reads through the map
    /// later leaves no date. <c>relatime</c> may keep even that date a day old. What ran at the read had ended by the next start.
    /// </summary>
    public DateTimeOffset? HeldUntil(DateTimeOffset read) =>
        CreatedAt is { } created && read < created - WslcRules.ReadTimeError ? null
        : Starts.Where(s => read < s - WslcRules.ReadTimeError).Select(s => (DateTimeOffset?)s).Min() ?? LastUse;

    /// <summary>The most starts that are kept, the newest: a read before all of them counts as held until the oldest of them.</summary>
    public const int MaxStarts = 64;
}

/// <summary>A use of an image, or of WSL containers at all, that no seen container explains. It stays known when the image or a later use
/// takes its date away.</summary>
/// <param name="Of">The folder of the image's top layer, or <see cref="WslcState.AnyContainer"/>.</param>
/// <param name="Name">What a person knows the image by; empty when that is not known.</param>
/// <param name="Made">The earliest time at which it can have begun.</param>
/// <param name="Until">The look that noticed it: until then it can have lasted.</param>
public sealed record WslcUnseenUse(string Of, string Name, DateTimeOffset Made, DateTimeOffset Until);

/// <summary>The last time the timer may have started the session's virtual machine, and the run that did.</summary>
public sealed record WslcWake(DateTimeOffset At, string RunId);

/// <summary>When the timer first showed what an action, or A27 in one volume, would remove: for a week after it nothing is removed.</summary>
/// <param name="Asked">When the timer last asked for that action.</param>
public sealed record WslcFirstLook(string Of, DateTimeOffset At, DateTimeOffset Asked);

/// <summary>What the last look saw of the session's disk.</summary>
public sealed record WslcDiskSample(DateTimeOffset At, long Total, long Free, long ImageBytes, IReadOnlyList<WslcVolumeSize> Largest);

/// <summary>What one look saw of the use of containers and images.</summary>
/// <param name="ContainersChanged">When a container was last made or removed.</param>
public sealed record WslcSight(
    IReadOnlyList<WslcContainer> Containers,
    IReadOnlyList<WslcEventContainer> Events,
    IReadOnlyList<WslcImage> Images,
    IReadOnlyDictionary<string, LayerUse> Layers,
    DateTimeOffset ContainersChanged);

/// <summary><c>wsl-containers.json</c>: what the looks at WSL containers leave for the next one. Docker keeps no last use of a container that
/// is gone, and nothing keeps a read through a read-only mount.</summary>
/// <param name="Engine">Docker's id of the disk that this is about; empty before the first look.</param>
/// <param name="LookedAt">The last whole look.</param>
/// <param name="ContainersChanged">When a container was last made or removed, as that look saw it or A25 left it.</param>
/// <param name="ForgottenUntil">Before this date something may be missing here: the first look, or the newest last use among the entries that
/// had to be left out for the cap.</param>
public sealed record WslcState(
    int SchemaVersion,
    string Engine,
    WslcWake? Wake,
    IReadOnlyList<WslcFirstLook> FirstLooks,
    DateTimeOffset? LookedAt,
    DateTimeOffset? ContainersChanged,
    IReadOnlyList<SeenContainer> Containers,
    IReadOnlyList<WslcUnseenUse> Unseen,
    DateTimeOffset? ForgottenUntil,
    WslcDiskSample? Disk)
{
    /// <summary>The most containers, and the most unseen uses, that are kept; not configurable.</summary>
    public const int MaxContainers = 512;

    /// <summary>The name of an unseen use of which only the folder of the containers tells.</summary>
    public const string AnyContainer = "containers";

    /// <summary>A first week counts only while the timer goes on asking: after a longer pause (the switch or the timer was off) it starts
    /// again. Not configurable.</summary>
    public static readonly TimeSpan LongestPause = TimeSpan.FromDays(14);

    /// <summary>A container explains the read of a layer when it was made in the same minute.</summary>
    private static readonly TimeSpan SameTime = TimeSpan.FromMinutes(1);

    public static readonly WslcState Empty = new(Core.SchemaVersion.Current, string.Empty, null, [], null, null, [], [], null, null);

    /// <summary>This state when it is about the disk <paramref name="engine"/>; otherwise nothing is known of that disk before
    /// <paramref name="now"/>, and every first week starts again. Only the last start of the machine is kept.</summary>
    public WslcState For(string engine, DateTimeOffset now) => Engine == engine ? this : Empty with { Engine = engine, Wake = Wake, ForgottenUntil = now };

    /// <summary>The state after one whole look at <paramref name="now"/>. Pure.</summary>
    public WslcState Observe(WslcSight sight, DateTimeOffset now)
    {
        var (live, images) = (sight.Containers, sight.Images);
        var seen = Containers.GroupBy(c => c.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var past = sight.Events.Where(e => live.All(l => l.Id != e.Id)).ToDictionary(e => e.Id, StringComparer.Ordinal);
        foreach (var gone in seen.Values.Where(c => !c.Gone && !past.ContainsKey(c.Id) && live.All(l => l.Id != c.Id)).ToList())
        {
            seen[gone.Id] = gone with { Gone = true, LastUse = now };
        }

        foreach (var container in live)
        {
            var before = seen.GetValueOrDefault(container.Id);
            var sign = container.Stopped ? container.LastChange : now;
            // After a machine that stopped hard Docker may not know when a container ended: one that the last look saw at work, and that says it
            // ended before that look, ended at any time until now.
            var use = before is null || before.LastUse <= sign ? sign : before.LastSign == LookedAt ? now : before.LastUse;
            seen[container.Id] = new SeenContainer(container.Id, container.Image, container.Created, AllStarts(before, container.Started), use, sign, false, AllMounts(before, container.Mounts));
        }

        // The events of a container that is gone end with its removal, so its last one is its last use. What is known to be gone stays as it is.
        foreach (var last in past.Values.Where(e => seen.GetValueOrDefault(e.Id) is not { Gone: true }))
        {
            var before = seen.GetValueOrDefault(last.Id);
            seen[last.Id] = new SeenContainer(
                last.Id,
                before is { Image.Length: > 0 } ? before.Image : IdOf(last.ImageName, images),
                before?.CreatedAt ?? last.Created,
                before?.Starts ?? [],
                last.LastSeen,
                last.LastSeen,
                true,
                AllMounts(before, last.Mounts));
        }

        var newest = seen.Values.OrderByDescending(c => c.LastUse).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
        var unseen = Unexplained(sight, seen.Values, now).Concat(Unseen)
            .GroupBy(u => (u.Of, u.Made)).Select(Joined).OrderByDescending(u => u.Until).ThenBy(u => u.Of, StringComparer.Ordinal).ThenBy(u => u.Made).ToList();
        var dropped = newest.Skip(MaxContainers).Select(c => c.LastUse).Concat(unseen.Skip(MaxContainers).Select(u => u.Until)).Select(at => (DateTimeOffset?)at);
        return this with
        {
            LookedAt = now,
            ContainersChanged = sight.ContainersChanged,
            Containers = [.. newest.Take(MaxContainers)],
            Unseen = [.. unseen.Take(MaxContainers)],
            ForgottenUntil = dropped.Append(ForgottenUntil).Max(),
        };
    }

    /// <summary>The state after A25 removed the containers <paramref name="ids"/>: they were judged right before, so their last use is known and
    /// their removal is none.</summary>
    /// <param name="ids">The ids.</param>
    /// <param name="changed">When the folder of the containers changed last, read after the removals.</param>
    public WslcState Removed(IReadOnlySet<string> ids, DateTimeOffset changed) =>
        this with { Containers = [.. Containers.Select(c => ids.Contains(c.Id) ? c with { Gone = true } : c)], ContainersChanged = changed };

    /// <summary>One use in the words of two looks: it ended before the one that first noticed it.</summary>
    private static WslcUnseenUse Joined(IEnumerable<WslcUnseenUse> same) => same.MinBy(u => u.Until)!;

    /// <summary>The uses that nobody saw: of images, by the date of their layer, and by any container, by the folder of the containers.</summary>
    /// <remarks>
    /// The folder keeps ONE date, so a container that was seen to come or to go says nothing about another one before it. Only Docker's events
    /// tell of all, and only when they reach back to the last look: Docker forgets them with each stop of the machine and after the last 256.
    /// </remarks>
    private IEnumerable<WslcUnseenUse> Unexplained(WslcSight sight, IReadOnlyCollection<SeenContainer> seen, DateTimeOffset now)
    {
        foreach (var image in sight.Images)
        {
            // An image without a date tells nothing of itself; a container made from it changes the folder.
            if (!sight.Layers.TryGetValue(image.Layer, out var use))
            {
                continue;
            }

            // A download writes the file "link" and does not read it.
            var same = sight.Images.Where(i => i.Layer == image.Layer).Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
            if (use.Read > use.Written && !seen.Any(c => same.Contains(c.Image) && MadeAt(c, use.Read)))
            {
                yield return new WslcUnseenUse(image.Layer, image.Shown, use.Read, now);
            }
        }

        // The last look saw every container that was there, so another one was made after it.
        if (LookedAt is { } last && sight.ContainersChanged != ContainersChanged && !sight.Events.Any(e => (e.Created ?? e.LastSeen) <= last))
        {
            yield return new WslcUnseenUse(AnyContainer, string.Empty, last, now);
        }
    }

    private static bool MadeAt(SeenContainer container, DateTimeOffset at) => container.CreatedAt is { } made && (made - at).Duration() <= SameTime;

    /// <summary>The first look of <paramref name="name"/>, or <paramref name="now"/> when this is it or the timer paused since.</summary>
    public DateTimeOffset FirstLook(string name, DateTimeOffset now) => FirstLooks.FirstOrDefault(f => f.Of == name) is { } first && Counts(first, now) ? first.At : now;

    /// <summary>The first looks after a look that showed what would go in <paramref name="shown"/>. Those of names that begin with
    /// <paramref name="prefix"/> and are not in <paramref name="listed"/> are dropped, so a volume that leaves the list and comes back starts
    /// again. A name that has nothing to show starts no week.</summary>
    public WslcState WithFirstLooks(IReadOnlyList<string> shown, IReadOnlyList<string> listed, string prefix, DateTimeOffset now) => this with
    {
        FirstLooks =
        [
            .. FirstLooks.Where(f => !f.Of.StartsWith(prefix, StringComparison.Ordinal)),
            .. listed.Where(n => shown.Contains(n, StringComparer.Ordinal) || FirstLooks.Any(f => f.Of == n && Counts(f, now))).Select(n => new WslcFirstLook(n, FirstLook(n, now), now)),
        ],
    };

    /// <summary>The timer asked for the names that begin with <paramref name="prefix"/>, and could not look.</summary>
    public WslcState Asked(string prefix, DateTimeOffset now) =>
        this with { FirstLooks = [.. FirstLooks.Select(f => f.Of.StartsWith(prefix, StringComparison.Ordinal) && Counts(f, now) ? f with { Asked = now } : f)] };

    /// <summary>The state without the first looks of the names that begin with one of <paramref name="prefixes"/>.</summary>
    public WslcState WithoutFirstLooks(IReadOnlyList<string> prefixes) =>
        this with { FirstLooks = [.. FirstLooks.Where(f => !prefixes.Any(p => f.Of.StartsWith(p, StringComparison.Ordinal)))] };

    private static bool Counts(WslcFirstLook first, DateTimeOffset now) => first.At <= now && now - first.Asked <= LongestPause;

    private static IReadOnlyList<DateTimeOffset> AllStarts(SeenContainer? before, DateTimeOffset? started) =>
        [.. (before?.Starts ?? []).Concat(started is { } at ? [at] : []).Distinct().Order().TakeLast(SeenContainer.MaxStarts)];

    private static IReadOnlyList<WslcMount> AllMounts(SeenContainer? before, IReadOnlyList<WslcMount> mounts) =>
        [.. (before?.Mounts ?? []).Concat(mounts).Distinct()];

    /// <summary>The id of the image that <paramref name="name"/> means now; empty when none does.</summary>
    private static string IdOf(string name, IReadOnlyList<WslcImage> images) =>
        images.FirstOrDefault(i => i.Id == name || i.Names.Contains(name, StringComparer.Ordinal) || i.Names.Contains(name + ":latest", StringComparer.Ordinal) || i.Digests.Contains(name, StringComparer.Ordinal))?.Id ?? string.Empty;

    /// <summary>Whether everything that a reader needs is there: the file is the product's own, but a cut or changed one must not read as
    /// "nothing was seen".</summary>
    [JsonIgnore]
    public bool IsWhole =>
        Engine is not null && FirstLooks is not null && Containers is not null && Unseen is not null && Unseen.All(u => u is { Of: not null, Name: not null }) && FirstLooks.All(f => f is { Of: not null }) && Containers.All(c => c is { Id: not null, Image: not null, Mounts: not null, Starts: not null } && c.Mounts.All(m => m is { Volume: not null, Destination: not null }))
        && Disk is null or { Largest: not null };
}

/// <summary>The state and why it could not be read, when it could not.</summary>
public sealed record WslcStateLoad(WslcState State, string Problem)
{
    /// <summary>The state at <paramref name="now"/>. What a file that is not there or cannot be read held is not known, and "nothing was seen"
    /// would be the wrong answer: it says so itself, also when it is written again.</summary>
    public WslcState Known(DateTimeOffset now) => Problem.Length == 0 ? State : State with { ForgottenUntil = now };
}

/// <summary>Reads and writes <c>{state}/wsl-containers.json</c>. Only a recorded run writes it, never a preview.</summary>
public sealed class WslcStateStore(IHostPaths paths, IFileSystem files)
{
    public const string FileName = "wsl-containers.json";

    private const string Action = "wsl-containers";

    public string File => paths.Rules.Join(paths.StateDirectory, FileName);

    public WslcStateLoad Read() => files.ReadFile(File, RootFileCaps.State) switch
    {
        FileReadResult.Content content => Parse(content.Bytes),
        FileReadResult.Missing => new WslcStateLoad(WslcState.Empty, $"{File} is not there yet"),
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
