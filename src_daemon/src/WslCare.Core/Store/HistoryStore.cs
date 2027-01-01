using System.Buffers.Text;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

using WslCare.Core.History;
using WslCare.Core.Json;
using WslCare.Core.Records;

namespace WslCare.Core.Store;

/// <summary>The database refuses what it was given or is no database of this program; the message is for a person.</summary>
public sealed class StoreException(string message) : Exception(message);

/// <summary>The page is damaged or says that there are no runs: the database is well, and the machine must be asked again.</summary>
public sealed class PageException(string message) : Exception(message);

/// <summary>
/// The runs of every machine that this PC collects, in one SQLite file (#285). A machine is its <see cref="SourceReport.Id"/>, never its name.
/// </summary>
/// <remarks>Nothing that is held complete is ever lost to a page: an incomplete copy does not replace it, and a different one is kept beside
/// it. A page is stored whole or not at all.</remarks>
public sealed class HistoryStore : IDisposable
{
    public const string FileName = "history.db";

    /// <summary>"wslc" in ASCII: how a file says that it is this program's.</summary>
    private const int ApplicationId = 0x77736C63;
    private const int Version = 1;

    /// <summary>The most runs a request names. With their digests they stay below the megabyte that a machine reads; one that is not named is
    /// only sent again.</summary>
    private const int MaxHeld = 4000;

    private static readonly TimeSpan BusyWait = TimeSpan.FromSeconds(20);

    private static readonly string[] Schema =
    [
        "CREATE TABLE source (id TEXT PRIMARY KEY, name TEXT NOT NULL, side TEXT NOT NULL, boot TEXT, oldest INTEGER, collected INTEGER)",
        """
        CREATE TABLE run (source TEXT NOT NULL, run TEXT NOT NULL, started INTEGER NOT NULL, line TEXT NOT NULL, state TEXT NOT NULL,
          file TEXT, digest TEXT, redaction INTEGER NOT NULL, bytes INTEGER, stored INTEGER NOT NULL, packed BLOB, PRIMARY KEY (source, run))
        """,
        "CREATE INDEX run_started ON run (source, started)",
        "CREATE TABLE conflict (source TEXT NOT NULL, run TEXT NOT NULL, digest TEXT NOT NULL, line TEXT NOT NULL, stored INTEGER NOT NULL, packed BLOB NOT NULL, PRIMARY KEY (source, run, digest))",
        "CREATE TABLE gap (source TEXT NOT NULL, after INTEGER NOT NULL, before INTEGER NOT NULL, PRIMARY KEY (source, after))",
    ];

    private readonly Sqlite _db;

    private HistoryStore(Sqlite db) => _db = db;

    /// <summary>Opens the database for writing and creates it when it is not there. The folder must exist.</summary>
    public static HistoryStore Open(string file)
    {
        var store = new HistoryStore(Sqlite.Open(file, readOnly: false, BusyWait));
        try
        {
            store.Prepare();
            return store;
        }
        catch
        {
            store.Dispose();
            throw;
        }
    }

    /// <summary>Opens a database that is there, for reading.</summary>
    public static HistoryStore OpenToRead(string file)
    {
        var store = new HistoryStore(Sqlite.Open(file, readOnly: true, BusyWait));
        try
        {
            store.Recognise();
            return store;
        }
        catch
        {
            store.Dispose();
            throw;
        }
    }

    public void Dispose() => _db.Dispose();

    /// <summary>What to ask a machine for: everything except the runs held of it. Runs older than the oldest it kept last time are not named,
    /// because it cannot send them any more.</summary>
    public RunExportRequest Request(string source, RunCursor? after = null)
    {
        var held = _db.Query(
            "SELECT run, state, file, redaction FROM run WHERE source = ?1 AND started >= coalesce((SELECT oldest FROM source WHERE id = ?1), 0) ORDER BY started DESC LIMIT ?2",
            static row => new HeldRun(RunId.TryParse(row.Text(0)) ?? throw new StoreException("the database holds a run without a valid id"), row.Text(1), row.TextOrNull(2), (int)row.Integer(3)),
            source,
            MaxHeld);
        return new RunExportRequest(Core.SchemaVersion.Current, null, after, held);
    }

    /// <summary>Stores one page of a machine.</summary>
    public StoreAddReport Add(RunExportPage page, string name, DateTimeOffset now)
    {
        if (page.Problem is { } problem || page.Source.Id is not { } source)
        {
            throw new PageException($"the machine gave no runs: {page.Problem ?? RunExport.NoSourceYet}");
        }

        foreach (var run in page.Runs)
        {
            Verify(run);
        }

        return _db.InTransaction(() =>
        {
            var last = Seen(page, source, name, now);
            var done = page.Runs.Select(run => Put(source, run, page.Redaction, now)).CountBy(d => d).ToDictionary();
            var next = last ? null : Request(source, page.Next);
            return new StoreAddReport(Core.SchemaVersion.Current, source, done.GetValueOrDefault(Placed.Added), done.GetValueOrDefault(Placed.Updated), done.GetValueOrDefault(Placed.Same), done.GetValueOrDefault(Placed.Conflict), next);
        });
    }

    /// <summary>The detail of a run, unpacked; <c>null</c> when it is not here.</summary>
    public byte[]? Detail(string source, RunId run) =>
        _db.Query("SELECT packed FROM run WHERE source = ?1 AND run = ?2 AND packed IS NOT NULL", static row => row.Blob(0), source, run.Text) is [var packed] ? Unpack(packed) : null;

    public IReadOnlyList<StoreSource> Sources()
    {
        var gaps = _db.Query("SELECT source, after, before FROM gap ORDER BY after", static row => (Source: row.Text(0), Gap: new StoreGap(At(row.Integer(1)), At(row.Integer(2))))).ToLookup(g => g.Source, g => g.Gap);
        return _db.Query(
            """
            SELECT s.id, s.name, s.side, s.boot, s.collected, count(r.run), count(r.run) - count(r.digest),
              (SELECT count(*) FROM conflict c WHERE c.source = s.id), min(r.started), max(r.started)
            FROM source s LEFT JOIN run r ON r.source = s.id GROUP BY s.id ORDER BY s.name, s.id
            """,
            row => new StoreSource(row.Text(0), row.Text(1), row.Text(2), row.TextOrNull(3), AtOrNull(row.IntegerOrNull(4)), (int)row.Integer(5), (int)row.Integer(6), (int)row.Integer(7), AtOrNull(row.IntegerOrNull(8)), AtOrNull(row.IntegerOrNull(9)), [.. gaps[row.Text(0)]]));
    }

    private enum Placed
    {
        Added,
        Updated,
        Same,
        Conflict,
    }

    /// <summary>Records that the machine answered. True when this was its last page.</summary>
    private bool Seen(RunExportPage page, string source, string name, DateTimeOffset now)
    {
        var last = page.Next is null;
        var oldest = page.OldestKept?.ToUnixTimeMilliseconds();
        if (last && oldest is { } kept && _db.Query("SELECT collected FROM source WHERE id = ?1 AND collected < ?2", static row => row.Integer(0), source, kept) is [var before])
        {
            _db.Run("INSERT OR REPLACE INTO gap (source, after, before) VALUES (?1, ?2, ?3)", source, before, kept);
        }

        _db.Run(
            """
            INSERT INTO source (id, name, side, boot, oldest, collected) VALUES (?1, ?2, ?3, ?4, ?5, ?6)
            ON CONFLICT (id) DO UPDATE SET name = ?2, side = ?3, boot = ?4, oldest = coalesce(?5, oldest), collected = coalesce(?6, collected)
            """,
            source, name, page.Side, page.Source.BootId, oldest, last ? now.ToUnixTimeMilliseconds() : null);
        return last;
    }

    private Placed Put(string source, ExportedRun run, int redaction, DateTimeOffset now)
    {
        var held = _db.Query("SELECT state, digest, redaction FROM run WHERE source = ?1 AND run = ?2", static row => (State: row.Text(0), Digest: row.TextOrNull(1), Redaction: row.Integer(2)), source, run.Line.RunId.Text);
        if (held is not [var (state, digest, rule)])
        {
            Write(source, run, redaction, now);
            return Placed.Added;
        }

        if (state != ExportState.Complete || (run.Detail.State == ExportState.Complete && redaction > rule))
        {
            Write(source, run, redaction, now);
            return state == run.Detail.State && state != ExportState.Complete ? Placed.Same : Placed.Updated;
        }

        // The digest of the file that was looked at now, so that the machine does not send the same again.
        _db.Run("UPDATE run SET file = coalesce(?3, file) WHERE source = ?1 AND run = ?2", source, run.Line.RunId.Text, run.Detail.Source);
        return run.Detail.State != ExportState.Complete || redaction < rule || digest == run.Detail.Digest ? Placed.Same : KeepBeside(source, run, now);
    }

    private Placed KeepBeside(string source, ExportedRun run, DateTimeOffset now)
    {
        _db.Run("INSERT OR IGNORE INTO conflict (source, run, digest, line, stored, packed) VALUES (?1, ?2, ?3, ?4, ?5, ?6)", source, run.Line.RunId.Text, run.Detail.Digest, Line(run), now.ToUnixTimeMilliseconds(), Packed(run));
        return Placed.Conflict;
    }

    private void Write(string source, ExportedRun run, int redaction, DateTimeOffset now) =>
        _db.Run(
            "INSERT OR REPLACE INTO run (source, run, started, line, state, file, digest, redaction, bytes, stored, packed) VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11)",
            source, run.Line.RunId.Text, run.Line.StartedAt.ToUnixTimeMilliseconds(), Line(run), run.Detail.State, run.Detail.Source, run.Detail.Digest, redaction, run.Detail.Bytes, now.ToUnixTimeMilliseconds(), Packed(run));

    private static string Line(ExportedRun run) => JsonSerializer.Serialize(run.Line, WslCareJsonContext.Default.RunRecord);

    private static byte[]? Packed(ExportedRun run) => run.Detail.Gzip is { } text ? Base64Url.DecodeFromChars(text) : null;

    /// <summary>A complete detail must be what its digest says; anything else was damaged on the way.</summary>
    private static void Verify(ExportedRun run)
    {
        if (run.Detail.State != ExportState.Complete)
        {
            return;
        }

        try
        {
            var bytes = Unpack(Packed(run) ?? []);
            if (bytes.Length == run.Detail.Bytes && Convert.ToHexStringLower(SHA256.HashData(bytes)) == run.Detail.Digest)
            {
                return;
            }
        }
        catch (Exception e) when (e is FormatException or InvalidDataException)
        {
            // Said below, the same as a wrong digest.
        }

        throw new PageException($"the detail of run {run.Line.RunId} was damaged on the way; nothing of this page was stored");
    }

    /// <summary>Unpacks at most what an export may hold, so that a small page cannot fill the memory.</summary>
    private static byte[] Unpack(byte[] packed)
    {
        using var gzip = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress);
        using var bytes = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = gzip.Read(buffer)) > 0)
        {
            if (bytes.Length + read > RunExport.MaxDetailBytes)
            {
                throw new InvalidDataException("larger than a detail may be");
            }

            bytes.Write(buffer, 0, read);
        }

        return bytes.ToArray();
    }

    private static DateTimeOffset At(long milliseconds) => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);

    private static DateTimeOffset? AtOrNull(long? milliseconds) => milliseconds is { } value ? At(value) : null;

    /// <summary>Makes an empty file this program's database, and refuses every other file that is not.</summary>
    private void Prepare()
    {
        if (Pragma("application_id") == 0)
        {
            _db.InTransaction(Create);
        }

        Recognise();

        // Only now, because it changes the file. The write-ahead log lets the Logs page read while a collection writes.
        _db.Run("PRAGMA journal_mode = WAL");
    }

    private bool Create()
    {
        // Under the write lock: another window may have made it while this one waited.
        if (Pragma("application_id") != 0)
        {
            return false;
        }

        if (_db.Query("SELECT count(*) FROM sqlite_master", static row => row.Integer(0))[0] > 0)
        {
            throw new StoreException("the file is a database of another program");
        }

        foreach (var table in Schema)
        {
            _db.Run(table);
        }

        _db.Run($"PRAGMA application_id = {ApplicationId}");
        _db.Run($"PRAGMA user_version = {Version}");
        return true;
    }

    private void Recognise()
    {
        if (Pragma("application_id") != ApplicationId)
        {
            throw new StoreException("the file is a database of another program");
        }

        if (Pragma("user_version") is var version && version > Version)
        {
            throw new StoreException($"the database was written by a newer version of ai-os-care (its format is {version}, this version reads {Version}); update ai-os-care on this PC");
        }
    }

    private long Pragma(string name) => _db.Query($"PRAGMA {name}", static row => row.Integer(0))[0];
}
