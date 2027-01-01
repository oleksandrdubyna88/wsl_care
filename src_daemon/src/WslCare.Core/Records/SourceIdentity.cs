using System.Text.Json;

using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;
using WslCare.Core.Json;

namespace WslCare.Core.Records;

/// <summary><c>{state}/source-id.json</c>: the random id of this installation's run records.</summary>
public sealed record SourceIdFile(int SchemaVersion, string Id);

/// <summary>Which installation the runs are of, and in which boot it answered — <c>status --json</c>'s <c>source</c>.</summary>
/// <param name="Id">Absent before the first recorded run.</param>
/// <param name="BootId">Absent where the system has none (Windows). Two machines that answer with one id and two boots are copies of each other.</param>
public sealed record SourceReport(string? Id, string? BootId);

/// <summary>
/// The id a collector of many machines tells their runs apart by (#285). It is the daemon's own and random, because copied servers share
/// <c>/etc/machine-id</c>. The first recorded run writes it, in the folder of the records, so it lives as long as they do.
/// </summary>
public static class SourceIdentity
{
    public const string FileName = "source-id.json";

    public static string File(IHostPaths paths) => paths.Rules.Join(paths.StateDirectory, FileName);

    /// <summary>The id, or <c>null</c> when there is none that can be read.</summary>
    public static string? Read(IHostPaths paths, IFileSystem files) =>
        Stored(paths, files) is FileReadResult.Content content ? Parse(content.Bytes) : null;

    /// <summary>Writes the id when there is none. A file that is there and does not read is left alone when it could not be opened, and
    /// replaced when it holds no id. A failure is no failure of the run: the next one tries again.</summary>
    public static void Ensure(IHostPaths paths, IFileSystem files)
    {
        var read = Stored(paths, files);
        if (read is FileReadResult.Unreadable || (read is FileReadResult.Content content && Parse(content.Bytes) is not null))
        {
            return;
        }

        try
        {
            files.CreateDirectory(paths.StateDirectory);
            var json = JsonSerializer.SerializeToUtf8Bytes(new SourceIdFile(Core.SchemaVersion.Current, Guid.NewGuid().ToString("D")), WslCareJsonContext.Default.SourceIdFile);
            files.WriteFileAtomically(File(paths), json, new DeletionScope(paths.StateDirectory, "source-id"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The export then says that it waits for the first run.
        }
    }

    private static FileReadResult Stored(IHostPaths paths, IFileSystem files) => files.ReadFile(File(paths), RootFileCaps.State);

    private static string? Parse(byte[] json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, WslCareJsonContext.Default.SourceIdFile) is { Id: { } id } && Guid.TryParseExact(id, "D", out _) ? id : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
