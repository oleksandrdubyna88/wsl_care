using System.Text.Json;
using System.Text.Json.Serialization;

using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;
using WslCare.Core.Json;

namespace WslCare.Core.WslContainers;

/// <summary>A container that the last look saw, or that Docker's events still named then, also when it was gone.</summary>
/// <param name="Image">The id of its image; empty when only a name of it was known that is no longer there.</param>
/// <param name="CreatedAt">When it was created; <c>null</c> when nobody saw that.</param>
/// <param name="StartedAt">When it was last seen to start; <c>null</c> when nobody saw that. What ran before is among
/// <see cref="WslcState.Runs"/>.</param>
/// <param name="LastUse">When it was last in use, at the latest.</param>
/// <param name="LastSign">The last use that was really seen: a look that found it, or an event.</param>
/// <param name="Mounts">Its volumes that have a name.</param>
public sealed record SeenContainer(
    string Id, string Image, DateTimeOffset? CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset LastUse, DateTimeOffset LastSign, bool Gone, IReadOnlyList<WslcMount> Mounts)
{
    /// <summary>Its last run, for each of its volumes.</summary>
    public IEnumerable<WslcRun> Runs() => Mounts.Select(m => new WslcRun(m.Volume, m.ReadOnly, StartedAt ?? CreatedAt ?? DateTimeOffset.UnixEpoch, LastUse, LastSign)).Distinct();

    /// <summary>Where it had its volumes.</summary>
    public IEnumerable<WslcPlace> Places() => Mounts.Where(m => m.Destination.Length > 0).Select(m => new WslcPlace(m.Volume, m.Destination, LastUse));
}

/// <summary>A time in which containers had a volume: one run that is over, or some that began within a day.</summary>
/// <param name="Sign">The last use of it that was really seen.</param>
/// <remarks>A program that maps a file moves its read date once, at the mapping (measured on ext4 <c>relatime</c>, 2027-01-02): what it reads
/// through the map later leaves no date. So a file that was read after <paramref name="Made"/> counts as used until <paramref name="Until"/>.</remarks>
public sealed record WslcRun(string Volume, bool ReadOnly, DateTimeOffset Made, DateTimeOffset Until, DateTimeOffset Sign) : IWslcStretch
{
    public static string KeyOf(WslcRun run) => $"{run.Volume}\0{run.ReadOnly}";

    public static WslcRun Join(WslcRun a, WslcRun b) => a with { Until = WslcState.Later(a.Until, b.Until), Sign = WslcState.Later(a.Sign, b.Sign) };
}

/// <summary>A use of an image, or of WSL containers at all, that no seen container explains; or some that began within a day. It stays known
/// when the image or a later use takes its date away.</summary>
/// <param name="Of">The folder of the image's top layer, or <see cref="WslcState.AnyContainer"/>.</param>
/// <param name="Name">What a person knows the image by; empty when that is not known.</param>
/// <param name="Made">The earliest time at which it can have begun.</param>
/// <param name="Until">The look that noticed it: until then it can have lasted.</param>
/// <param name="Last">The <paramref name="Made"/> of the newest one.</param>
public sealed record WslcUnseenUse(string Of, string Name, DateTimeOffset Made, DateTimeOffset Until, DateTimeOffset Last) : IWslcStretch
{
    public static WslcUnseenUse Join(WslcUnseenUse a, WslcUnseenUse b) => b with { Made = a.Made, Until = WslcState.Later(a.Until, b.Until), Last = WslcState.Later(a.Last, b.Last) };
}

/// <summary>The last use of an image by a container that is gone.</summary>
public sealed record WslcImageUse(string Image, DateTimeOffset LastUse);

/// <summary>The read date of a layer that a look has accounted for, by a container that it saw or by an unseen use.</summary>
public sealed record WslcLayerDate(string Layer, DateTimeOffset Read);

/// <summary>A folder at which a container that is gone had a volume.</summary>
public sealed record WslcPlace(string Volume, string Destination, DateTimeOffset LastUse);

/// <summary>A volume, or <see cref="WslcMount.Every"/>, of which a place had to be left out: no file of it may go until then.</summary>
public sealed record WslcHeldVolume(string Volume, DateTimeOffset Until);

/// <summary>The last time the timer may have started the session's virtual machine, and the run that did.</summary>
public sealed record WslcWake(DateTimeOffset At, string RunId);

/// <summary>When the timer first showed what an action, or A27 in one volume, would remove: for a week after it nothing is removed.</summary>
/// <param name="Asked">When the timer last asked for that action.</param>
public sealed record WslcFirstLook(string Of, DateTimeOffset At, DateTimeOffset Asked);

/// <summary>What the last look saw of the session's disk.</summary>
public sealed record WslcDiskSample(DateTimeOffset At, long Total, long Free, long ImageBytes, IReadOnlyList<WslcVolumeSize> Largest);

/// <summary>What one look saw of the use of containers and images.</summary>
/// <param name="ContainersChanged">When a container was last made or removed, read BEFORE the rest: what comes in between is then a change for the
/// next look.</param>
public sealed record WslcSight(
    IReadOnlyList<WslcContainer> Containers,
    IReadOnlyList<WslcEventContainer> Events,
    IReadOnlyList<WslcImage> Images,
    IReadOnlyDictionary<string, LayerUse> Layers,
    DateTimeOffset ContainersChanged);

/// <summary><c>wsl-containers.json</c>: what the looks at WSL containers leave for the next one (<see cref="WslcMemory"/>). Docker keeps no
/// last use of a container that is gone, and nothing keeps a read through a read-only mount.</summary>
/// <param name="Engine">Docker's id of the disk that this is about; empty before the first look.</param>
/// <param name="LookedAt">The last whole look.</param>
/// <param name="ContainersChanged">When a container was last made or removed, as that look saw it or A25 left it.</param>
/// <param name="Containers">Those that Docker can still tell of.</param>
/// <param name="Runs">What containers used before that, by volume.</param>
/// <param name="ImageUses">The same by image, for the images that are there.</param>
/// <param name="Accounted">The read dates of layers that are no news.</param>
/// <param name="Places">Where containers that are gone had the volumes: those below which a file can be protected for ever, the others as long
/// as runs.</param>
/// <param name="Held">The volumes that had too many of them.</param>
/// <param name="ForgottenUntil">Before this date something may be missing here: the first look, or the newest use among the entries that were
/// left out. Those are older than every age in the settings, so it holds nothing back until somebody sets a longer one.</param>
public sealed record WslcState(
    int SchemaVersion,
    string Engine,
    WslcWake? Wake,
    IReadOnlyList<WslcFirstLook> FirstLooks,
    DateTimeOffset? LookedAt,
    DateTimeOffset? ContainersChanged,
    IReadOnlyList<SeenContainer> Containers,
    IReadOnlyList<WslcRun> Runs,
    IReadOnlyList<WslcImageUse> ImageUses,
    IReadOnlyList<WslcLayerDate> Accounted,
    IReadOnlyList<WslcPlace> Places,
    IReadOnlyList<WslcHeldVolume> Held,
    IReadOnlyList<WslcUnseenUse> Unseen,
    DateTimeOffset? ForgottenUntil,
    WslcDiskSample? Disk)
{
    /// <summary>The name of an unseen use of which only the folder of the containers tells.</summary>
    public const string AnyContainer = "containers";

    /// <summary>A first week counts only while the timer goes on asking: after a longer pause (the switch or the timer was off) it starts
    /// again. Not configurable.</summary>
    public static readonly TimeSpan LongestPause = TimeSpan.FromDays(14);

    public static readonly WslcState Empty = new(Core.SchemaVersion.Current, string.Empty, null, [], null, null, [], [], [], [], [], [], [], null, null);

    /// <summary>This state when it is about the disk <paramref name="engine"/>; otherwise nothing is known of that disk before
    /// <paramref name="now"/>, and every first week starts again. Only the last start of the machine is kept.</summary>
    public WslcState For(string engine, DateTimeOffset now) => Engine == engine ? this : Empty with { Engine = engine, Wake = Wake, ForgottenUntil = now };

    /// <summary>The state after one whole look at <paramref name="now"/>. Pure.</summary>
    /// <param name="sight">What the look saw.</param>
    /// <param name="now">Its time.</param>
    /// <param name="keep">The longest age that the settings ask for: what ended before it is left out.</param>
    public WslcState Observe(WslcSight sight, DateTimeOffset now, TimeSpan keep) => WslcMemory.Next(this, sight, now, keep);

    /// <summary>Every run of a container with <paramref name="volume"/>.</summary>
    public IEnumerable<WslcRun> RunsOf(string volume) => Runs.Concat(Containers.SelectMany(c => c.Runs())).Where(r => r.Volume == volume || r.Volume == WslcMount.Every);

    /// <summary>The state after A25 removed the containers <paramref name="ids"/>: they were judged right before, so their last use is known and
    /// their removal is none.</summary>
    /// <param name="ids">The ids.</param>
    /// <param name="changed">When the folder of the containers changed last, read after the removals.</param>
    public WslcState Removed(IReadOnlySet<string> ids, DateTimeOffset changed) =>
        this with { Containers = [.. Containers.Select(c => ids.Contains(c.Id) ? c with { Gone = true } : c)], ContainersChanged = changed };

    public static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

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

    /// <summary>Whether everything that a reader needs is there: the file is the product's own, but a cut or changed one must not read as
    /// "nothing was seen".</summary>
    [JsonIgnore]
    public bool IsWhole =>
        Engine is not null && FirstLooks is not null && Containers is not null && Runs is not null && ImageUses is not null && Accounted is not null && Places is not null && Held is not null && Unseen is not null
        && FirstLooks.All(f => f is { Of: not null }) && Unseen.All(u => u is { Of: not null, Name: not null }) && Runs.All(r => r is { Volume: not null })
        && ImageUses.All(i => i is { Image: not null }) && Accounted.All(l => l is { Layer: not null }) && Places.All(p => p is { Volume: not null, Destination: not null }) && Held.All(h => h is { Volume: not null })
        && Containers.All(c => c is { Id: not null, Image: not null, Mounts: not null } && c.Mounts.All(m => m is { Volume: not null, Destination: not null }))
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

    /// <summary>Empty when it was written, otherwise why not. A file that is too large to be read again would count as damaged, so the entries are
    /// joined until they fit.</summary>
    public string Write(WslcState state)
    {
        try
        {
            files.CreateDirectory(paths.StateDirectory);
            return Fitting(state) is not { } bytes ? $"{File} would be larger than {RootFileCaps.State} bytes"
                : files.WriteFileAtomically(File, bytes, new DeletionScope(paths.StateDirectory, Action)) is DeletionVerdict.Refused refused ? $"{File} could not be written: {refused.Reason}"
                : string.Empty;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return $"{File} could not be written: {e.Message}";
        }
    }

    private static byte[]? Fitting(WslcState state)
    {
        for (var most = WslcMemory.MaxEntries; most > 0; most /= 2)
        {
            if (JsonSerializer.SerializeToUtf8Bytes(WslcMemory.Thinned(state, most), WslCareJsonContext.Default.WslcState) is var bytes && bytes.Length <= RootFileCaps.State)
            {
                return bytes;
            }
        }

        return null;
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
