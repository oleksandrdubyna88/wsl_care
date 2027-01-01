using System.Text.Json;

using WslCare.Core.Actions.Engine;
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

    /// <summary>The id. Without one the problem is empty when the next recorded run writes it, and says why when the file is there and cannot
    /// be read: that does not mend itself.</summary>
    public static (string? Id, string Problem) Read(IHostPaths paths, IFileSystem files) => files.ReadFile(File(paths), RootFileCaps.State) switch
    {
        FileReadResult.Content content => (Parse(content.Bytes), string.Empty),
        FileReadResult.Unreadable unreadable => (null, $"{FileName} could not be read: {unreadable.Reason}"),
        _ => (null, string.Empty),
    };

    /// <summary>The <c>source</c> block, the same in <c>status --json</c> and in an export.</summary>
    public static SourceReport Report(string? id, BootClock boot) => new(id, boot.Known ? boot.BootId : null);

    /// <summary>Writes the id when there is none. A file that is there and does not read is left alone when it could not be opened, and
    /// replaced when it holds no id. A failure is no failure of the run: the next one tries again.</summary>
    /// <remarks>Every run that records holds the run lock, so two never write an id at once.</remarks>
    public static void Ensure(IHostPaths paths, IFileSystem files)
    {
        if (Read(paths, files) is { Id: not null } or { Problem.Length: > 0 })
        {
            return;
        }

        // Without one the export says that it waits for the first run.
        _ = Renew(paths, files);
    }

    /// <summary>Writes a new id over the one that is there. Only under the run lock.</summary>
    /// <returns>The new id, or why it was not written.</returns>
    public static (string? Id, string? Problem) Renew(IHostPaths paths, IFileSystem files)
    {
        try
        {
            files.CreateDirectory(paths.StateDirectory);
            var id = Guid.NewGuid().ToString("D");
            var json = JsonSerializer.SerializeToUtf8Bytes(new SourceIdFile(Core.SchemaVersion.Current, id), WslCareJsonContext.Default.SourceIdFile);
            return files.WriteFileAtomically(File(paths), json, new DeletionScope(paths.StateDirectory, "source-id")) is DeletionVerdict.Refused refused ? (null, refused.Reason) : (id, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, e.Message);
        }
    }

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
