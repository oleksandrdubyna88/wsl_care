using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using WslCare.Core.Files;
using WslCare.Core.Processes.Policy;

namespace WslCare.Core.WslContainers;

/// <summary>What a rule says about one object: why it stays (empty when it may go), and the newest sign that it was used.</summary>
public sealed record WslcJudgement(string Kept, DateTimeOffset LastUse)
{
    public bool Goes => Kept.Length == 0;
}

/// <summary>What is known about reads that leave no date in a volume: those through a read-only mount.</summary>
public enum ReadsKnown
{
    /// <summary>Every container that could have read it was seen, and none had it read-only.</summary>
    Yes,

    /// <summary>Something nobody saw was made from an image in that time, and any image can mount any volume.</summary>
    No,

    /// <summary>A container was seen that had it read-only in that time.</summary>
    SeenReadOnly,
}

/// <param name="Mark">All that the answer rests on, in one text: it changes when something new is seen.</param>
public sealed record VolumeReads(ReadsKnown Known, string Mark)
{
    /// <summary>The last use of a container with the read-only mount.</summary>
    public DateTimeOffset? OpenedReadOnly { get; init; }

    /// <summary>The images that were used unseen, by what a person knows them by, and when the newest of them was.</summary>
    public IReadOnlyList<string> Images { get; init; } = [];

    public DateTimeOffset? ImagesUsed { get; init; }

    /// <summary>After this date a container came or went that nobody saw; <c>null</c> when a used image tells of a later one.</summary>
    public DateTimeOffset? RanAfter { get; init; }

    /// <summary>Nothing is known of the time before this date; <c>null</c> when that is long enough ago.</summary>
    public DateTimeOffset? UnknownBefore { get; init; }

    /// <summary>The person says that no container mounts the volume read-only, so what ran unseen does not hold the whole of it back.</summary>
    public bool Writable { get; init; }

    /// <summary>The uses of images leave no dates, so an unseen one can never be ruled out.</summary>
    public bool Blind { get; init; }

    /// <summary>The volume is never mounted read-only, but something unseen may have held one of its files open.</summary>
    public bool MayBeOpen { get; init; }

    /// <summary>Whether something that nobody saw ran.</summary>
    public bool Ran => ImagesUsed is not null || RanAfter is not null;

    /// <summary>The date behind the answer.</summary>
    public DateTimeOffset? Newest => Known switch { ReadsKnown.Yes => null, ReadsKnown.SeenReadOnly => OpenedReadOnly, _ => RanAfter ?? ImagesUsed ?? UnknownBefore };
}

/// <summary>
/// The rules of A25, A26 and A27, pure over one <see cref="WslcLook"/>. Each answers with the FIRST reason to keep an object; whatever is not
/// known keeps it.
/// </summary>
public static class WslcRules
{
    /// <summary>The label a person puts on what must stay, as for Docker.</summary>
    public const string KeepLabel = "wsl-care.keep";

    private const string ComposeLabel = "com.docker.compose.project";

    /// <summary><c>relatime</c> writes the time of a read at most once in a day.</summary>
    public static readonly TimeSpan ReadTimeError = TimeSpan.FromDays(1);

    /// <summary>A file system without a place for it prints the time 0.</summary>
    public static readonly DateTimeOffset NoTime = DateTimeOffset.UnixEpoch.AddDays(1);

    public static class Why
    {
        public const string Labelled = "has the label wsl-care.keep";
        public const string Running = "not stopped";
        public const string Compose = "belongs to a compose project";
        public const string Recent = "used not long ago";
        public const string InUse = "used by a container";
        public const string ManyNames = "has more than one name";
        public const string Local = "built here, so it may exist nowhere else";
        public const string NoLastUse = "its last use is not known";
        public const string LinkedTwice = "has a second name on the disk";
        public const string NoTimes = "its dates are not recorded";
        public const string KeptByPattern = "matches a pattern to keep";
        public const string AgentFolder = "in the folder of an AI agent";
        public const string Unnameable = "its name cannot be put in a command safely";
        public const string TooSmall = "smaller than the limit";
        public const string NotWatched = "not watched for long enough to know its last use";
        public const string NoReadDates = "the dates of reads are not recorded there";
        public const string MayBeOpen = "was open in a container, or may have been, until not long ago";
        public const string Database = "in the folder of a database, or below it";
        public const string Repository = "in a git repository";
        public const string ManyPlaces = "containers had it at too many places to remember all of them";
        public const string ManyLinks = "has too many names through links";
    }

    public static WslcJudgement Container(WslcContainer container, DateTimeOffset now, int unusedDays) => new(
        Keeps(container.Labels) ? Why.Labelled
        : !container.Stopped ? Why.Running
        : container.Labels.ContainsKey(ComposeLabel) ? Why.Compose
        : now - container.LastChange <= TimeSpan.FromDays(unusedDays) ? Why.Recent
        : string.Empty,
        container.LastChange);

    public static WslcJudgement Image(WslcImage image, WslcLook look, int unusedDays, bool removeLocal)
    {
        var use = look.Layers.GetValueOrDefault(image.Layer);
        var containers = look.State.Containers.Where(c => c.Image == image.Id).Select(c => c.LastUse).Concat(look.State.ImageUses.Where(u => u.Image == image.Id).Select(u => u.LastUse));
        var last = new[] { use?.Read, use?.Written, image.Tagged }.OfType<DateTimeOffset>().Concat(containers).DefaultIfEmpty(look.At).Max();
        // A container that nobody saw can have lasted until the look that noticed its beginning. It gave the image a date at its start, or that
        // was one of the day before.
        var unknown = look.State.Unseen.Where(u => u.Of == image.Layer || (u.Of == WslcState.AnyContainer && use?.Read >= u.Made - ReadTimeError)).Select(u => (DateTimeOffset?)u.Until).Append(look.State.ForgottenUntil).Max();
        bool Near(DateTimeOffset? at) => look.At - at <= TimeSpan.FromDays(unusedDays) + ReadTimeError;
        return new(
            Keeps(image.Labels) ? Why.Labelled
            : look.Containers.Any(c => c.Image == image.Id) ? Why.InUse
            : image.Names.Count > 1 || image.Names.Concat(image.Digests).Select(Repository).Distinct(StringComparer.Ordinal).Count() > 1 ? Why.ManyNames
            : image is { Names.Count: > 0, Digests.Count: 0 } && !removeLocal ? Why.Local
            : use is null || use.Read < NoTime ? Why.NoLastUse
            : !RecordsReads(look.Mounts, WslcCommands.LayersFolder) ? Why.NoReadDates
            : Near(last) ? Why.Recent
            : Near(unknown) ? Why.NotWatched
            : string.Empty,
            last);
    }

    /// <summary>Whether a person may choose an image that the timer keeps: everything else lets it go, only later uses of it are not known, and
    /// it has a place to be downloaded from again.</summary>
    public static bool AskPerson(WslcImage image, WslcJudgement judgement) => judgement.Kept == Why.NotWatched && image.Digests.Count > 0;

    /// <summary>What a person's yes to one image is bound to: the image as it was shown, its last known use, and whether later ones are known.</summary>
    public static string Key(WslcImage image, WslcJudgement judgement) =>
        Hash("image", image.Id, image.Shown, Text(judgement.LastUse.UtcTicks), judgement.Goes ? "watched" : "not watched");

    /// <summary>Why no file of <paramref name="volume"/> may go, for the timer and for a person; empty when files may.</summary>
    public static string Volume(WslcVolume volume, IReadOnlyList<MountEntry> mounts, IReadOnlyList<WslcContainer> containers, WslcState state) =>
        Keeps(volume.Labels) ? Why.Labelled
        : volume.Driver != "local" || volume.HasOptions ? "its files may be on another disk"
        : volume.Folder != WslcPlaces.FolderOf(volume.Name) ? "its files are in another place than usual"
        : !RecordsReads(mounts, volume.Folder) ? Why.NoReadDates
        : containers.Any(c => !c.Stopped && Has(c.Mounts, volume.Name)) ? "a running container uses it"
        : Destinations(state, volume.Name).Any(NeverList.IsProtectedPath) ? "a container has it as the folder of an AI agent"
        : state.Held.Any(h => h.Volume == volume.Name || h.Volume == WslcMount.Every) ? Why.ManyPlaces
        : string.Empty;

    /// <summary>Whether reads leave a date: <c>relatime</c> or <c>strictatime</c>, and not <c>noatime</c>, on the deepest mount of the folder.</summary>
    private static bool RecordsReads(IReadOnlyList<MountEntry> mounts, string folder) =>
        MountTable.Holding(mounts, folder) is { PerMount: var options }
        && !options.Contains("noatime", StringComparer.Ordinal) && !options.Contains("ro", StringComparer.Ordinal)
        && (options.Contains("relatime", StringComparer.Ordinal) || options.Contains("strictatime", StringComparer.Ordinal));

    /// <summary>What is known about reads of <paramref name="volume"/> through a read-only mount in the last <paramref name="unreadDays"/> days
    /// (and one). <paramref name="writable"/>: the person says that no container mounts it so.</summary>
    public static VolumeReads Reads(string volume, WslcLook look, int unreadDays, bool writable)
    {
        var since = look.At - TimeSpan.FromDays(unreadDays) - ReadTimeError;
        var readOnly = look.State.RunsOf(volume).Where(r => r.ReadOnly && r.Until >= since).ToList();
        var forgotten = look.State.ForgottenUntil is { } until && until >= since ? until : (DateTimeOffset?)null;
        var blind = !RecordsReads(look.Mounts, WslcCommands.LayersFolder);
        var unseen = look.State.Unseen.Where(u => u.Until >= since).ToList();
        var images = unseen.Where(u => u.Of != WslcState.AnyContainer).OrderByDescending(u => u.Last).ToList();
        var (used, ran) = (images.Select(u => (DateTimeOffset?)u.Last).FirstOrDefault(), unseen.Except(images).Select(u => (DateTimeOffset?)u.Last).Max());
        // Everything of it, whatever the answer is: a yes is bound to all that was known. No time of a look: that is another one each time.
        string[] mark =
        [
            .. readOnly.Count > 0 ? [Mark("read-only", readOnly.Max(r => r.Sign))] : Array.Empty<string>(),
            .. unseen.GroupBy(u => u.Of, StringComparer.Ordinal).Select(g => Mark(g.Key, g.Max(u => u.Last))).Order(StringComparer.Ordinal),
            .. forgotten is null ? Array.Empty<string>() : ["forgotten"],
            .. blind ? ["blind"] : Array.Empty<string>(),
        ];
        var known = readOnly.Count > 0 ? ReadsKnown.SeenReadOnly : forgotten is not null || (!writable && (unseen.Count > 0 || blind)) ? ReadsKnown.No : ReadsKnown.Yes;
        return new VolumeReads(known, string.Join(',', mark))
        {
            OpenedReadOnly = readOnly.Select(r => (DateTimeOffset?)r.Sign).Max(),
            Images = [.. images.Select(u => u.Name).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal)],
            ImagesUsed = used,
            RanAfter = used >= ran ? null : ran,
            UnknownBefore = forgotten,
            Writable = writable,
            Blind = blind,
        };
    }

    private static string Mark(string of, DateTimeOffset at) => $"{of}@{Text(at.UtcTicks)}";

    /// <summary>What the judgement of one volume's files rests on.</summary>
    /// <param name="Name">The volume.</param>
    /// <param name="Links">The links in it: a file has the names that they give it too.</param>
    /// <param name="State">What is known of its containers.</param>
    /// <param name="Unseen">The uses by containers that nobody saw, when they count against a file: for the timer. A person is told of them.</param>
    /// <param name="Databases">The folders that stay with all below them, because of a database.</param>
    /// <param name="Repositories">The same because they are git repositories.</param>
    public sealed record VolumeFacts(string Name, VolumeLinks Links, WslcState State, IReadOnlyList<WslcUnseenUse> Unseen, IReadOnlyList<string> Databases, IReadOnlyList<string> Repositories);

    public static WslcJudgement File(WslcFile file, VolumeFacts volume, DateTimeOffset now, int unreadDays, long minBytes, KeepPatterns keep)
    {
        bool Near(DateTimeOffset? at) => now - at <= TimeSpan.FromDays(unreadDays) + ReadTimeError;
        static bool Below(IEnumerable<string> names, IReadOnlyList<string> folders) => names.Any(n => folders.Any(f => f.Length == 0 || n.StartsWith(f + "/", StringComparison.Ordinal)));
        string ByName() => volume.Links.NamesOf(file.Path) switch
        {
            null => Why.ManyLinks,
            var names when names.Any(keep.Keep) => Why.KeptByPattern,
            var names when Below(names, volume.Repositories) => Why.Repository,
            var names when Below(names, volume.Databases) => Why.Database,
            var names when names.Any(n => Destinations(volume.State, volume.Name).Append(WslcPlaces.FolderOf(volume.Name)).Any(d => NeverList.IsProtectedPath($"{d.TrimEnd('/')}/{n}"))) => Why.AgentFolder,
            _ => string.Empty,
        };
        return new(
            file.Bytes < minBytes ? Why.TooSmall
            : file.Links != 1 ? Why.LinkedTwice
            : file.Read < NoTime || file.Changed < NoTime ? Why.NoTimes
            : Near(file.Newest) ? Why.Recent
            : Near(HeldUntil(file.Read, volume)) ? Why.MayBeOpen
            : ByName() is { Length: > 0 } named ? named
            : !VolumeFileRemoval.CanName(volume.Name, new FileToRemove(file.Inode, file.Path)) ? Why.Unnameable
            : string.Empty,
            file.Newest);
    }

    /// <summary>Until when a container may have held a file open that was last read at <paramref name="read"/>; <c>null</c> when none can
    /// (<see cref="WslcRun"/>).</summary>
    private static DateTimeOffset? HeldUntil(DateTimeOffset read, VolumeFacts volume) =>
        volume.State.RunsOf(volume.Name).Concat<IWslcStretch>(volume.Unseen).Where(s => read >= s.Made - ReadTimeError).Select(s => (DateTimeOffset?)s.Until).Max();

    /// <summary>What a person's yes to one file is bound to: the file as it was shown, and what was known about the reads of its volume.</summary>
    public static string Key(string volume, WslcFile file, VolumeReads reads) =>
        Hash(volume, file.Path, Text(file.Inode), Text(file.Bytes), Text(file.Read.UtcTicks), Text(file.Written.UtcTicks), Text(file.Changed.UtcTicks), reads.Known.ToString(), reads.Mark);

    private static string Hash(params string[] parts) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', parts))));

    public static bool Has(IReadOnlyList<WslcMount> mounts, string volume) => mounts.Any(m => m.Holds(volume));

    /// <summary>The folders at which containers had <paramref name="volume"/>.</summary>
    public static IEnumerable<string> Destinations(WslcState state, string volume) =>
        state.Places.Concat(state.Containers.SelectMany(c => c.Places())).Where(p => p.Volume == volume).Select(p => p.Destination).Distinct(StringComparer.Ordinal);

    private static bool Keeps(IReadOnlyDictionary<string, string> labels) => labels.TryGetValue(KeepLabel, out var value) && value == "true";

    /// <summary><c>host:5000/a/b:tag</c> and <c>a/b@sha256:…</c> without the tag and the digest.</summary>
    private static string Repository(string name)
    {
        var plain = name.Split('@')[0];
        var colon = plain.LastIndexOf(':');
        return colon > plain.LastIndexOf('/') ? plain[..colon] : plain;
    }

    private static string Text(long number) => number.ToString(CultureInfo.InvariantCulture);
}
