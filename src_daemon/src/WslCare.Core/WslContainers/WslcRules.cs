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

/// <param name="Newest">The date behind the state: of the unseen use, or of the last use of the container with the read-only mount.</param>
/// <param name="Images">The images that were used unseen.</param>
/// <param name="Mark">All that the state rests on, in one text: it changes when something new is seen.</param>
public sealed record VolumeReads(ReadsKnown Known, DateTimeOffset? Newest, IReadOnlyList<string> Images, string Mark);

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

    /// <summary>A container explains the read of a layer when it was made in the same minute.</summary>
    private static readonly TimeSpan SameTime = TimeSpan.FromMinutes(1);

    /// <summary>A file system without a place for it prints the time 0.</summary>
    private static readonly DateTimeOffset NoTime = DateTimeOffset.UnixEpoch.AddDays(1);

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
        var containers = look.State.Containers.Where(c => c.Image == image.Id).Select(c => c.LastUse);
        var last = new[] { use?.Read, use?.Written, image.Tagged, look.State.ForgottenUntil }.OfType<DateTimeOffset>().Concat(containers).DefaultIfEmpty(look.At).Max();
        return new(
            Keeps(image.Labels) ? Why.Labelled
            : look.Containers.Any(c => c.Image == image.Id) ? Why.InUse
            : image.Names.Count > 1 || image.Names.Concat(image.Digests).Select(Repository).Distinct(StringComparer.Ordinal).Count() > 1 ? Why.ManyNames
            : image is { Names.Count: > 0, Digests.Count: 0 } && !removeLocal ? Why.Local
            : use is null || use.Read < NoTime ? Why.NoLastUse
            : look.At - last <= TimeSpan.FromDays(unusedDays) + ReadTimeError ? Why.Recent
            : string.Empty,
            last);
    }

    /// <summary>Why no file of <paramref name="volume"/> may go, for the timer and for a person; empty when files may.</summary>
    public static string Volume(WslcVolume volume, IReadOnlyList<MountEntry> mounts, IReadOnlyList<WslcContainer> containers, WslcState state) =>
        Keeps(volume.Labels) ? Why.Labelled
        : volume.Driver != "local" || volume.HasOptions ? "its files may be on another disk"
        : volume.Folder != WslcPlaces.FolderOf(volume.Name) ? "its files are in another place than usual"
        : !RecordsReads(mounts, volume.Folder) ? "the dates of reads are not recorded there"
        : containers.Any(c => !c.Stopped && Has(c.Mounts, volume.Name)) ? "a running container uses it"
        : Destinations(state, volume.Name).Any(NeverList.IsProtectedPath) ? "a container has it as the folder of an AI agent"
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
        var readOnly = look.State.Containers.Where(c => c.LastUse >= since && c.Mounts.Any(m => m.ReadOnly && m.Volume == volume)).ToList();
        if (readOnly.Count > 0)
        {
            return new(ReadsKnown.SeenReadOnly, readOnly.Max(c => c.LastSign), [], Mark(readOnly.Select(c => (c.Id, c.LastSign))));
        }

        if (look.State.ForgottenUntil is { } forgotten && forgotten >= since)
        {
            return new(ReadsKnown.No, forgotten, [], Mark([("forgotten", forgotten)]));
        }

        var unseen = writable ? [] : look.Images.SelectMany(i => UnseenUse(i, look, since) is { } at ? [(Image: i, At: at)] : Array.Empty<(WslcImage Image, DateTimeOffset At)>()).ToList();
        return unseen.Count == 0
            ? new(ReadsKnown.Yes, null, [], string.Empty)
            : new(ReadsKnown.No, unseen.Max(u => u.At) is var newest && newest > NoTime ? newest : null, [.. unseen.OrderByDescending(u => u.At).Select(u => u.Image.Shown)], Mark(unseen.Select(u => (u.Image.Id, u.At))));
    }

    private static string Mark(IEnumerable<(string Of, DateTimeOffset At)> signs) => string.Join(',', signs.Select(s => $"{s.Of}@{Text(s.At.UtcTicks)}").Order(StringComparer.Ordinal));

    /// <summary>When <paramref name="image"/> was used since <paramref name="since"/> by something that nobody saw; <c>null</c> when it was not.
    /// A download writes the file <c>link</c> and does not read it.</summary>
    private static DateTimeOffset? UnseenUse(WslcImage image, WslcLook look, DateTimeOffset since)
    {
        if (image.Layer.Length == 0 || !look.Layers.TryGetValue(image.Layer, out var use) || use.Read < NoTime)
        {
            return NoTime;
        }

        var same = look.Images.Where(i => i.Layer == image.Layer).Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        return use.Read > use.Written && use.Read >= since && !look.State.Containers.Any(c => same.Contains(c.Image) && c.CreatedAt is { } made && (made - use.Read).Duration() <= SameTime)
            ? use.Read
            : null;
    }

    public static WslcJudgement File(WslcFile file, string volume, WslcState state, DateTimeOffset now, int unreadDays, long minBytes, KeepPatterns keep) => new(
        file.Bytes < minBytes ? Why.TooSmall
        : file.Links != 1 ? Why.LinkedTwice
        : file.Read < NoTime || file.Changed < NoTime ? Why.NoTimes
        : now - file.Newest <= TimeSpan.FromDays(unreadDays) + ReadTimeError ? Why.Recent
        : keep.Keep(file.Path) ? Why.KeptByPattern
        : Destinations(state, volume).Append(WslcPlaces.FolderOf(volume)).Any(d => NeverList.IsProtectedPath($"{d.TrimEnd('/')}/{file.Path}")) ? Why.AgentFolder
        : !VolumeFileRemoval.CanName(volume, new FileToRemove(file.Inode, file.Path)) ? Why.Unnameable
        : string.Empty,
        file.Newest);

    /// <summary>The names of files that only a database has: such a volume is never touched.</summary>
    public static readonly IReadOnlyList<string> DatabaseNames = ["PG_VERSION", "ibdata1", "WiredTiger", "*.mdb", "*.sqlite*", "*.db-wal", "*.duckdb"];

    public static bool IsDatabase(WslcFile file) =>
        file.Path[(file.Path.LastIndexOf('/') + 1)..] is var name && DatabaseNames.Any(pattern => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true));

    /// <summary>What a person's yes to one file is bound to: the file as it was shown, and what was known about the reads of its volume.</summary>
    public static string Key(string volume, WslcFile file, VolumeReads reads) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(
        '\0',
        volume, file.Path, Text(file.Inode), Text(file.Bytes), Text(file.Read.UtcTicks), Text(file.Written.UtcTicks), Text(file.Changed.UtcTicks), reads.Known.ToString(), reads.Mark))));

    public static bool Has(IReadOnlyList<WslcMount> mounts, string volume) => mounts.Any(m => m.Volume == volume);

    private static IEnumerable<string> Destinations(WslcState state, string volume) =>
        state.Containers.SelectMany(c => c.Mounts).Where(m => m.Volume == volume && m.Destination.Length > 0).Select(m => m.Destination).Distinct(StringComparer.Ordinal);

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
