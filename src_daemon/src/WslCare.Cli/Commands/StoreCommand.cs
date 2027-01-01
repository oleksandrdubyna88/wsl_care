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
/// <remarks>Exit codes: 0 done; 2 the input is not a page, or a damaged one; 4 the database refused or could not be used, and trying again does not help; 75
/// another window wrote for longer than the wait, so try again later.</remarks>
internal static class StoreCommand
{
    /// <summary>A page and what a newer machine may add to it.</summary>
    private const int MaxInput = RunExport.MaxPageBytes + 1024 * 1024;

    /// <summary>How long a page may take to arrive: it can come straight from a machine over a slow line.</summary>
    private static readonly TimeSpan PageCeiling = TimeSpan.FromMinutes(2);

    public static int Ask(Request.StoreRequest request, CliHost host, TextWriter stdout, TextWriter stderr) =>
        Using(stderr, () =>
        {
            var file = File(host, request.Folder);
            using var store = Length(file) > 0 ? HistoryStore.OpenToRead(file) : null;
            var asked = store?.Request(request.Source) ?? new RunExportRequest(Core.SchemaVersion.Current, null, null, []);
            Output.Answer(stdout, JsonSerializer.Serialize(asked, WslCareJsonContext.Compact.RunExportRequest));
        });

    public static int Add(Request.StoreAdd request, CliHost host, TextWriter stdout, TextWriter stderr) =>
        Using(stderr, () =>
        {
            // Checked before anything is made on the disk.
            var page = Page(StdinList.Read(host.StandardInput(), MaxInput, PageCeiling));
            var file = File(host, request.Folder);
            host.Files.CreateDirectory(Path.GetDirectoryName(file)!);
            using var store = HistoryStore.Open(file);
            Output.Answer(stdout, JsonSerializer.Serialize(store.Add(page, request.Name, host.Clock.GetUtcNow()), WslCareJsonContext.Compact.StoreAddReport));
        });

    public static int Status(Request.StoreStatus request, CliHost host, TextWriter stdout, TextWriter stderr) =>
        Using(stderr, () =>
        {
            var file = File(host, request.Folder);
            var length = Length(file);
            using var store = length > 0 ? HistoryStore.OpenToRead(file) : null;
            var report = new StoreStatusReport(Core.SchemaVersion.Current, file, length > 0, length, store?.Sources() ?? []);
            Output.Answer(stdout, JsonSerializer.Serialize(report, WslCareJsonContext.Default.StoreStatusReport));
        });

    /// <summary>0 also for an empty file: another window is making the database, or was stopped while it did. Only <c>store add</c> goes on with it.</summary>
    private static long Length(string file) => new FileInfo(file) is { Exists: true } info ? info.Length : 0;

    /// <summary>Where the database is: the folder given, else the default one of this system.</summary>
    private static string File(CliHost host, string folder) =>
        host.Paths.Rules.Join(folder.Length > 0 ? folder : DefaultFolder(host.Paths), HistoryStore.FileName);

    /// <summary>Windows: <c>%LOCALAPPDATA%\wsl-care\history</c>. Linux: <c>$XDG_DATA_HOME/wsl-care/history</c>, by default under
    /// <c>~/.local/share</c>. macOS: <c>~/Library/Application Support/wsl-care/history</c>.</summary>
    private static string DefaultFolder(IHostPaths paths) =>
        paths.Side == HostSide.Windows ? paths.Rules.Join(paths.StateDirectory, "history")
        : OperatingSystem.IsMacOS() ? paths.Rules.Join(paths.Home, "Library", "Application Support", "wsl-care", "history")
        : Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } data ? paths.Rules.Join(data, "wsl-care", "history")
        : paths.Rules.Join(paths.Home, ".local", "share", "wsl-care", "history");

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
        catch (PageException e)
        {
            Output.Note(stderr, $"the page on stdin: {e.Message}");
            return (int)ExitCode.Usage;
        }
        catch (Exception e) when (e is StoreException or SqliteException or IOException or UnauthorizedAccessException or DllNotFoundException)
        {
            Output.Note(stderr, $"the database of collected runs: {e.Message}");
            return (int)ExitCode.RecordsUnreadable;
        }
    }
}
