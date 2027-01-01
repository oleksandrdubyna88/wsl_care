using System.Runtime.InteropServices;
using System.Text;

namespace WslCare.Core.Store;

/// <summary>SQLite refused something. <paramref name="code"/> is its result code.</summary>
public sealed class SqliteException(int code, string message) : Exception($"{message} (SQLite {code})")
{
    public int Code { get; } = code;

    /// <summary>Another program held the database longer than the wait.</summary>
    public bool IsBusy => (Code & 0xff) == SqliteNative.Busy;

    /// <summary>The file is damaged, or is no database at all.</summary>
    public bool IsDamaged => (Code & 0xff) is SqliteNative.Corrupt or SqliteNative.NotADatabase;
}

/// <summary>One open database: statements with bound values, and nothing else. Used by one thread.</summary>
internal sealed class Sqlite : IDisposable
{
    private nint _db;

    private Sqlite(nint db) => _db = db;

    public static Sqlite Open(string file, bool readOnly, TimeSpan busyWait)
    {
        var code = SqliteNative.Open(file, out var handle, readOnly ? SqliteNative.OpenReadOnly : SqliteNative.OpenReadWriteCreate, 0);
        var db = new Sqlite(handle);
        try
        {
            db.Check(code);
            db.Check(SqliteNative.BusyTimeout(handle, (int)busyWait.TotalMilliseconds));
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    /// <summary>Runs one statement that answers no rows; the number of rows it changed.</summary>
    public int Run(string sql, params ReadOnlySpan<object?> values)
    {
        foreach (var _ in Query(sql, static _ => true, values))
        {
            // A PRAGMA may answer a row; it is of no interest here.
        }

        return SqliteNative.Changes(_db);
    }

    /// <summary>The rows of one statement, all read before the answer, so no statement stays open.</summary>
    public IReadOnlyList<T> Query<T>(string sql, Func<SqliteRow, T> read, params ReadOnlySpan<object?> values)
    {
        var text = Encoding.UTF8.GetBytes(sql);
        Check(SqliteNative.Prepare(_db, text, text.Length, out var statement, out _));
        try
        {
            for (var i = 0; i < values.Length; i++)
            {
                Check(Bind(statement, i + 1, values[i]));
            }

            var rows = new List<T>();
            int step;
            while ((step = SqliteNative.Step(statement)) == SqliteNative.Row)
            {
                rows.Add(read(new SqliteRow(statement)));
            }

            return step == SqliteNative.Done ? rows : throw Failed(step);
        }
        finally
        {
            _ = SqliteNative.Finalize(statement);
        }
    }

    /// <summary>Does <paramref name="work"/> whole or not at all. The write lock is taken at the start, so two writers wait and never meet
    /// in the middle.</summary>
    public T InTransaction<T>(Func<T> work)
    {
        Run("BEGIN IMMEDIATE");
        try
        {
            var result = work();
            Run("COMMIT");
            return result;
        }
        catch
        {
            RollBack();
            throw;
        }
    }

    public void Dispose()
    {
        var db = Interlocked.Exchange(ref _db, 0);
        if (db != 0)
        {
            _ = SqliteNative.Close(db);
        }
    }

    /// <summary>SQLite has already rolled back after some errors; the error that matters is the first one.</summary>
    private void RollBack()
    {
        try
        {
            Run("ROLLBACK");
        }
        catch (SqliteException)
        {
            // Nothing was open any more.
        }
    }

    private static int Bind(nint statement, int at, object? value) => value switch
    {
        null => SqliteNative.BindNull(statement, at),
        string text when Encoding.UTF8.GetBytes(text) is var bytes => SqliteNative.BindText(statement, at, bytes, bytes.Length, SqliteNative.Transient),
        byte[] bytes => SqliteNative.BindBlob(statement, at, bytes, bytes.Length, SqliteNative.Transient),
        long number => SqliteNative.BindInteger(statement, at, number),
        int number => SqliteNative.BindInteger(statement, at, number),
        _ => throw new ArgumentException($"a {value.GetType().Name} has no column type here", nameof(value)),
    };

    private void Check(int code)
    {
        if (code != SqliteNative.Ok)
        {
            throw Failed(code);
        }
    }

    private SqliteException Failed(int code) =>
        new(code, _db == 0 ? "the database could not be opened" : Marshal.PtrToStringUTF8(SqliteNative.ErrorMessage(_db)) ?? "no message");
}

/// <summary>The row a statement stands on; valid only inside the reader it is given to.</summary>
internal readonly ref struct SqliteRow(nint statement)
{
    private const int NullType = 5;

    private readonly nint _statement = statement;

    public bool IsNull(int at) => SqliteNative.ColumnType(_statement, at) == NullType;

    public long Integer(int at) => SqliteNative.ColumnInteger(_statement, at);

    public long? IntegerOrNull(int at) => IsNull(at) ? null : Integer(at);

    public string Text(int at) => Encoding.UTF8.GetString(Blob(at));

    public string? TextOrNull(int at) => IsNull(at) ? null : Text(at);

    public byte[] Blob(int at)
    {
        // The pointer first, the length second: SQLite's own order for a value it may convert.
        var from = SqliteNative.ColumnBlob(_statement, at);
        var bytes = new byte[SqliteNative.ColumnBytes(_statement, at)];
        if (bytes.Length > 0)
        {
            Marshal.Copy(from, bytes, 0, bytes.Length);
        }

        return bytes;
    }
}
