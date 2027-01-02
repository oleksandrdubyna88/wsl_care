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
public sealed record VolumeReads(ReadsKnown Known, DateTimeOffset? Newest, IReadOnlyList<string> Images, string Mark)
{
    /// <summary>Whether something that nobody saw ran.</summary>
    public bool Ran { get; init; }

    /// <summary>Nothing is known of the time before this date; <c>null</c> when that is long enough ago.</summary>
    public DateTimeOffset? UnknownBefore { get; init; }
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
        var containers = look.State.Containers.Where(c => c.Image == image.Id).Select(c => c.LastUse);
        var last = new[] { use?.Read, use?.Written, image.Tagged }.OfType<DateTimeOffset>().Concat(containers).DefaultIfEmpty(look.At).Max();
        // A container that nobody saw can have lasted until the look that noticed its beginning.
        var unknown = look.State.Unseen.Where(u => u.Of == image.Layer).Select(u => (DateTimeOffset?)u.Until).Append(look.State.ForgottenUntil).Max();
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
        var readOnly = look.State.Containers.Where(c => c.LastUse >= since && c.Mounts.Any(m => m.ReadOnly && m.Holds(volume))).ToList();
        var forgotten = look.State.ForgottenUntil is { } until && until >= since ? until : (DateTimeOffset?)null;
        var blind = !RecordsReads(look.Mounts, WslcCommands.LayersFolder);
        var unseen = look.State.Unseen.Where(u => u.Until >= since).OrderByDescending(u => u.Made).ToList();
        // Everything of it, whatever the answer is: a yes is bound to all that was known. No time of a look: that is another one each time.
        var mark = Mark(
        [
            .. readOnly.Select(c => (c.Id, c.LastSign)), .. unseen.Select(u => (u.Of, u.Made)),
            .. forgotten is null ? [] : (IEnumerable<(string, DateTimeOffset)>)[("forgotten", NoTime)], .. blind ? (IEnumerable<(string, DateTimeOffset)>)[("blind", NoTime)] : [],
        ]);
        return readOnly.Count > 0 ? new(ReadsKnown.SeenReadOnly, readOnly.Max(c => c.LastSign), [], mark)
            : forgotten is not null || (!writable && (unseen.Count > 0 || blind))
                ? new(ReadsKnown.No, unseen.Select(u => (DateTimeOffset?)u.Made).FirstOrDefault(), [.. unseen.Select(u => u.Name).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal)], mark)
                { Ran = unseen.Count > 0, UnknownBefore = forgotten }
            : new(ReadsKnown.Yes, null, [], mark);
    }

    private static string Mark(IEnumerable<(string Of, DateTimeOffset At)> signs) => string.Join(',', signs.Select(s => $"{s.Of}@{Text(s.At.UtcTicks)}").Order(StringComparer.Ordinal));

    /// <summary>What the judgement of one volume's files rests on.</summary>
    /// <param name="Name">The volume.</param>
    /// <param name="Links">The links in it: a file has the names that they give it too.</param>
    /// <param name="State">What is known of its containers.</param>
    /// <param name="Unseen">The uses by containers that nobody saw, when they count against a file: for the timer. A person is told of them.</param>
    public sealed record VolumeFacts(string Name, VolumeLinks Links, WslcState State, IReadOnlyList<WslcUnseenUse> Unseen);

    public static WslcJudgement File(WslcFile file, VolumeFacts volume, DateTimeOffset now, int unreadDays, long minBytes, KeepPatterns keep)
    {
        bool Near(DateTimeOffset? at) => now - at <= TimeSpan.FromDays(unreadDays) + ReadTimeError;
        string ByName() => volume.Links.NamesOf(file.Path) switch
        {
            null => Why.ManyLinks,
            var names when names.Any(keep.Keep) => Why.KeptByPattern,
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

    /// <summary>Until when a container may have held a file open that was last read at <paramref name="read"/> (<see cref="SeenContainer.HeldUntil"/>).</summary>
    private static DateTimeOffset? HeldUntil(DateTimeOffset read, VolumeFacts volume) =>
        volume.State.Containers.Where(c => Has(c.Mounts, volume.Name)).Select(c => c.HeldUntil(read))
            .Concat(volume.Unseen.Where(u => read >= u.Made - ReadTimeError).Select(u => (DateTimeOffset?)u.Until))
            .Max();

    /// <summary>Names of files that databases and search indexes have. A volume with one of them is not touched: the files of a database belong
    /// together, and it reads an old one without a date. It is a list of names, so a database with other names is not recognised.</summary>
    public static readonly IReadOnlyList<string> DatabaseNames =
    [
        // PostgreSQL; MySQL and MariaDB; MongoDB
        "PG_VERSION", "ibdata*", "ib_logfile*", "*.ibd", "*.frm", "*.myd", "*.myi", "WiredTiger*", "*.wt",
        // SQLite, LMDB, BoltDB, DuckDB and others with one file
        "*.db", "*.db3", "*.db-wal", "*.sqlite*", "*.s3db", "*.mdb", "*.accdb", "*.bolt", "*.duckdb", "*.fdb", "*.mdf", "*.ldf",
        // Redis
        "*.rdb", "*.aof",
        // RocksDB and LevelDB
        "MANIFEST-*", "*.sst", "*.ldb",
        // Lucene: Elasticsearch, OpenSearch, Solr
        "segments_*", "*.cfs", "*.cfe", "*.fdt", "*.tim", "*.si",
        // ClickHouse, InfluxDB, Kafka, Neo4j
        "*.mrk*", "*.tsm", "*.timeindex", "neostore*",
    ];

    public static bool IsDatabase(string path) =>
        path[(path.LastIndexOf('/') + 1)..] is var name && DatabaseNames.Any(pattern => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true));

    /// <summary>What a person's yes to one file is bound to: the file as it was shown, and what was known about the reads of its volume.</summary>
    public static string Key(string volume, WslcFile file, VolumeReads reads) =>
        Hash(volume, file.Path, Text(file.Inode), Text(file.Bytes), Text(file.Read.UtcTicks), Text(file.Written.UtcTicks), Text(file.Changed.UtcTicks), reads.Known.ToString(), reads.Mark);

    private static string Hash(params string[] parts) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', parts))));

    public static bool Has(IReadOnlyList<WslcMount> mounts, string volume) => mounts.Any(m => m.Holds(volume));

    /// <summary>The folders at which containers had <paramref name="volume"/>.</summary>
    public static IEnumerable<string> Destinations(WslcState state, string volume) =>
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
