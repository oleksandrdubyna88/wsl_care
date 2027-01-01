using System.Globalization;

using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;

namespace WslCare.Core.Store;

/// <summary>
/// The folder that several PCs share (#285): each PC keeps a part of its own there, and the one database in it is built from the parts.
/// </summary>
/// <remarks>A part is always a whole copy of the PC's database, and the PC keeps that database. So nothing in the folder is ever the only
/// place of a run, and whatever goes wrong there, the next copy of each PC makes it right again.</remarks>
/// <param name="wait">How long to wait for another window that works on the PC's database.</param>
public sealed class StoreShare(IHostPaths paths, IFileSystem files, StorePlace place, TimeSpan wait)
{
    private const string Writing = ".tmp";

    private readonly DatabaseFiles _databases = new(paths.Rules, files);

    private PathRules Rules => paths.Rules;

    /// <summary>For this PC's part, a part of another PC and the finished database, one after the other.</summary>
    private string Staging => place.Own("share.tmp");

    /// <summary>Names the folder, or switches sharing off. Nothing in the folder is touched.</summary>
    /// <param name="folder"><c>null</c> switches it off.</param>
    public StoreShareReport Set(string? folder)
    {
        using var only = place.LockShare();
        if (folder is not null && !Rules.IsAbsolute(folder))
        {
            throw new StoreInputException("the folder must be a full path");
        }

        if (folder is not null)
        {
            Reach(folder);
        }

        var database = Real(place.Read().Database);
        if (folder is not null && Rules.IsSameOrUnder(database, Real(Root(folder))))
        {
            throw new StoreInputException("the database in use is in this folder; the shared one is another file");
        }

        string? before = null;
        var state = Change(share =>
        {
            if (share.Folder == folder)
            {
                return share;
            }

            // The local copy shows the PCs of the folder before.
            before = share.Database;
            return share with { Folder = folder, Database = null, Copied = null };
        });
        if (before is not null)
        {
            _databases.DeleteLater(before);
        }

        return Report(state);
    }

    /// <summary>Publishes this PC's runs and builds the shared database from the parts of all PCs.</summary>
    /// <param name="name">The name of this PC for the others.</param>
    public StoreCopyReport Copy(string name, DateTimeOffset now)
    {
        using var only = place.LockShare();
        if (place.Read().Share is not { Folder: { } folder } state)
        {
            throw new StoreInputException("no shared folder is chosen; store share --to names it");
        }

        Reach(folder);
        try
        {
            state = Publish(Root(folder), OwnOrNew(Root(folder), state), name);
            var (built, before) = (Build(Root(folder), state, now), state.Database);
            state = Change(share => share with { Database = built, Copied = now });
            if (before is not null)
            {
                _databases.DeleteLater(before);
            }

            return new StoreCopyReport(Core.SchemaVersion.Current, Shared(folder), Offer(built, folder, state.Pc), Report(state));
        }
        finally
        {
            _databases.DeleteLater(Staging);
        }
    }

    /// <summary>What <c>store status</c> says. It reads the local copy only, so it answers at once when the folder does not.</summary>
    public static StoreShareReport Report(StoreShareState? state)
    {
        IReadOnlyList<StorePc> pcs = [];
        if (state is { Folder: not null, Database: { } database } && HistoryStore.Length(database) > 0)
        {
            try
            {
                using var shared = HistoryStore.OpenToRead(database);
                pcs = shared.Pcs();
            }
            catch (Exception e) when (e is StoreException or SqliteException)
            {
                // The next copy builds it again; the PC's own database is what the status is about.
            }
        }

        return new StoreShareReport(state?.Folder, state?.Pc, state?.Copied, pcs);
    }

    /// <summary>A copied disk has the same id and the same state. The one of the two that finds a newer part than its own takes a new id and
    /// publishes everything under it.</summary>
    private StoreShareState OwnOrNew(string root, StoreShareState state)
    {
        if (Parts(root, state.Pc) is not [.., var newest] || string.CompareOrdinal(newest, Last(state)) < 0)
        {
            return state;
        }

        // At once: a later failure must not make the part of a stopped copy look like another PC's.
        return newest == state.Part || newest == state.Pending
            ? Change(share => share with { Part = newest, Pending = null })
            : Change(share => share with { Pc = NewId(), Part = null, Pending = null });
    }

    private StoreShareState Publish(string root, StoreShareState state, string name)
    {
        var folder = Rules.Join(root, "parts", state.Pc);
        var part = string.Create(CultureInfo.InvariantCulture, $"{Number(Last(state)) + 1:D8}-{Guid.NewGuid().ToString("N")[..8]}.db");
        _databases.DeleteAll(Staging);
        using (place.Lock(wait))
        {
            var known = place.Read();
            if (HistoryStore.Length(known.Database) == 0)
            {
                // Nothing was collected here yet; the runs of the others are still of use.
                return state;
            }

            using var store = HistoryStore.Open(known.Database);
            store.BelongsTo(state.Pc, name);
            store.CopyTo(Staging);
            place.Write(known with { Share = known.Share! with { Pending = part } });
        }

        files.CreateDirectory(folder);
        Upload(Staging, Rules.Join(folder, part), root);

        // The part before it stays, because another PC may be copying it now. So does everything newer than that: it may be the part of a
        // copied disk that has no id of its own yet.
        foreach (var old in files.ListFiles(folder).Where(file => string.CompareOrdinal(Path.GetFileName(file), state.Part) < 0))
        {
            _databases.DeleteLater(old);
        }

        return Change(share => share with { Part = part, Pending = null });
    }

    /// <summary>The shared database, new from all parts. A part that cannot be used leaves its PC in the list with the reason; a folder that
    /// stops answering ends the copy, and the database before stays.</summary>
    private string Build(string root, StoreShareState state, DateTimeOffset now)
    {
        // Two names take turns, so a build that was stopped leaves nothing that stays.
        var folder = Rules.Parent(place.Read().Database);
        var names = new[] { "shared-a.db", "shared-b.db" }.Select(name => Rules.Join(folder, name)).ToList();
        var built = names.First(name => state.Database is null || !Rules.PathEquals(name, state.Database));
        var known = Report(state).Pcs.ToDictionary(pc => pc.Id, pc => pc.Name);
        files.CreateDirectory(folder);
        _databases.DeleteAll(built);
        using var shared = HistoryStore.Open(built);
        foreach (var pc in files.ListDirectories(Rules.Join(root, "parts")).Select(path => Path.GetFileName(path)).Where(id => Guid.TryParseExact(id, "D", out _)))
        {
            if (Parts(root, pc) is not [.., var newest])
            {
                continue;
            }

            try
            {
                _databases.CopyIn(Rules.Join(root, "parts", pc, newest), Staging);
                using var part = DatabaseFiles.Checked(Staging, newest);
                shared.AddPart(pc, newest, part, now);
            }
            catch (StoreInputException e)
            {
                shared.AddProblem(pc, known.GetValueOrDefault(pc, pc), e.Message);
            }
        }

        return built;
    }

    /// <summary>Puts one plain file into the folder, for any program that reads SQLite.</summary>
    /// <returns>Why the file there is still the one before; <c>null</c> when it is new.</returns>
    private string? Offer(string built, string folder, string pc)
    {
        _databases.DeleteAll(Staging);
        using (var shared = HistoryStore.Open(built))
        {
            shared.CopyTo(Staging);
        }

        try
        {
            Upload(Staging, Shared(folder), Root(folder), pc);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }

    /// <summary>Writes under another name, reads it back, and only then gives it its own.</summary>
    /// <param name="writer">Keeps two PCs apart that write the same file.</param>
    private void Upload(string from, string to, string root, string writer = "")
    {
        var (scope, writing) = (new DeletionScope(root, DatabaseFiles.Action), $"{to}{(writer.Length > 0 ? "." : string.Empty)}{writer}{Writing}");
        _databases.DeleteAll(writing);
        try
        {
            DatabaseFiles.Done(files.CopyFile(from, writing, scope));
            if (files.HashFile(writing) != files.HashFile(from))
            {
                throw new IOException($"{to} did not arrive whole");
            }

            DatabaseFiles.Done(files.ReplaceFile(writing, to, scope));
        }
        catch
        {
            _databases.DeleteLater(writing);
            throw;
        }
    }

    /// <summary>Changes what this PC knows about the folder, and keeps what another command changed beside it.</summary>
    private StoreShareState Change(Func<StoreShareState, StoreShareState> change)
    {
        using var held = place.Lock(wait);
        var known = place.Read();
        var share = change(known.Share ?? new StoreShareState(NewId()));
        place.Write(known with { Share = share });
        return share;
    }

    private void Reach(string folder)
    {
        if (!files.DirectoryExists(folder))
        {
            throw new IOException($"there is no folder {folder}, or it does not answer");
        }
    }

    /// <summary>The names of the whole parts of a PC, the newest last.</summary>
    private IReadOnlyList<string> Parts(string root, string pc) =>
        [.. files.ListFiles(Rules.Join(root, "parts", pc)).Select(path => Path.GetFileName(path)).Where(name => name.EndsWith(".db", StringComparison.Ordinal) && Number(name) > 0).Order(StringComparer.Ordinal)];

    private static string Last(StoreShareState state) => string.CompareOrdinal(state.Part, state.Pending) > 0 ? state.Part! : state.Pending ?? string.Empty;

    private static int Number(string part) => part.Length > 8 && int.TryParse(part.AsSpan(0, 8), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static string NewId() => Guid.NewGuid().ToString("D");

    private string Root(string folder) => Rules.Join(folder, "wsl-care");

    private string Shared(string folder) => Rules.Join(Root(folder), HistoryStore.FileName);

    private string Real(string path) => files.ResolvePath(path) is RealPathResult.Resolved real ? real.Path : path;
}
