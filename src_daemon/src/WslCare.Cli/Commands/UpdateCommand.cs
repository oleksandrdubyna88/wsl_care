using System.Text.Json;

using Serilog;

using WslCare.Core;
using WslCare.Core.Config;
using WslCare.Core.Hosting;
using WslCare.Core.Json;
using WslCare.Core.Updates;

using static WslCare.Core.Processes.Redaction.ShownText;

namespace WslCare.Cli.Commands;

/// <summary>
/// <c>update next</c>, <c>update run</c>, <c>update recover</c> and <c>update auto</c> (#257): the daemon of the distro or of a server installs
/// its own newer release. The Windows program comes with the extension and is not updated here.
/// </summary>
internal static class UpdateCommand
{
    public static int Next(Request.UpdateNext request, CliHost host, ConfigLoadResult loaded, TextWriter stdout, TextWriter stderr, CancellationToken cancellationToken)
    {
        if (Context(host, loaded) is not { } context)
        {
            return NotHere(stderr);
        }

        var next = new UpdateRun(context).NextAsync(byHand: false, cancellationToken).GetAwaiter().GetResult();
        return Output.Answer(stdout, request.Json
            ? JsonSerializer.Serialize(new UpdateDecisionReport(SchemaVersion.Current, context.Installed, next.Install?.ToString(), next.Waiting, next.Reason), WslCareJsonContext.Default.UpdateDecisionReport)
            : next.Reason);
    }

    public static int Run(Request.UpdateRun request, CliHost host, ConfigLoadResult loaded, TextWriter stdout, TextWriter stderr, ILogger logger, CancellationToken cancellationToken) =>
        AsRoot(host, loaded, stdout, stderr, logger, quiet: request.Timer, context => new UpdateRun(context).RunAsync(byHand: !request.Timer, cancellationToken));

    public static int Recover(CliHost host, ConfigLoadResult loaded, TextWriter stdout, TextWriter stderr, ILogger logger, CancellationToken cancellationToken) =>
        AsRoot(host, loaded, stdout, stderr, logger, quiet: true, context => new UpdateRun(context).RecoverAsync(cancellationToken));

    public static int Auto(Request.UpdateAuto request, CliHost host, ConfigLoadResult loaded, TextWriter stdout, TextWriter stderr)
    {
        if (host.Paths is not LinuxHostPaths linux)
        {
            return NotHere(stderr);
        }

        if (!host.Privilege.IsRoot)
        {
            return NeedsRoot(host, stderr);
        }

        var problem = UpdateSwitch.Set(linux, host.Files, request.On);
        var unasked = request.On && !loaded.Config.Bool(ConfigKeys.Update.Check) ? "; nothing is installed until update.check is on too: it is off there" : string.Empty;
        return problem.Length > 0 ? Output.Refuse(stderr, $"{problem}. Nothing was written.")
            : Output.Answer(stdout, $"automatic updates are {(request.On ? "on" : "off")} (update.auto in {linux.MachineConfigFile}){unasked}");
    }

    /// <param name="quiet">A unit started it: no steps are told, and it does not fail over an update that did not happen or was undone.
    /// <c>daemon.update</c> says that; a failed unit would say it a second time.</param>
    private static int AsRoot(CliHost host, ConfigLoadResult loaded, TextWriter stdout, TextWriter stderr, ILogger logger, bool quiet, Func<UpdateContext, Task<UpdateResult>> run)
    {
        if (Context(host, loaded) is not { } context)
        {
            return NotHere(stderr);
        }

        if (!host.Privilege.IsRoot)
        {
            return NeedsRoot(host, stderr);
        }

        var result = run(quiet ? context : context with { Say = step => Output.Note(stderr, Printable(step)) }).GetAwaiter().GetResult();
        logger.ForContext(typeof(UpdateCommand)).Information("update {Outcome}: {Reason}", result.Outcome, result.Reason);
        Output.Answer(stdout, Printable($"{result.Outcome}: {result.Reason}"));
        return (int)(result.Outcome switch
        {
            UpdateResult.Busy => ExitCode.Busy,
            UpdateResult.NotRestored => ExitCode.RunFailed,
            UpdateRecord.Failed or UpdateRecord.RolledBack when !quiet => ExitCode.RunFailed,
            _ => ExitCode.Ok,
        });
    }

    private static UpdateContext? Context(CliHost host, ConfigLoadResult loaded) =>
        host.Paths is LinuxHostPaths linux ? new UpdateContext(linux, host.Files, host.Commands, host.Clock, loaded, Program.VersionText) { Wait = host.Wait } : null;

    private static int NotHere(TextWriter stderr) => Output.Refuse(stderr, "update is the distro's: the Windows program comes with the VS Code extension and is updated with it. Nothing was done.");

    private static int NeedsRoot(CliHost host, TextWriter stderr)
    {
        Output.Note(stderr, $"needs root: an update replaces the installed program and its units; {host.Privilege.Basis}; nothing was done");
        return (int)ExitCode.NeedsRoot;
    }
}
