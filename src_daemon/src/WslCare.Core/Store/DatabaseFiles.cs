using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;

namespace WslCare.Core.Store;

/// <summary>A database is up to three files: SQLite puts a log and its index beside it. They are copied and deleted together.</summary>
internal sealed class DatabaseFiles(PathRules rules, IFileSystem files)
{
    public const string Action = "store";

    /// <summary>It holds rows that are not in the database file yet.</summary>
    public const string Log = "-wal";
    private const string LogIndex = "-shm";

    public static string[] WithParts(string database) => [database, database + Log, database + LogIndex];

    /// <summary>A copy in the program's own folder, with its log: the original may be on a network drive or read-only, and nothing is ever
    /// written beside it.</summary>
    public void CopyIn(string from, string copy)
    {
        (long, DateTime)[] State() => [.. new[] { from, from + Log }.Select(file => new FileInfo(file)).Select(info => info.Exists ? (info.Length, info.LastWriteTimeUtc) : default)];

        // What a stopped command left.
        DeleteAll(copy);
        var before = State();
        foreach (var part in new[] { string.Empty, Log }.Where(part => files.FileExists(from + part)))
        {
            Done(files.CopyFile(from + part, copy + part, new DeletionScope(rules.Parent(copy), Action)));
        }

        if (!files.FileExists(copy) || !files.FileExists(from))
        {
            // Not "empty": a network folder that stops answering must not look like a database without runs.
            throw new IOException($"{from} is not there, or its folder stopped answering");
        }

        if (HistoryStore.Length(copy) == 0)
        {
            // SQLite would make a new database of it.
            throw new StoreInputException($"{from} is empty");
        }

        if (!State().SequenceEqual(before))
        {
            throw new StoreInputException($"{from} changed while it was copied; another program writes it, try again");
        }
    }

    /// <summary>Opens a copy that is whole and of this program.</summary>
    /// <param name="name">What the person knows it by.</param>
    public static HistoryStore Checked(string copy, string name)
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
            throw new StoreInputException($"{name} cannot be used: {e.Message}");
        }
    }

    /// <summary>Deletes a database with what SQLite put beside it; how large it was.</summary>
    public long DeleteAll(string database)
    {
        var bytes = 0L;
        foreach (var file in WithParts(database).Where(files.FileExists))
        {
            bytes += HistoryStore.Length(file);
            Done(files.DeleteFile(file, new DeletionScope(rules.Parent(file), Action)));
        }

        return bytes;
    }

    /// <summary>For a copy that is not needed any more. It is no reason to report finished work as failed; the next one deletes it.</summary>
    public void DeleteLater(string database)
    {
        try
        {
            DeleteAll(database);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A virus scanner has it open.
        }
    }

    public static void Done(DeletionVerdict verdict)
    {
        if (verdict is DeletionVerdict.Refused refused)
        {
            throw new StoreException(refused.Reason);
        }
    }
}
