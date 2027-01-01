using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

using WslCare.Core.Actions.Engine;
using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;
using WslCare.Core.Json;

namespace WslCare.Core.Store;

/// <summary><c>store.json</c>: which file is this user's database of collected runs.</summary>
/// <param name="Old">The databases that were in use before and are still there: nothing else is ever offered for removal.</param>
/// <param name="Share">Absent until a shared folder was named once.</param>
public sealed record StorePlaceFile(
    int SchemaVersion,
    string Database,
    IReadOnlyList<string> Old,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StoreShareState? Share = null);

/// <summary>What this PC knows about the folder that it shares with other PCs.</summary>
/// <param name="Pc">The id of this PC in the folder. It stays when sharing is switched off and on.</param>
/// <param name="Folder">Absent while sharing is off.</param>
/// <param name="Part">The name of the last part that this PC published.</param>
/// <param name="Pending">The name of a part that is being published, or was when the program stopped.</param>
/// <param name="Database">The local copy of the shared database.</param>
/// <param name="Copied">When the last whole copy was done.</param>
/// <param name="Before">The folders that were in use before. Without them this PC would not know its own parts there.</param>
public sealed record StoreShareState(
    string Pc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Folder = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Part = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Pending = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Database = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? Copied = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<StoreShareFolder>? Before = null);

/// <summary>What this PC published in a folder that it does not use now, and under which id: a copied disk gets a new one in the folder where the two meet.</summary>
public sealed record StoreShareFolder(
    string Folder,
    string Pc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Part,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Pending);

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
    public IDisposable Lock(TimeSpan wait) => Lock("store.lock", "the database of collected runs is in use by another window; nothing was changed, try again", wait);

    /// <summary>Held for a whole copy to the shared folder, which takes minutes, so nobody waits for it. Taken before <see cref="Lock(TimeSpan)"/>,
    /// never after it.</summary>
    /// <exception cref="StoreBusyException">A copy runs.</exception>
    internal IDisposable LockShare() => Lock("share.lock", "a copy to the shared folder is running; try again when it is done", TimeSpan.Zero);

    private IDisposable Lock(string name, string busy, TimeSpan wait)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            if (files.TryLockExclusive(Own(name)) is ExclusiveLock.Held held)
            {
                return held.Handle;
            }

            if (waited.Elapsed >= wait)
            {
                throw new StoreBusyException(busy);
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
                && (place.Share is not { } share || (Guid.TryParseExact(share.Pc, "D", out _) && new[] { share.Folder, share.Database }.All(path => path is null || paths.Rules.IsAbsolute(path))))
                ? place
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
