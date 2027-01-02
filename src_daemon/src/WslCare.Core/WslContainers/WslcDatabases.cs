using System.IO.Enumeration;

namespace WslCare.Core.WslContainers;

/// <summary>
/// Which files of a volume belong together, told by names: those of a database or a search index, of a store of containers, and of a git
/// repository. An old one of them is needed although nobody read it. They are lists of names, so a database with other names is not recognised.
/// </summary>
public static class WslcDatabases
{
    /// <summary>Names that only the files of one product have. Its other files can be anywhere in the volume, so all of it stays.</summary>
    private static readonly IReadOnlyList<string> OfAServer =
    [
        // PostgreSQL; MySQL and MariaDB; MongoDB
        "PG_VERSION", "ibdata*", "ib_logfile*", "*.ibd", "*.frm", "*.myd", "*.myi", "WiredTiger*", "*.wt",
        // SQLite while it is written to; Redis; RocksDB and LevelDB; Lucene: Elasticsearch, OpenSearch, Solr
        "*.db-wal", "*.aof", "MANIFEST-*", "segments_*",
        // ClickHouse, InfluxDB, Kafka, Neo4j
        "*.mrk*", "*.tsm", "*.timeindex", "neostore*",
        // Docker, with every storage driver
        "local-kv.db",
    ];

    /// <summary>Ends of names that many programs use, also for a small list of their own. What such a file points to can be anywhere in the volume:
    /// the timer leaves all of it, and a person is told and can choose files outside its folder.</summary>
    private static readonly IReadOnlyList<string> OfAFolder =
    [
        // SQLite, LMDB, BoltDB, DuckDB, SQL Server and others with one file
        "*.db", "*.db3", "*.sqlite*", "*.s3db", "*.mdb", "*.accdb", "*.bolt", "*.duckdb", "*.fdb", "*.mdf", "*.ldf",
        // Redis; RocksDB and LevelDB; Lucene
        "*.rdb", "*.sst", "*.ldb", "*.cfs", "*.cfe", "*.fdt", "*.tim", "*.si",
    ];

    /// <summary>What Windows writes into a folder of pictures.</summary>
    private static readonly IReadOnlyList<string> OfAViewer = ["Thumbs.db", "ehthumbs.db", "ehthumbs_vista.db"];

    /// <summary>Every name of a file that a listing must print, whatever its size.</summary>
    public static readonly IReadOnlyList<string> Names = [.. OfAServer, .. OfAFolder];

    /// <summary>Folders that only Docker (the two storage drivers) and containerd make.</summary>
    private static readonly IReadOnlyList<string> OfContainers = ["overlay2", "fuse-overlayfs", "io.containerd.*"];

    /// <summary>Where the registry of Docker keeps its content.</summary>
    private const string Registry = "docker/registry/v2";

    /// <summary>The file that each git repository has beside the folders <see cref="Objects"/> and <see cref="References"/>.</summary>
    public const string Head = "HEAD";

    private const string Objects = "objects";

    private const string References = "refs";

    /// <summary>Every name of a folder that a listing must print.</summary>
    public static readonly IReadOnlyList<string> Folders = [.. OfContainers, Objects, References];

    /// <summary>Whether <paramref name="path"/> is in a store of containers.</summary>
    public static bool IsOfContainers(string path) =>
        path.Split('/').Any(part => OfContainers.Any(n => FileSystemName.MatchesSimpleExpression(n, part, ignoreCase: false))) || $"/{path}/".Contains($"/{Registry}/", StringComparison.Ordinal);

    /// <summary>The folders of the git repositories among the printed <paramref name="paths"/>; an empty text when the volume is one.</summary>
    public static IReadOnlyList<string> Repositories(IReadOnlyList<string> paths)
    {
        var all = paths.ToHashSet(StringComparer.Ordinal);
        return [.. paths.Where(p => p == Head || p.EndsWith("/" + Head, StringComparison.Ordinal)).Select(p => p[..^Head.Length]).Where(f => all.Contains(f + Objects) && all.Contains(f + References)).Select(f => f.TrimEnd('/')).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>What stays because of the file <paramref name="path"/>: a folder with all below it, the whole volume as an empty text, or
    /// <c>null</c> for nothing.</summary>
    public static string? KeptBy(string path)
    {
        var slash = path.LastIndexOf('/');
        var name = path[(slash + 1)..];
        bool Is(IReadOnlyList<string> names) => names.Any(n => FileSystemName.MatchesSimpleExpression(n, name, ignoreCase: true));
        return Is(OfAServer) ? string.Empty : Is(OfAFolder) && !Is(OfAViewer) ? path[..Math.Max(slash, 0)] : null;
    }
}
