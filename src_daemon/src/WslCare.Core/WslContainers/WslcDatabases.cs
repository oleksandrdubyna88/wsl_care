using System.IO.Enumeration;

namespace WslCare.Core.WslContainers;

/// <summary>
/// Which part of a volume belongs to a database or a search index, told by the names of files: its files belong together, and it reads an old
/// one without a date. They are lists of names, so a database with other names is not recognised.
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
    ];

    /// <summary>Ends of names that many programs use, also for a small list of their own: the folder of such a file stays, with all below it.</summary>
    private static readonly IReadOnlyList<string> OfAFolder =
    [
        // SQLite, LMDB, BoltDB, DuckDB, SQL Server and others with one file
        "*.db", "*.db3", "*.sqlite*", "*.s3db", "*.mdb", "*.accdb", "*.bolt", "*.duckdb", "*.fdb", "*.mdf", "*.ldf",
        // Redis; RocksDB and LevelDB; Lucene
        "*.rdb", "*.sst", "*.ldb", "*.cfs", "*.cfe", "*.fdt", "*.tim", "*.si",
    ];

    /// <summary>What Windows writes into a folder of pictures.</summary>
    private static readonly IReadOnlyList<string> OfAViewer = ["Thumbs.db", "ehthumbs.db", "ehthumbs_vista.db"];

    /// <summary>Every name that a listing must print.</summary>
    public static readonly IReadOnlyList<string> Names = [.. OfAServer, .. OfAFolder];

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
