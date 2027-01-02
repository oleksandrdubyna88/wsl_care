using System.Diagnostics;
using System.Text.Json;

using WslCare.Core.History;
using WslCare.Core.Json;
using WslCare.Core.Records;

namespace WslCare.Core.Store;

/// <summary>The database refuses what it was given or is no database of this program; the message is for a person.</summary>
public sealed class StoreException(string message) : Exception(message);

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
    private static readonly TimeSpan Again = TimeSpan.FromMilliseconds(20);

    private static readonly string[] Schema =
    [
        "CREATE TABLE source (id TEXT PRIMARY KEY, name TEXT NOT NULL, side TEXT NOT NULL, boot TEXT, oldest INTEGER, since INTEGER, collected INTEGER)",
        """
        CREATE TABLE run (source TEXT NOT NULL, run TEXT NOT NULL, started INTEGER NOT NULL, line TEXT NOT NULL, state TEXT NOT NULL,
          file TEXT, digest TEXT, redaction INTEGER NOT NULL, bytes INTEGER, stored INTEGER NOT NULL, packed BLOB, PRIMARY KEY (source, run))
        """,
        // It holds all that a request and the status read, so neither walks through the packed details.
        "CREATE INDEX run_held ON run (source, started, run, state, file, redaction, digest)",
        "CREATE TABLE conflict (source TEXT NOT NULL, run TEXT NOT NULL, digest TEXT NOT NULL, line TEXT NOT NULL, stored INTEGER NOT NULL, packed BLOB NOT NULL, PRIMARY KEY (source, run, digest))",
        "CREATE TABLE gap (source TEXT NOT NULL, after INTEGER NOT NULL, before INTEGER NOT NULL, PRIMARY KEY (source, after))",
        // The PCs of a shared folder and the machines that each of them collects. In the database of one PC it is that PC alone.
        "CREATE TABLE pc (id TEXT PRIMARY KEY, name TEXT NOT NULL, part TEXT, problem TEXT)",
        "CREATE TABLE pc_source (pc TEXT NOT NULL, source TEXT NOT NULL, name TEXT NOT NULL, since INTEGER, collected INTEGER, PRIMARY KEY (pc, source))",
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
    public StoreAddReport Add(StorePage page, string name, DateTimeOffset now)
    {
        var done = _db.InTransaction(() =>
        {
            Seen(page, name, now);
            return page.Runs.Select(run => Put(page.Source, run, page.Page.Redaction, now)).CountBy(d => d).ToDictionary();
        });
        var next = page.Page.Next is { } after ? Request(page.Source, after) : null;
        return new StoreAddReport(Core.SchemaVersion.Current, page.Source, done.GetValueOrDefault(Placed.Added), done.GetValueOrDefault(Placed.Updated), done.GetValueOrDefault(Placed.Same), done.GetValueOrDefault(Placed.Conflict), next);
    }

    /// <summary>The detail of a run, unpacked; <c>null</c> when it is not here.</summary>
    public byte[]? Detail(string source, RunId run)
    {
        if (Packed(source, run.Text) is not { } packed)
        {
            return null;
        }

        using var bytes = new MemoryStream();
        StorePage.Unpack(packed, bytes.Write);
        return bytes.ToArray();
    }

    /// <summary>The lines of a machine's runs in a period, the oldest first.</summary>
    internal IReadOnlyList<string> Lines(string source, LogPeriod period) =>
        [.. _db.Query("SELECT started, run FROM run WHERE source = ?1 ORDER BY started, run", static row => (Started: At(row.Integer(0)), Run: row.Text(1)), source)
            .Where(run => period.Contains(run.Started)).SelectMany(run => Lines(source, run.Run))];

    internal string? Line(string source, RunId run) => Lines(source, run.Text) is [var line] ? line : null;

    internal bool HasDetail(string source, RunId run) => _db.Query("SELECT 1 FROM run WHERE source = ?1 AND run = ?2 AND packed IS NOT NULL", static row => row.Integer(0), source, run.Text).Count > 0;

    private IReadOnlyList<string> Lines(string source, string run) => _db.Query("SELECT line FROM run WHERE source = ?1 AND run = ?2", static row => row.Text(0), source, run);

    private byte[]? Packed(string source, string run) =>
        _db.Query("SELECT packed FROM run WHERE source = ?1 AND run = ?2 AND packed IS NOT NULL", static row => row.Blob(0), source, run) is [var packed] ? packed : null;

    public IReadOnlyList<StoreSource> Sources()
    {
        var gaps = _db.Query("SELECT source, after, before FROM gap ORDER BY after", static row => (Source: row.Text(0), Gap: new StoreGap(At(row.Integer(1)), At(row.Integer(2))))).ToLookup(g => g.Source, g => g.Gap);
        return _db.Query(
            """
            SELECT s.id, s.name, s.side, s.boot, s.since, s.collected, count(r.run), count(r.run) - count(r.digest),
              (SELECT count(*) FROM conflict c WHERE c.source = s.id), min(r.started), max(r.started)
            FROM source s LEFT JOIN run r ON r.source = s.id GROUP BY s.id ORDER BY s.name, s.id
            """,
            row => new StoreSource(row.Text(0), row.Text(1), row.Text(2), row.TextOrNull(3), AtOrNull(row.IntegerOrNull(4)), AtOrNull(row.IntegerOrNull(5)), (int)row.Integer(6), (int)row.Integer(7), (int)row.Integer(8), AtOrNull(row.IntegerOrNull(9)), AtOrNull(row.IntegerOrNull(10)), [.. gaps[row.Text(0)]]));
    }

    /// <summary>0 when there is no file, and for an empty one: another window is making it, or was stopped while it did.</summary>
    public static long Length(string file) => new FileInfo(file) is { Exists: true } info ? info.Length : 0;

    /// <summary>Writes a copy as one file of its own, with everything that is in the write-ahead log.</summary>
    internal void CopyTo(string file) => _db.Run("VACUUM INTO ?1", file);

    /// <exception cref="SqliteException">The database is damaged, also where no query would have read it.</exception>
    internal void Check()
    {
        if (_db.Query("PRAGMA quick_check(1)", static row => row.Text(0)) is not ["ok"])
        {
            throw new SqliteException(SqliteNative.Corrupt, "the database is damaged");
        }
    }

    /// <summary>Whether everything that the database <paramref name="file"/> holds is here too: each run, and each text of its detail. A text
    /// that came again under a newer redaction rule counts as held.</summary>
    internal bool HoldsAllOf(string file)
    {
        _db.Run("ATTACH DATABASE ?1 AS old", file);
        try
        {
            return _db.Query(
                """
                SELECT 1 FROM old.run o WHERE NOT EXISTS (
                  SELECT 1 FROM main.run m WHERE m.source = o.source AND m.run = o.run AND (o.digest IS NULL OR m.digest = o.digest OR (m.digest IS NOT NULL AND m.redaction > o.redaction)
                    OR EXISTS (SELECT 1 FROM main.conflict c WHERE c.source = o.source AND c.run = o.run AND c.digest = o.digest)))
                UNION ALL
                SELECT 1 FROM old.conflict o WHERE NOT EXISTS (SELECT 1 FROM main.conflict c WHERE c.source = o.source AND c.run = o.run AND c.digest = o.digest)
                  AND NOT EXISTS (SELECT 1 FROM main.run m WHERE m.source = o.source AND m.run = o.run AND m.digest = o.digest)
                LIMIT 1
                """,
                static _ => true) is [];
        }
        finally
        {
            _db.Run("DETACH DATABASE old");
        }
    }

    /// <summary>What a copy must have the same: the runs and the other copies of each machine.</summary>
    internal IReadOnlyList<(string Source, int Runs, int WithoutDetail, int Conflicts)> Counts() => [.. Sources().Select(s => (s.Id, s.Runs, s.WithoutDetail, s.Conflicts))];

    /// <summary>Takes everything of another database in, whole or not at all.</summary>
    internal StoreMergeReport Merge(HistoryStore other, DateTimeOffset now)
    {
        var beside = 0;
        var done = _db.InTransaction(() =>
        {
            var placed = new List<Placed>();
            beside = 0;
            var ours = Sources().ToDictionary(s => s.Id);
            foreach (var theirs in other.Sources())
            {
                MergeSource(theirs, ours.GetValueOrDefault(theirs.Id), other);
                placed.AddRange(other.Runs(theirs.Id).Select(run => Put(theirs.Id, run.Run, run.Redaction, now)));
                other.ForEachConflict(theirs.Id, (run, digest, line, stored, packed) => beside += _db.Run(
                    "INSERT OR IGNORE INTO conflict (source, run, digest, line, stored, packed) SELECT ?1, ?2, ?3, ?4, ?5, ?6 WHERE NOT EXISTS (SELECT 1 FROM run WHERE source = ?1 AND run = ?2 AND digest = ?3)",
                    theirs.Id, run, digest, line, stored, packed));
            }

            return placed.CountBy(p => p).ToDictionary();
        });
        return new StoreMergeReport(Core.SchemaVersion.Current, done.GetValueOrDefault(Placed.Added), done.GetValueOrDefault(Placed.Updated), done.GetValueOrDefault(Placed.Same), done.GetValueOrDefault(Placed.Conflict) + beside, null);
    }

    /// <summary>Says whose database this is, before a copy of it goes to the shared folder.</summary>
    internal void BelongsTo(string pc, string name) =>
        _db.InTransaction(() => _db.Run("DELETE FROM pc") + _db.Run("INSERT INTO pc (id, name) VALUES (?1, ?2)", pc, name));

    /// <summary>The name that the PC gave its own database.</summary>
    internal string? Owner() => _db.Query("SELECT name FROM pc", static row => row.Text(0)) is [var name] ? name : null;

    /// <summary>Takes the part of one PC into the shared database.</summary>
    internal void AddPart(string pc, string file, HistoryStore part, DateTimeOffset now)
    {
        Merge(part, now);
        _db.InTransaction(() =>
        {
            foreach (var source in part.Sources())
            {
                _db.Run("INSERT INTO pc_source (pc, source, name, since, collected) VALUES (?1, ?2, ?3, ?4, ?5)", pc, source.Id, source.Name, source.Since?.ToUnixTimeMilliseconds(), source.Collected?.ToUnixTimeMilliseconds());
            }

            return _db.Run("INSERT INTO pc (id, name, part) VALUES (?1, ?2, ?3)", pc, part.Owner() ?? pc, file);
        });
    }

    /// <summary>Names a PC whose part cannot be used.</summary>
    internal void AddProblem(string pc, string name, string problem) => _db.Run("INSERT INTO pc (id, name, problem) VALUES (?1, ?2, ?3)", pc, name, problem);

    /// <summary>The PCs of the shared database.</summary>
    public IReadOnlyList<StorePc> Pcs()
    {
        var sources = _db.Query("SELECT pc, source, name, since, collected FROM pc_source ORDER BY name, source", static row => (Pc: row.Text(0), Source: new StorePcSource(row.Text(1), row.Text(2), AtOrNull(row.IntegerOrNull(3)), AtOrNull(row.IntegerOrNull(4))))).ToLookup(s => s.Pc, s => s.Source);
        return _db.Query("SELECT id, name, problem FROM pc ORDER BY name, id", row => new StorePc(row.Text(0), row.Text(1), row.TextOrNull(2), [.. sources[row.Text(0)]]));
    }

    /// <summary>The machine as the one of the two knows it that collected it last, and the time that both cover together.</summary>
    private void MergeSource(StoreSource theirs, StoreSource? ours, HistoryStore other)
    {
        var newest = ours is null || (theirs.Collected ?? DateTimeOffset.MinValue) > (ours.Collected ?? DateTimeOffset.MinValue) ? theirs : ours;
        var oldest = new[] { Oldest(theirs.Id), other.Oldest(theirs.Id) }.Max();
        var covered = new[] { ours?.Covered, theirs.Covered }.OfType<Coverage>().ToList();
        var joined = covered.Count == 0 ? null : Coverage.Join(covered);
        _db.Run("INSERT OR REPLACE INTO source (id, name, side, boot, oldest, since, collected) VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7)", theirs.Id, newest.Name, newest.Side, newest.BootId, oldest, joined?.Since.ToUnixTimeMilliseconds(), joined?.Until.ToUnixTimeMilliseconds());
        _db.Run("DELETE FROM gap WHERE source = ?1", theirs.Id);
        foreach (var gap in joined?.Gaps ?? [])
        {
            _db.Run("INSERT INTO gap (source, after, before) VALUES (?1, ?2, ?3)", theirs.Id, gap.From.ToUnixTimeMilliseconds(), gap.To.ToUnixTimeMilliseconds());
        }
    }

    private long? Oldest(string source) => _db.Query("SELECT oldest FROM source WHERE id = ?1", static row => row.IntegerOrNull(0), source) is [var oldest] ? oldest : null;

    /// <summary>One run at a time, and its detail only when it is asked for: most of a backup is here already.</summary>
    private IEnumerable<(StoreRun Run, int Redaction)> Runs(string source) =>
        _db.Query("SELECT run FROM run WHERE source = ?1 ORDER BY started, run", static row => row.Text(0), source).Select(id => _db.Query(
            "SELECT run, started, line, state, file, digest, bytes, redaction FROM run WHERE source = ?1 AND run = ?2",
            row => (new StoreRun(row.Text(0), row.Integer(1), row.Text(2), row.Text(3), row.TextOrNull(4), row.TextOrNull(5), row.IntegerOrNull(6), () => Packed(source, id)), (int)row.Integer(7)),
            source,
            id)[0]);

    private void ForEachConflict(string source, Action<string, string, string, long, byte[]> take)
    {
        foreach (var (run, digest) in _db.Query("SELECT run, digest FROM conflict WHERE source = ?1", static row => (row.Text(0), row.Text(1)), source))
        {
            var (line, stored, packed) = _db.Query("SELECT line, stored, packed FROM conflict WHERE source = ?1 AND run = ?2 AND digest = ?3", static row => (row.Text(0), row.Integer(1), row.Blob(2)), source, run, digest)[0];
            take(run, digest, line, stored, packed);
        }
    }

    private enum Placed
    {
        Added,
        Updated,
        Same,
        Conflict,
    }

    /// <summary>Records that the machine answered. Only its last page makes the collection complete.</summary>
    private void Seen(StorePage checkedPage, string name, DateTimeOffset now)
    {
        var (page, source) = (checkedPage.Page, checkedPage.Source);
        var last = page.Next is null;
        var oldest = page.OldestKept?.ToUnixTimeMilliseconds();
        if (last && oldest is { } kept && _db.Query("SELECT collected FROM source WHERE id = ?1 AND collected < ?2", static row => row.Integer(0), source, kept) is [var before])
        {
            _db.Run("INSERT OR REPLACE INTO gap (source, after, before) VALUES (?1, ?2, ?3)", source, before, kept);
        }

        _db.Run(
            """
            INSERT INTO source (id, name, side, boot, oldest, since, collected) VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7)
            ON CONFLICT (id) DO UPDATE SET name = ?2, side = ?3, boot = ?4, oldest = coalesce(?5, oldest), since = coalesce(since, ?6), collected = coalesce(?7, collected)
            """,
            source, name, page.Side, page.Source.BootId, oldest, last ? oldest ?? now.ToUnixTimeMilliseconds() : null, last ? now.ToUnixTimeMilliseconds() : null);
    }

    private Placed Put(string source, StoreRun run, int redaction, DateTimeOffset now)
    {
        var held = _db.Query("SELECT state, digest, redaction FROM run WHERE source = ?1 AND run = ?2", static row => (State: row.Text(0), Digest: row.TextOrNull(1), Redaction: row.Integer(2)), source, run.Run);
        if (held is not [var (state, digest, rule)])
        {
            Write(source, run, redaction, now);
            return Placed.Added;
        }

        var complete = run.State == ExportState.Complete;
        if (state != ExportState.Complete || (complete && redaction > rule))
        {
            Write(source, run, redaction, now);
            return state == run.State && !complete ? Placed.Same : Placed.Updated;
        }

        if (!complete || redaction < rule)
        {
            // Nothing of it is kept, so its file must not count as held: the machine may send a better copy of it later.
            return Placed.Same;
        }

        // The digest of the file that was looked at now, so that the machine does not send the same again.
        _db.Run("UPDATE run SET file = ?3 WHERE source = ?1 AND run = ?2 AND file IS NOT ?3", source, run.Run, run.File);
        return digest == run.Digest ? Placed.Same : KeepBeside(source, run, now);
    }

    private Placed KeepBeside(string source, StoreRun run, DateTimeOffset now)
    {
        _db.Run("INSERT OR IGNORE INTO conflict (source, run, digest, line, stored, packed) VALUES (?1, ?2, ?3, ?4, ?5, ?6)", source, run.Run, run.Digest, run.Line, now.ToUnixTimeMilliseconds(), run.Packed());
        return Placed.Conflict;
    }

    private void Write(string source, StoreRun run, int redaction, DateTimeOffset now) =>
        _db.Run(
            "INSERT OR REPLACE INTO run (source, run, started, line, state, file, digest, redaction, bytes, stored, packed) VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11)",
            source, run.Run, run.Started, run.Line, run.State, run.File, run.Digest, redaction, run.Bytes, now.ToUnixTimeMilliseconds(), run.Packed());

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

        WriteAhead();
    }

    /// <summary>The write-ahead log lets the Logs page read while a collection writes. It changes the file, so it comes after the look at
    /// whose file it is. SQLite does not wait for this one statement: with another program in the same moment it says "locked" at once,
    /// whatever wait is set (8 of 9301 first openings by four at once, 2027-01-02).</summary>
    private void WriteAhead()
    {
        for (var started = Stopwatch.GetTimestamp(); ; Thread.Sleep(Again))
        {
            try
            {
                _db.Run("PRAGMA journal_mode = WAL");
                return;
            }
            catch (SqliteException e) when (e.IsBusy && Stopwatch.GetElapsedTime(started) < BusyWait)
            {
                // The other one is done in a moment.
            }
        }
    }

    private bool Create()
    {
        // Under the write lock: another window may have made it while this one waited.
        if (Pragma("application_id") != 0)
        {
            return false;
        }

        // SQLite counts every change of the schema, so 0 is a file that never had a table.
        if (Pragma("schema_version") != 0 || Pragma("user_version") != 0)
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
            throw new StoreException($"the database was written by a newer version of AI OS Care (its format is {version}, this version reads {Version}); update AI OS Care on this PC");
        }
    }

    private long Pragma(string name) => _db.Query($"PRAGMA {name}", static row => row.Integer(0))[0];
}
