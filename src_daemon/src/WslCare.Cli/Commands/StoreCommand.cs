using System.Text.Json;

using WslCare.Core.Files;
using WslCare.Core.History;
using WslCare.Core.Hosting;
using WslCare.Core.Json;
using WslCare.Core.Store;

namespace WslCare.Cli.Commands;

/// <summary>
/// The <c>store</c> verbs (#285): the database of the runs of every machine, on the PC where VS Code runs. The extension carries the pages
/// from the machines to here; only this program opens the database.
/// </summary>
/// <remarks>Exit codes: 0 done; 2 the page, the folder or the backup cannot be used; 4 the database refused or could not be used, and trying again does not help; 75
/// another window wrote for longer than the wait, so try again later.</remarks>
internal static class StoreCommand
{
    /// <summary>A page and what a newer machine may add to it.</summary>
    private const int MaxInput = RunExport.MaxPageBytes + 1024 * 1024;

    /// <summary>How long a page may take to arrive: it can come straight from a machine over a slow line.</summary>
    private static readonly TimeSpan PageCeiling = TimeSpan.FromMinutes(2);

    /// <summary>How long a command waits for another window.</summary>
    private static readonly TimeSpan LockWait = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan ReachCeiling = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan CopyCeiling = TimeSpan.FromMinutes(15);

    /// <summary>Where OneDrive says that its folders are.</summary>
    private static readonly string[] SyncedFolders = ["OneDrive", "OneDriveConsumer", "OneDriveCommercial"];

    public static int Ask(Request.StoreRequest request, CliHost host, TextWriter stdout, TextWriter stderr) =>
        Using(stderr, () =>
        {
            using var store = Open(host).Store;
            var asked = store?.Request(request.Source) ?? new RunExportRequest(Core.SchemaVersion.Current, null, null, []);
            Output.Answer(stdout, JsonSerializer.Serialize(asked, WslCareJsonContext.Compact.RunExportRequest));
        });

    public static int Add(Request.StoreAdd request, CliHost host, TextWriter stdout, TextWriter stderr) =>
        Using(stderr, () =>
        {
            // Checked before anything is made on the disk.
            var page = Page(StdinList.Read(host.StandardInput(), MaxInput, PageCeiling));
            var place = Place(host);
            using var held = place.Lock(LockWait);
            var file = place.Read().Database;
            host.Files.CreateDirectory(host.Paths.Rules.Parent(file));
            using var store = HistoryStore.Open(file);
            Output.Answer(stdout, JsonSerializer.Serialize(store.Add(page, request.Name, host.Clock.GetUtcNow()), WslCareJsonContext.Compact.StoreAddReport));
        });

    public static int Status(CliHost host, TextWriter stdout, TextWriter stderr) =>
        Using(stderr, () =>
        {
            var (place, opened) = Open(host);
            using var store = opened;
            var report = new StoreStatusReport(Core.SchemaVersion.Current, place.Database, store is not null, HistoryStore.Length(place.Database), place.Old, store?.Sources() ?? [], StoreShare.Report(place.Share));
            Output.Answer(stdout, JsonSerializer.Serialize(report, WslCareJsonContext.Default.StoreStatusReport));
        });

    public static int Move(Request.StoreMove request, CliHost host, TextWriter stdout, TextWriter stderr) =>
        Using(stderr, () =>
        {
            var synced = SyncedFolders.Select(Environment.GetEnvironmentVariable).OfType<string>().Where(host.Paths.Rules.IsAbsolute);
            Output.Answer(stdout, JsonSerializer.Serialize(Files(host).Move(request.To, DriveOf, synced, host.Clock.GetUtcNow()), WslCareJsonContext.Default.StoreMoveReport));
        });

    public static int Discard(CliHost host, TextWriter stdout, TextWriter stderr) =>
        Using(stderr, () => Output.Answer(stdout, JsonSerializer.Serialize(Files(host).Discard(), WslCareJsonContext.Default.StoreDiscardReport)));

    public static int Merge(Request.StoreMerge request, CliHost host, TextWriter stdout, TextWriter stderr) =>
        Using(stderr, () => Output.Answer(stdout, JsonSerializer.Serialize(Files(host).Merge(request.From, host.Clock.GetUtcNow()), WslCareJsonContext.Default.StoreMergeReport)));

    public static int Share(Request.StoreShareWith request, CliHost host, TextWriter stdout, TextWriter stderr) =>
        Using(stderr, () => Output.Answer(stdout, JsonSerializer.Serialize(Within(ReachCeiling, () => Shared(host).Set(request.To)), WslCareJsonContext.Default.StoreShareReport)));

    public static int Copy(CliHost host, TextWriter stdout, TextWriter stderr) =>
        Using(stderr, () =>
        {
            // A network folder that is off can take minutes to say so, and the person is told before that.
            if (Place(host).Read().Share?.Folder is { } folder)
            {
                Within(ReachCeiling, () => host.Files.DirectoryExists(folder));
            }

            var report = Within(CopyCeiling, () => Shared(host).Copy(Environment.MachineName, host.Clock.GetUtcNow()));
            Output.Answer(stdout, JsonSerializer.Serialize(report, WslCareJsonContext.Default.StoreCopyReport));
        });

    public static int Read(Request.StoreRead request, CliHost host, TextWriter stdout, TextWriter stderr)
    {
        var answer = (int)ExitCode.Ok;
        var opened = Using(stderr, () =>
        {
            using var store = request.Shared ? Open(Place(host).Read().Share?.Database ?? string.Empty) : Open(host).Store;
            if (store?.Sources().Any(s => s.Id == request.Source) is not true)
            {
                throw new StoreInputException("no runs of this machine were collected");
            }

            var records = new StoredRunRecords(store, request.Source);
            answer = request.Inner switch
            {
                Request.Logs logs => LogsCommand.Logs(logs, records, host, stdout, stderr),
                Request.Runs runs => LogsCommand.Runs(runs, records, host, stdout, stderr),
                Request.RunsShow show => LogsCommand.Show(show, RunShow.Collected(records, show.RunId), stdout, stderr),
                _ => throw new System.Diagnostics.UnreachableException("store read answers these three"),
            };
        });
        return opened == (int)ExitCode.Ok ? answer : opened;
    }

    private static StoreShare Shared(CliHost host) => new(host.Paths, host.Files, Place(host), LockWait);

    /// <summary>A call to a network folder cannot be cancelled. So it runs beside, and when its time is over the command ends, and its locks
    /// end with the process.</summary>
    internal static T Within<T>(TimeSpan ceiling, Func<T> work)
    {
        try
        {
            return Task.Run(work).WaitAsync(ceiling).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            throw new IOException($"the shared folder did not answer within {ceiling.TotalSeconds} s");
        }
    }

    private static StorePlace Place(CliHost host) => new(host.Paths, host.Files);

    private static StoreFiles Files(CliHost host) => new(host.Paths, host.Files, Place(host), LockWait);

    private static DriveType DriveOf(string path)
    {
        try
        {
            return new DriveInfo(path).DriveType;
        }
        catch (Exception e) when (e is ArgumentException or IOException)
        {
            return DriveType.Unknown;
        }
    }

    /// <summary>The database to read with the place it was found by, or no database when there is none yet. Asked twice, because a reader takes
    /// no lock: the file may have moved away since the first answer.</summary>
    private static (StorePlaceFile Place, HistoryStore? Store) Open(CliHost host)
    {
        var place = Place(host).Read();
        if (Open(place.Database) is { } store)
        {
            return (place, store);
        }

        place = Place(host).Read();
        return (place, Open(place.Database));
    }

    private static HistoryStore? Open(string file)
    {
        try
        {
            return file.Length > 0 && HistoryStore.Length(file) > 0 ? HistoryStore.OpenToRead(file) : null;
        }
        catch (SqliteException) when (HistoryStore.Length(file) == 0)
        {
            return null;
        }
    }

    private static StorePage Page(FileReadResult read)
    {
        try
        {
            return read is FileReadResult.Content content
                ? StorePage.Of(JsonSerializer.Deserialize(content.Bytes, WslCareJsonContext.Default.RunExportPage))
                : throw new PageException($"it {(read as FileReadResult.Unreadable)?.Reason}; collect from this machine again");
        }
        catch (JsonException)
        {
            return StorePage.Of(null);
        }
    }

    private static int Using(TextWriter stderr, Action work)
    {
        try
        {
            work();
            return (int)ExitCode.Ok;
        }
        catch (SqliteException e) when (e.IsBusy)
        {
            Output.Note(stderr, "the database of collected runs is in use by another window; nothing was stored, try again");
            return (int)ExitCode.Busy;
        }
        catch (StoreBusyException e)
        {
            Output.Note(stderr, e.Message);
            return (int)ExitCode.Busy;
        }
        catch (StoreInputException e)
        {
            Output.Note(stderr, e.Message);
            return (int)ExitCode.Usage;
        }
        catch (Exception e) when (e is StoreException or SqliteException or IOException or UnauthorizedAccessException or DllNotFoundException)
        {
            Output.Note(stderr, $"the database of collected runs: {e.Message}");
            return (int)ExitCode.RecordsUnreadable;
        }
    }
}
