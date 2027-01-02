using System.Globalization;
using System.Text.RegularExpressions;

using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;

namespace WslCare.Core.Store;

/// <summary>How long a command of the shared folder waits.</summary>
/// <param name="Lock">For another window that works on the PC's database.</param>
/// <param name="Reach">For the folder to answer at all: a network folder that is off can take minutes to say so.</param>
/// <param name="Work">For everything after that.</param>
public sealed record StoreShareWaits(TimeSpan Lock, TimeSpan Reach, TimeSpan Work);

/// <summary>
/// The folder that several PCs share (#285): each PC keeps a part of its own there, and the one database in it is built from the parts.
/// </summary>
/// <remarks>A part is always a whole copy of the PC's database, and the PC keeps that database. So nothing in the folder is ever the only
/// place of a run, and whatever goes wrong there, the next copy of each PC makes it right again.</remarks>
public sealed partial class StoreShare(IHostPaths paths, IFileSystem files, StorePlace place, StoreShareWaits waits)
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
        if (folder is null)
        {
            using var only = place.LockShare();
            return place.Read().Share is null ? Report(null) : Use(null, null);
        }

        if (!Rules.IsAbsolute(folder))
        {
            throw new StoreInputException("the folder must be a full path");
        }

        return Alone(reached =>
        {
            Reach(folder);
            var root = Real(Root(folder));
            reached();
            return Use(folder, root);
        });
    }

    /// <param name="root">What the program uses in the folder, with every link followed.</param>
    private StoreShareReport Use(string? folder, string? root)
    {
        string? before = null;
        var state = Change((share, database) =>
        {
            RefuseInside(database, root);
            if (share.Folder == folder || (share.Folder is not null && folder is not null && Rules.PathEquals(share.Folder, folder)))
            {
                return share;
            }

            // The local copy shows the PCs of the folder before. What was published there is kept for the day when it is chosen again.
            before = share.Database;
            List<StoreShareFolder> known = [.. share.Before ?? [], .. share.Folder is null ? [] : new[] { new StoreShareFolder(share.Folder, share.Pc, share.Part, share.Pending) }];
            var again = folder is null ? null : known.Find(one => Rules.PathEquals(one.Folder, folder));
            return share with { Folder = folder, Pc = again?.Pc ?? share.Pc, Part = again?.Part, Pending = again?.Pending, Database = null, Copied = null, Before = [.. known.Where(one => one != again)] };
        });
        if (before is not null)
        {
            _databases.DeleteLater(before);
        }

        return Report(state);
    }

    /// <summary>Publishes this PC's runs and builds the shared database from the parts of all PCs.</summary>
    /// <param name="name">The name of this PC for the others.</param>
    public StoreCopyReport Copy(string name, DateTimeOffset now) => Alone(reached =>
    {
        if (place.Read().Share is not { Folder: { } folder } state)
        {
            throw new StoreInputException("no shared folder is chosen; store share --to <folder> names it");
        }

        Reach(folder);
        var real = Real(Root(folder));
        reached();
        RefuseInside(place.Read().Database, real);
        if (state.Pending is { } stopped)
        {
            _databases.DeleteLater(Rules.Join(Root(folder), "parts", state.Pc, stopped + Writing));
        }

        try
        {
            state = Publish(Root(folder), real, OwnOrNew(Root(folder), state), name);
            var before = state.Database;
            var parts = Listed(Root(folder), state);
            string? notReplaced = null;
            if (parts.Count > 0)
            {
                var built = Build(Root(folder), state, parts, now);
                Change((share, _) => share with { Database = built });
                if (before is not null)
                {
                    _databases.DeleteLater(before);
                }

                notReplaced = Offer(built, folder, state.Pc);
            }

            // Only now: when the shared database could not be written, the copy stays due, for every window of the extension.
            state = Change((share, _) => notReplaced is null ? share with { Copied = now } : share);
            return new StoreCopyReport(Core.SchemaVersion.Current, Shared(folder), notReplaced, Report(state));
        }
        finally
        {
            _databases.DeleteLater(Staging);
        }
    });

    /// <summary>Runs the work with the lock of the folder, and ends the command when the folder does not answer. A call to a network folder
    /// cannot be cancelled, so the work runs beside and keeps the lock for as long as it goes on, at most until the process ends.</summary>
    /// <param name="work">It says when the folder has answered.</param>
    private T Alone<T>(Func<Action, T> work)
    {
        var only = place.LockShare();
        var reached = new TaskCompletionSource();
        var running = Task.Run(() =>
        {
            using (only)
            {
                return work(reached.SetResult);
            }
        });
        Within(Task.WhenAny(running, reached.Task), waits.Reach, "the shared folder did not answer");
        Within(running, waits.Work, "the shared folder is too slow: the work in it was not done");
        return running.GetAwaiter().GetResult();
    }

    private static void Within(Task task, TimeSpan wait, string problem)
    {
        try
        {
            task.WaitAsync(wait).GetAwaiter().GetResult();
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            throw new IOException($"{problem} within {wait}");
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
        if (Parts(root, state.Pc) is not [.., var newest] || string.CompareOrdinal(newest, state.Part) < 0)
        {
            return state;
        }

        // At once: a later failure must not make the part of a stopped copy look like another PC's.
        return newest == state.Part || newest == state.Pending
            ? Change((share, _) => share with { Part = newest, Pending = newest == share.Pending ? null : share.Pending })
            : Change((share, _) => share with { Pc = NewId(), Part = null, Pending = null });
    }

    /// <param name="real"><paramref name="root"/> with every link followed.</param>
    private StoreShareState Publish(string root, string real, StoreShareState state, string name)
    {
        var folder = Rules.Join(root, "parts", state.Pc);
        var part = string.Create(CultureInfo.InvariantCulture, $"{Number(Last(state)) + 1:D8}-{Guid.NewGuid().ToString("N")[..8]}.db");
        _databases.DeleteAll(Staging);
        using (place.Lock(waits.Lock))
        {
            // Once more: a move may have ended just now.
            var known = place.Read();
            RefuseInside(known.Database, real);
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

        Upload(Staging, Rules.Join(folder, part), root);

        // The part before it stays, because another PC may be copying it now. So does everything newer than that: it may be the part of a
        // copied disk that has no id of its own yet. A file with any other name is the person's.
        foreach (var old in files.ListFiles(folder).Where(file => Path.GetFileName(file) is var old && PartName().IsMatch(old) && string.CompareOrdinal(old, state.Part) < 0))
        {
            _databases.DeleteLater(old);
        }

        return Change((share, _) => share with { Part = part, Pending = null });
    }

    /// <summary>The newest part of every PC. A network folder that is away for a moment lists nothing, or less than it has, and gives no error;
    /// a database from such a list would lose runs. So a part that is known to be there, this PC's own if it has one, must still be listed
    /// after everything else was.</summary>
    /// <returns>Nothing when no PC has a run yet.</returns>
    private IReadOnlyList<(string Pc, string Part)> Listed(string root, StoreShareState state)
    {
        var parts = files.ListDirectories(Rules.Join(root, "parts")).Select(path => Path.GetFileName(path)).Where(id => Guid.TryParseExact(id, "D", out _))
            .Select(pc => (Pc: pc, Parts: Parts(root, pc))).Where(listed => listed.Parts.Count > 0).Select(listed => (listed.Pc, Part: listed.Parts[^1])).ToList();
        if (parts.Count == 0 && state is { Part: null, Database: null })
        {
            return parts;
        }

        var there = state.Part is { } own ? (state.Pc, Part: own) : parts.FirstOrDefault();
        return there.Pc is not null && parts.Any(listed => listed.Pc == there.Pc) && Parts(root, there.Pc).Contains(there.Part)
            ? parts
            : throw new IOException("the shared folder did not list a part that is there, so its list is not whole");
    }

    /// <summary>The shared database, new from all parts. A part that cannot be used leaves its PC in the list with the reason; a folder that
    /// stops answering ends the copy, and the database before stays.</summary>
    private string Build(string root, StoreShareState state, IReadOnlyList<(string Pc, string Part)> parts, DateTimeOffset now)
    {
        // Two names take turns, so a build that was stopped leaves nothing that stays. The folder of the database is the person's: another
        // file could have such a name there.
        var names = new[] { "shared-a.db", "shared-b.db" }.Select(place.Own).ToList();
        var built = names.First(name => state.Database is null || !Rules.PathEquals(name, state.Database));
        var known = Report(state).Pcs.ToDictionary(pc => pc.Id, pc => pc.Name);
        _databases.DeleteAll(built);
        using var shared = HistoryStore.Open(built);
        foreach (var (pc, newest) in parts)
        {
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
        files.CreateDirectory(Rules.Parent(to));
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
    /// <param name="change">Gets the path of the database in use too.</param>
    private StoreShareState Change(Func<StoreShareState, string, StoreShareState> change)
    {
        using var held = place.Lock(waits.Lock);
        var known = place.Read();
        var share = change(known.Share ?? new StoreShareState(NewId()), known.Database);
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

    /// <summary>The shared database would be written over the one in use.</summary>
    private void RefuseInside(string database, string? root)
    {
        if (root is not null && Rules.IsSameOrUnder(Real(database), root))
        {
            throw new StoreInputException("the database in use is in this folder; the shared one is another file");
        }
    }

    /// <summary>The names of the whole parts of a PC, the newest last.</summary>
    private IReadOnlyList<string> Parts(string root, string pc) =>
        [.. files.ListFiles(Rules.Join(root, "parts", pc)).Select(path => Path.GetFileName(path)).Where(name => PartName().IsMatch(name) && !name.EndsWith(Writing, StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    private static string Last(StoreShareState state) => string.CompareOrdinal(state.Part, state.Pending) > 0 ? state.Part! : state.Pending ?? string.Empty;

    private static int Number(string part) => part.Length > 0 ? int.Parse(part.AsSpan(0, 8), NumberStyles.None, CultureInfo.InvariantCulture) : 0;

    /// <summary>A part, whole or while it is written.</summary>
    [GeneratedRegex(@"^[0-9]{8}-[0-9a-f]{8}\.db(\.tmp)?\z")]
    private static partial Regex PartName();

    private static string NewId() => Guid.NewGuid().ToString("D");

    private string Root(string folder) => RootIn(Rules, folder);

    /// <summary>What the program uses in a shared folder.</summary>
    internal static string RootIn(PathRules rules, string folder) => rules.Join(folder, "wsl-care");

    private string Shared(string folder) => Rules.Join(Root(folder), HistoryStore.FileName);

    private string Real(string path) => files.ResolvePath(path) is RealPathResult.Resolved real ? real.Path : path;
}
