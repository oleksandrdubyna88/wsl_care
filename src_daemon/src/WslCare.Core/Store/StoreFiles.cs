using System.Globalization;
using System.Text.Json.Serialization;

using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;

namespace WslCare.Core.Store;

/// <summary>What the caller gave cannot be used; the database is well and nothing was changed.</summary>
public class StoreInputException(string message) : Exception(message);

/// <summary>A move (<c>store move</c>).</summary>
/// <param name="Bytes">The size of the new file; 0 when there was no database yet.</param>
public sealed record StoreMoveReport(int SchemaVersion, string From, string To, long Bytes);

/// <summary>The old databases that were removed (<c>store discard</c>).</summary>
public sealed record StoreDiscardReport(int SchemaVersion, IReadOnlyList<string> Removed, long Bytes);

/// <summary>What a backup brought (<c>store merge</c>).</summary>
/// <param name="SetAside">The damaged database that was in use before; absent when it was well.</param>
public sealed record StoreMergeReport(
    int SchemaVersion,
    int Added,
    int Updated,
    int Same,
    int Conflicts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SetAside);

/// <summary>The database as a file: its move to another folder, the removal of the old one, and a backup that is merged in (#285).</summary>
/// <remarks>Every method holds the lock of <see cref="StorePlace"/> for its whole work.</remarks>
public sealed class StoreFiles(IHostPaths paths, IFileSystem files, StorePlace place, TimeSpan wait)
{
    private const string Action = "store";

    /// <summary>What SQLite puts beside a database. The log is read with it.</summary>
    private const string Log = "-wal";
    private const string LogIndex = "-shm";

    private PathRules Rules => paths.Rules;

    /// <summary>Copies the database into the folder <paramref name="to"/>, checks the copy and uses it from then on. The old file stays.</summary>
    /// <param name="driveOf">The kind of the drive that holds a path.</param>
    /// <param name="synced">The folders that a cloud program keeps in step.</param>
    public StoreMoveReport Move(string to, Func<string, DriveType> driveOf, IEnumerable<string> synced, DateTimeOffset now)
    {
        using var held = place.Lock(wait);
        var old = place.Read();
        if (Refusal(old.Database, to, driveOf, synced) is { } refusal)
        {
            throw new StoreInputException(refusal);
        }

        var size = HistoryStore.Length(old.Database) + HistoryStore.Length(old.Database + Log);
        if (Existing(to) is { } above && files.MeasureVolume(above) is VolumeReadResult.Measured volume && volume.AvailableBytes < size + (size / 10))
        {
            throw new StoreInputException($"the drive of {to} has {volume.AvailableBytes} bytes free, and the database has {size}");
        }

        files.CreateDirectory(to);
        var database = FreeName(to, now);
        if (size > 0)
        {
            Copy(old.Database, database);
        }

        place.Write(old with { Database = database, Old = size > 0 ? [.. old.Old, old.Database] : old.Old });
        return new StoreMoveReport(Core.SchemaVersion.Current, old.Database, database, HistoryStore.Length(database));
    }

    /// <summary>Removes the databases that were in use before, and their folders when nothing else is in them.</summary>
    public StoreDiscardReport Discard()
    {
        using var held = place.Lock(wait);
        var known = place.Read();
        var (removed, bytes) = (new List<string>(), 0L);
        foreach (var database in known.Old)
        {
            bytes += Delete(database);
            removed.Add(database);
            place.Write(known with { Old = [.. known.Old.Except(removed)] });
            RemoveEmpty(Rules.Parent(database));
        }

        return new StoreDiscardReport(Core.SchemaVersion.Current, removed, bytes);
    }

    /// <summary>Takes the runs of a backup in. What the database has already is never lost to it.</summary>
    public StoreMergeReport Merge(string from, DateTimeOffset now)
    {
        using var held = place.Lock(wait);
        var known = place.Read();
        if (!Rules.IsAbsolute(from) || HistoryStore.Length(from) == 0 || Rules.PathEquals(Real(from), Real(known.Database)))
        {
            throw new StoreInputException("the backup must be the full path of another database file");
        }

        var folder = Rules.Parent(known.Database);
        files.CreateDirectory(folder);
        var copy = Rules.Join(folder, $"merge-{Guid.NewGuid():N}.tmp");
        try
        {
            // A copy on this PC, with its log: the backup may be on a network drive or read-only, and nothing is ever written beside it.
            foreach (var part in new[] { string.Empty, Log }.Where(part => files.FileExists(from + part)))
            {
                Done(files.CopyFile(from + part, copy + part, new DeletionScope(folder, Action)));
            }

            using var backup = Checked(copy, from);
            return Into(known, backup, now);
        }
        finally
        {
            Delete(copy);
        }
    }

    private StoreMergeReport Into(StorePlaceFile known, HistoryStore backup, DateTimeOffset now)
    {
        try
        {
            using var store = HistoryStore.Open(known.Database);
            return store.Merge(backup, now);
        }
        catch (SqliteException e) when (e.IsDamaged)
        {
            // The backup was checked just now, so it is the database in use. It stays as it is, and a new one takes its place.
            var database = FreeName(Rules.Parent(known.Database), now);
            StoreMergeReport merged;
            using (var fresh = HistoryStore.Open(database))
            {
                merged = fresh.Merge(backup, now);
            }

            place.Write(known with { Database = database, Old = [.. known.Old, known.Database] });
            return merged with { SetAside = known.Database };
        }
    }

    private static HistoryStore Checked(string copy, string name)
    {
        HistoryStore? store = null;
        try
        {
            store = HistoryStore.Open(copy);
            store.Check();
            return store;
        }
        catch (Exception e) when (e is StoreException or SqliteException { IsDamaged: true })
        {
            store?.Dispose();
            throw new StoreInputException($"{name} cannot be merged: {e.Message}");
        }
    }

    private string? Refusal(string database, string to, Func<string, DriveType> driveOf, IEnumerable<string> synced) =>
        !Rules.IsAbsolute(to) ? "the folder must be a full path"
        : to.StartsWith(@"\\", StringComparison.Ordinal) || driveOf(to) == DriveType.Network ? "a database that is in use does not work on a network drive; the shared folder is for that"
        : synced.Any(folder => Rules.IsSameOrUnder(Real(to), Real(folder))) ? "a cloud program copies this folder while the database is written, and that damages it"
        : Rules.PathEquals(Real(to), Real(Rules.Parent(database))) ? "the database is in this folder already"
        : null;

    private static void Copy(string from, string to)
    {
        using var old = HistoryStore.Open(from);
        old.CopyTo(to);
        using var copy = HistoryStore.OpenToRead(to);
        copy.Check();
        if (!copy.Counts().SequenceEqual(old.Counts()))
        {
            throw new StoreException("the copy does not hold the same runs; the old database stays in use");
        }
    }

    /// <summary>A name that no file has, also none that a stopped move left.</summary>
    private string FreeName(string folder, DateTimeOffset now)
    {
        var plain = Rules.Join(folder, HistoryStore.FileName);
        return files.FileExists(plain) ? Rules.Join(folder, string.Create(CultureInfo.InvariantCulture, $"history-{now.UtcDateTime:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}.db")) : plain;
    }

    /// <summary>Deletes a database with what SQLite put beside it; how large it was.</summary>
    private long Delete(string database)
    {
        var bytes = 0L;
        foreach (var file in new[] { database, database + Log, database + LogIndex }.Where(files.FileExists))
        {
            bytes += HistoryStore.Length(file);
            Done(files.DeleteFile(file, new DeletionScope(Rules.Parent(file), Action)));
        }

        return bytes;
    }

    private static void Done(DeletionVerdict verdict)
    {
        if (verdict is DeletionVerdict.Refused refused)
        {
            throw new StoreException(refused.Reason);
        }
    }

    private void RemoveEmpty(string folder)
    {
        try
        {
            _ = files.DeleteEmptyDirectory(folder, new DeletionScope(Rules.Parent(folder), Action));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Something else is in it, so it stays.
        }
    }

    /// <summary>The nearest folder that is there: <paramref name="folder"/> or one above it.</summary>
    private string? Existing(string folder)
    {
        while (!files.DirectoryExists(folder) && !Rules.IsRoot(folder))
        {
            folder = Rules.Parent(folder);
        }

        return files.DirectoryExists(folder) ? folder : null;
    }

    private string Real(string path) => files.ResolvePath(path) is RealPathResult.Resolved real ? real.Path : path;
}
