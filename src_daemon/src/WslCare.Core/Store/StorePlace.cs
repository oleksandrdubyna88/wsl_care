using System.Diagnostics;
using System.Text.Json;

using WslCare.Core.Actions.Engine;
using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;
using WslCare.Core.Json;

namespace WslCare.Core.Store;

/// <summary><c>store.json</c>: which file is this user's database of collected runs.</summary>
/// <param name="Old">The databases that were in use before and are still there: nothing else is ever offered for removal.</param>
public sealed record StorePlaceFile(int SchemaVersion, string Database, IReadOnlyList<string> Old);

/// <summary>Another window works on the database longer than the wait.</summary>
public sealed class StoreBusyException(string message) : Exception(message);

/// <summary>
/// Where the database is, and the one lock for everybody who changes it or its place (#285). Both are outside the folder of the database, so
/// whoever waited for the lock during a move reads the new path afterwards.
/// </summary>
/// <remarks>A database is never renamed and never replaced. A new one gets a name of its own, and one atomic write here puts it in use, so a
/// program that stops in the middle leaves the old one in use and at most a file that nobody opens.</remarks>
public sealed class StorePlace(IHostPaths paths, IFileSystem files)
{
    private static readonly TimeSpan RetryEvery = TimeSpan.FromMilliseconds(100);

    /// <summary>Windows: <c>%LOCALAPPDATA%\wsl-care</c>. Linux: <c>~/.local/share/wsl-care</c>. macOS: <c>~/Library/Application Support/wsl-care</c>.</summary>
    private string Root { get; } =
        paths.Side == HostSide.Windows ? paths.StateDirectory
        : OperatingSystem.IsMacOS() ? paths.Rules.Join(paths.Home, "Library", "Application Support", "wsl-care")
        : paths.Rules.Join(paths.Home, ".local", "share", "wsl-care");

    private string File => Own("store.json");

    /// <summary>A file in the program's own folder, where nobody else keeps anything.</summary>
    internal string Own(string name) => paths.Rules.Join(Root, name);

    /// <summary>The database in use and the ones that it replaced; the default until the first move.</summary>
    /// <exception cref="StoreException">The file is there and does not read: another database than the person's own is never guessed.</exception>
    public StorePlaceFile Read() => files.ReadRegularFile(File, RootFileCaps.State) switch
    {
        FileReadResult.Missing => new StorePlaceFile(Core.SchemaVersion.Current, paths.Rules.Join(Root, "history", HistoryStore.FileName), []),
        FileReadResult.Content content when Parse(content.Bytes) is { } place => place,
        FileReadResult.Unreadable unreadable => throw new StoreException($"{File} says where it is, and could not be read: {unreadable.Reason}"),
        _ => throw new StoreException($"{File} says where it is, and holds no path that can be used; repair or delete the file"),
    };

    /// <summary>Holds everybody else off until it is disposed. Read the place after it, never before.</summary>
    /// <exception cref="StoreBusyException">Another window held it for the whole <paramref name="wait"/>.</exception>
    public IDisposable Lock(TimeSpan wait)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            if (files.TryLockExclusive(Own("store.lock")) is ExclusiveLock.Held held)
            {
                return held.Handle;
            }

            if (waited.Elapsed >= wait)
            {
                throw new StoreBusyException("the database of collected runs is in use by another window; nothing was changed, try again");
            }

            Thread.Sleep(RetryEvery);
        }
    }

    /// <summary>The one step that changes which database is in use. Only under the lock.</summary>
    internal void Write(StorePlaceFile place)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(place, WslCareJsonContext.Default.StorePlaceFile);
        if (files.WriteFileAtomically(File, json, new DeletionScope(Root, "store-place")) is DeletionVerdict.Refused refused)
        {
            throw new StoreException(refused.Reason);
        }
    }

    private StorePlaceFile? Parse(byte[] json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, WslCareJsonContext.Default.StorePlaceFile) is { SchemaVersion: Core.SchemaVersion.Current, Database: { } database, Old: { } old } place
                && old.Append(database).All(file => file is not null && paths.Rules.IsAbsolute(file))
                ? place
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
