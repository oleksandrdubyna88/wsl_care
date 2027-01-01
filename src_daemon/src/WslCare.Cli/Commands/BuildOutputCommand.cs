using System.Globalization;
using System.Text.Json;

using WslCare.Core.BuildOutput;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Json;

namespace WslCare.Cli.Commands;

/// <summary><c>build-output scan</c> and <c>build-output clean</c> (A24, #241): the account's own process, which root starts for the cleanup of old build
/// output. Never as root: a folder that the account can change is no place for root to delete in.</summary>
internal static class BuildOutputCommand
{
    internal const string RootRefusal = "build-output runs as the account whose projects it looks at, not as uid 0: run it as that account, or use act A24. Nothing was looked at.";

    public static int Scan(Request.BuildOutputScan request, CliHost host, ConfigLoadResult loaded, TextWriter stdout, TextWriter stderr, CancellationToken cancellationToken)
    {
        if (Refused(host, stderr) is { } refused)
        {
            return refused;
        }

        var settings = BuildOutputSettings.From(loaded.Config);
        var report = BuildOutputScanReport.Of(Scanner(host, settings).Run(cancellationToken), settings, (LinuxHostPaths)host.Paths);
        return Output.Answer(stdout, request.Json ? JsonSerializer.Serialize(report, WslCareJsonContext.Compact.BuildOutputScanReport) : Text(report));
    }

    public static int Clean(Request.BuildOutputClean request, CliHost host, ConfigLoadResult loaded, TextWriter stdout, TextWriter stderr, CancellationToken cancellationToken)
    {
        if (Refused(host, stderr) is { } refused)
        {
            return refused;
        }

        var (settings, budget) = (BuildOutputSettings.From(loaded.Config), TimeSpan.FromSeconds(request.BudgetSeconds));
        var scan = Scanner(host, settings with { ScanTime = settings.ScanTime < budget ? settings.ScanTime : budget });
        var report = new BuildOutputClean(scan, (IBuildFolderFiles)host.Files, host.Clock, cancellationToken).Run(request.RunId, budget);
        return Output.Answer(stdout, JsonSerializer.Serialize(report, WslCareJsonContext.Compact.BuildOutputCleanReport));
    }

    private static int? Refused(CliHost host, TextWriter stderr)
    {
        if (!host.Privilege.IsRoot && host.Paths is LinuxHostPaths && host.Files is IBuildFolderFiles)
        {
            return null;
        }

        Output.Note(stderr, host.Privilege.IsRoot ? RootRefusal : "build-output works inside Linux only. Nothing was looked at.");
        return (int)(host.Privilege.IsRoot ? ExitCode.NotAsRoot : ExitCode.Usage);
    }

    private static BuildOutputScan Scanner(CliHost host, BuildOutputSettings settings) =>
        new((LinuxHostPaths)host.Paths, host.Files, (IBuildFolderFiles)host.Files, host.Commands, settings, host.Clock.GetUtcNow());

    private static string Text(BuildOutputScanReport report)
    {
        string Size(long bytes) => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1e9:0.0} GB");
        var lines = new List<string> { string.Create(CultureInfo.InvariantCulture, $"{report.Projects} project(s) hold {Size(report.Bytes)} of build output older than {report.OlderThanDays} days that a build writes again") };
        lines.AddRange(report.Largest.Select(f => string.Create(CultureInfo.InvariantCulture, $"  {Size(f.Bytes),10}  ~/git/{f.Project}  (last written {f.NewestUtc.UtcDateTime:yyyy-MM-dd})")));
        lines.AddRange(report.Kept.Select(k => string.Create(CultureInfo.InvariantCulture, $"  kept: {k.Projects} project(s), {Size(k.Bytes)}: {k.Reason}")));
        if (report.UnreadableProcesses > 0)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"  {report.UnreadableProcesses} process(es) of the account hide which files they use"));
        }

        if (report.StoppedBy.Length > 0)
        {
            lines.Add($"  only a part was looked at before the limit {report.StoppedBy} was reached");
        }

        if (report.UnreadStartFile.Length > 0)
        {
            lines.Add($"  this start-up file could not be read, so everything stays: {report.UnreadStartFile} (see {ConfigKeys.BuildOutput.ReferenceFileMaxBytes.Name})");
        }

        return string.Join('\n', lines.Select(Core.Processes.Redaction.ShownText.Printable));
    }
}
