using System.Text.Json;

using WslCare.Core.Files;
using WslCare.Core.History;
using WslCare.Core.Json;

namespace WslCare.Cli.Commands;

/// <summary>
/// <c>runs export -</c> (#285): a collector's request on stdin, one page of runs on stdout. Read-only, any user may ask.
/// </summary>
/// <remarks>Exit codes: 0 answered (no source id yet too); 2 a request that is not the shape; 4 the history or the source id could not be read.</remarks>
internal static class RunsExportCommand
{
    public static int Run(CliHost host, TextWriter stdout, TextWriter stderr)
    {
        var (request, refused) = Asked(StdinList.Read(host.StandardInput(), StdinList.MaxBytes, host.StdinCeiling));
        if (request is null)
        {
            Output.Note(stderr, $"the request of \"runs export\" on stdin {refused}");
            return (int)ExitCode.Usage;
        }

        var page = RunExport.Page(host.Paths, host.Files, host.Processes.Boot(), request);
        Output.Answer(stdout, JsonSerializer.Serialize(page, WslCareJsonContext.Compact.RunExportPage));
        if (page.Problem is null or RunExport.NoSourceYet)
        {
            return (int)ExitCode.Ok;
        }

        Output.Note(stderr, page.Problem);
        return (int)ExitCode.RecordsUnreadable;
    }

    private static (RunExportRequest? Request, string Refused) Asked(FileReadResult read)
    {
        if (read is not FileReadResult.Content content)
        {
            return (null, read is FileReadResult.Unreadable unreadable ? unreadable.Reason : "could not be read");
        }

        try
        {
            return JsonSerializer.Deserialize(content.Bytes, WslCareJsonContext.Default.RunExportRequest) is { } request && IsWhole(request)
                ? (request, string.Empty)
                : (null, $"must be an object with schemaVersion {Core.SchemaVersion.Current}, and each run it names needs its id and a state this command knows");
        }
        catch (JsonException)
        {
            // The message could quote the input, so it is not passed on.
            return (null, "is not the JSON object this command takes");
        }
    }

    private static bool IsWhole(RunExportRequest request) =>
        request.SchemaVersion == Core.SchemaVersion.Current
        && request.After is null or { RunId: not null }
        && (request.Held ?? []).All(h => h is { RunId: not null } && ExportState.All.Contains(h.State));
}
