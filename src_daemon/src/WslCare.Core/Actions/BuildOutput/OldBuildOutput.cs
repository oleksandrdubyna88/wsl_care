using System.Globalization;

using WslCare.Core.Archive;
using WslCare.Core.BuildOutput;
using WslCare.Core.Config;
using WslCare.Core.Hosting;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;

namespace WslCare.Core.Actions.BuildOutput;

/// <summary>
/// A24 (#241): the old <c>bin</c> and <c>obj</c> folders of .NET projects below <c>~/git</c>, when every file in them is proven to be one that a
/// build writes again (<see cref="BuildProof"/>). The one cleanup that deletes below the repositories, so its timer switch is off by default.
/// </summary>
/// <remarks>The work is done by the account's OWN process (<c>wsl-care build-output …</c>), never by root in folders that the account can
/// change meanwhile. Root takes counts and sizes from its answer after it checked them (<see cref="BuildOutputAnswers"/>). A run judges
/// afresh: it is not bound to what the preview listed, and the preview says so.</remarks>
public sealed class OldBuildOutput : ICleanupAction
{
    private const long Gb = 1_000_000_000;

    private static readonly CommandTemplate Scan = Self("build-output-scan", ConfigKeys.BuildOutput.ScanMaxSeconds, Word("build-output"), Word("scan"), Word("--json"));

    private static readonly CommandTemplate Clean = Self(
        "build-output-clean",
        ConfigKeys.BuildOutput.MaxSeconds,
        Word("build-output"), Word("clean"), Word("--run-id"), new ArgPart.Slot("runId", new SlotKind.RunIdText()),
        Word("--budget-seconds"), new ArgPart.Slot("budget", new SlotKind.Number(ConfigKeys.BuildOutput.MaxSeconds.Min, ConfigKeys.BuildOutput.MaxSeconds.Max)), Word("--json"));

    private static ArgPart Word(string text) => new ArgPart.Literal(text);

    private static CommandTemplate Self(string name, ConfigKey.IntKey seconds, params ArgPart[] parts) =>
        new(name, CommandScope.User, SelfBinary.Name, parts, new CommandLimits.EndsItself(seconds, ConfigKeys.Commands.OutputCapBytes)) { SelfInvocation = true };

    public ActionId Id { get; } = ActionId.Find("A24")!;

    public string Summary => "old build output of .NET projects under ~/git (bin and obj) that a build writes again";

    public CommandScope Scope => CommandScope.User;

    public IdleRule Idle => IdleRule.TimerOnly;

    public IReadOnlyList<HostSide> Sides { get; } = [HostSide.Wsl];

    public IReadOnlyList<CommandTemplate> Commands { get; } = [Scan, Clean];

    public async Task<ActionPreview> PreviewAsync(ActionContext context, ActionCommands commands, CancellationToken cancellationToken)
    {
        var what = string.Create(
            CultureInfo.InvariantCulture,
            $"bin and obj folders of .NET projects under ~/git, unchanged for {context.Config.Int(ConfigKeys.BuildOutput.OlderThanDays)} days, where every file is one a build writes again; the run judges afresh and may also take folders that became old or free since this list");
        if (context.Paths is LinuxHostPaths linux && RunuserPam.Problem(linux, context.Files) is { Length: > 0 } pam)
        {
            return ActionPreview.Unavailable(what, pam);
        }

        var (answer, failure) = await AnswerAsync(commands, Scan, [], BuildOutputAnswers.Scan, cancellationToken).ConfigureAwait(false);
        return answer is null ? ActionPreview.Unavailable(what, failure) : Preview(what, answer);
    }

    private static ActionPreview Preview(string what, BuildOutputScanReport report)
    {
        var basis = string.Join("; ", new[]
        {
            "the sizes of the files, read now by the account itself",
            report.StoppedBy.Length == 0 ? string.Empty : $"only a part was looked at before the limit {report.StoppedBy} was reached, so there may be more",
            report.UnreadStartFile.Length == 0 ? string.Empty : $"everything stays, because the start-up file {report.UnreadStartFile} could not be read or is longer than {ConfigKeys.BuildOutput.ReferenceFileMaxBytes.Name}",
            report.UnreadableProcesses > 0 ? string.Create(CultureInfo.InvariantCulture, $"{report.UnreadableProcesses} process(es) of the account hide which files they use") : string.Empty,
            report.Kept.Count > 0 ? "kept: " + Kept(report.Kept) : string.Empty,
        }.Where(s => s.Length > 0));
        var items = report.Largest.Select(f => new ActionItem("build output", "~/git/" + f.Project, f.Bytes, $"last written {f.NewestUtc.UtcDateTime:yyyy-MM-dd}")).ToList();
        var preview = ActionPreview.Of(what, report.Projects, report.Bytes, basis, new Dictionary<string, long>(StringComparer.Ordinal), string.Empty, items);
        return report.Projects == 0 ? preview with
        {
            Skip = report.UnreadStartFile.Length > 0 ? $"nothing is removed, because the start-up file {report.UnreadStartFile} could not be read"
                : report.Kept.Any(k => k.Reason == KeepReasons.ProcessesUnknown) ? "nothing is removed, because the processes could not be looked through"
                : "nothing to remove: no build output is both old and proven",
        } : preview;
    }

    private static string Kept(IReadOnlyList<BuildOutputKept> kept) =>
        string.Join(", ", kept.Select(k => string.Create(CultureInfo.InvariantCulture, $"{k.Projects} ({k.Bytes / (double)Gb:0.0} GB) {k.Reason}")));

    public TriggerDecision Trigger(ActionPreview preview, EffectiveConfig config)
    {
        var least = config.Int(ConfigKeys.BuildOutput.MinGb);
        return new(preview.Count > 0 && preview.Bytes >= least * Gb, string.Create(CultureInfo.InvariantCulture, $"{preview.Bytes / (double)Gb:0.0} GB of old build output; the trigger is {least} GB"));
    }

    public async Task<ActionRun> RunAsync(ActionContext context, ActionPreview preview, ActionCommands commands, CancellationToken cancellationToken)
    {
        var budget = context.Config.Int(ConfigKeys.BuildOutput.MaxSeconds).ToString(CultureInfo.InvariantCulture);
        var (answer, failure) = await AnswerAsync(commands, Clean, [context.RunId, budget], json => BuildOutputAnswers.Clean(json, context.RunId), cancellationToken).ConfigureAwait(false);
        return answer is null
            ? new ActionRun(0, null, "nothing was measured", null, null, [], commands.Ran, failure)
            : new ActionRun(answer.Projects, answer.Bytes, "the size of each file, counted when it was removed", null, null, [], commands.Ran, Failure(answer)) { Notes = [.. Notes(answer)] };
    }

    private static string Failure(BuildOutputCleanReport report) =>
        report.Failed == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"the build output of {report.Failed} project(s) could not be removed whole");

    private static IEnumerable<string> Notes(BuildOutputCleanReport report)
    {
        yield return string.Create(CultureInfo.InvariantCulture, $"{report.Files} file(s) removed");
        if (report.Left > 0)
        {
            yield return string.Create(CultureInfo.InvariantCulture, $"{report.Left} project(s) left for the next run: the time of this one ({ConfigKeys.BuildOutput.MaxSeconds.Name}) was used up");
        }

        if (report.Changed > 0)
        {
            yield return string.Create(CultureInfo.InvariantCulture, $"{report.Changed} project(s) kept: they changed or came into use during the run");
        }

        if (report.StoppedBy.Length > 0)
        {
            yield return $"only a part of ~/git was looked at before the limit {report.StoppedBy} was reached";
        }

        if (report.Kept.Count > 0)
        {
            yield return "kept: " + Kept(report.Kept);
        }
    }

    /// <summary>The checked answer of the account's own process, or why there is none.</summary>
    private static async Task<(T? Answer, string Failure)> AnswerAsync<T>(ActionCommands commands, CommandTemplate template, IReadOnlyList<string> values, Func<string, ChildAnswer<T>> read, CancellationToken cancellationToken)
        where T : class
    {
        var outcome = await commands.RunAsync(template, values, cancellationToken).ConfigureAwait(false);
        return outcome switch
        {
            CommandOutcome.Exited { ExitCode: 0, Stdout.Truncated: false } exited => read(exited.Stdout.Text) switch
            {
                ChildAnswer<T>.Valid valid => (valid.Value, string.Empty),
                ChildAnswer<T>.Invalid invalid => (null, $"{template.Name}: its answer is refused: {invalid.Why}"),
                _ => throw new System.Diagnostics.UnreachableException("ChildAnswer is a closed set"),
            },
            CommandOutcome.Exited exited => (null, string.Create(CultureInfo.InvariantCulture, $"{template.Name} ended without an answer (exit code {exited.ExitCode})")),
            CommandOutcome.TimedOut timedOut => (null, string.Create(CultureInfo.InvariantCulture, $"{template.Name} ran longer than {timedOut.Timeout.TotalSeconds:0} s and was stopped; {(template == Clean ? "what it removed by then is gone, and the next run goes on" : "it only looks, so nothing was removed")}")),
            CommandOutcome.FailedToStart failed => (null, $"{template.Name} did not start: {failed.Reason}"),
            CommandOutcome.Refused refused => (null, $"{template.Name} was refused: {refused.Reason}"),
            _ => throw new System.Diagnostics.UnreachableException("CommandOutcome is a closed set"),
        };
    }
}
