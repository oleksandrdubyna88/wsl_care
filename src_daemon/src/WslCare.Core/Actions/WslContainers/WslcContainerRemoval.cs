using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.WslContainers;

namespace WslCare.Core.Actions.WslContainers;

/// <summary>A25: containers of WSL containers that stopped long ago. One at a time by its id, asked about again right before, never forced, and
/// never with its volumes.</summary>
public sealed class WslcContainerRemoval() : WslcAction("A25", "stopped containers of WSL containers that were not used for a long time; their volumes stay", [WslcCleanupCommands.ContainerRemove])
{
    protected override string What(EffectiveConfig config) => string.Create(
        CultureInfo.InvariantCulture,
        $"stopped WSL containers that were not used for {config.Int(ConfigKeys.WslContainers.UnusedDays)} days; files that exist only inside them are lost, their volumes stay; the run judges afresh");

    private protected override Task<ActionPreview> SelectAsync(ActionContext context, string what, WslcEntry.Open open, ActionCommands commands, CancellationToken cancellationToken)
    {
        var look = open.Look;
        var judged = look.Containers.Select(c => (Container: c, Judgement: Judge(context, c, look.At))).ToList();
        var targets = judged.Where(j => j.Judgement.Goes).OrderBy(j => j.Judgement.LastUse).Select(j => Item(j.Container, j.Judgement)).ToList();
        var volumes = judged.Where(j => j.Judgement.Goes).SelectMany(j => j.Container.Mounts).Select(m => m.Volume).Distinct(StringComparer.Ordinal).Count();
        var kept = Counted(judged.Select(j => j.Judgement.Kept));
        var basis = Joined(
            "the times that Docker keeps for each container",
            kept.Length > 0 ? "kept: " + kept : string.Empty,
            volumes > 0 ? string.Create(CultureInfo.InvariantCulture, $"{volumes} volume(s) of them stay") : string.Empty);
        return Task.FromResult(Selected(context, what, look, targets, null, basis));
    }

    private protected override async Task<ActionRun> RemoveAsync(ActionContext context, ActionPreview preview, WslcRemoval removal, ActionCommands commands, string session, CancellationToken cancellationToken)
    {
        var before = await removal.ContainersChangedAsync(cancellationToken).ConfigureAwait(false);
        foreach (var target in preview.Targets)
        {
            if (removal.Ended([target]))
            {
                continue;
            }

            var ask = new WslcQuestions(commands.AsRunner(), session);
            var now = await removal.AskAsync(
                () => ask.AskEachAsync(WslcCommands.ContainerDetails, [target.Key], WslcAnswers.Containers, cancellationToken), Reading.Missing<IReadOnlyList<WslcContainer>>("interrupted"), cancellationToken).ConfigureAwait(false);
            if (now is not Reading<IReadOnlyList<WslcContainer>>.Available { Value: [var container] } || !Judge(context, container, context.Clock.GetUtcNow()).Goes)
            {
                removal.Keep([target], now.IsAvailable ? "kept: it was used since the look" : $"kept: {now.ReasonOrEmpty}");
                continue;
            }

            await removal.RunAsync(WslcCleanupCommands.ContainerRemove, [session, target.Key], [target], exited => exited.ExitCode == 0 ? [target] : [], cancellationToken).ConfigureAwait(false);
        }

        await removal.RememberAsync(before, cancellationToken).ConfigureAwait(false);
        return await removal.EndAsync(preview, null, [], cancellationToken).ConfigureAwait(false);
    }

    private static WslcJudgement Judge(ActionContext context, WslcContainer container, DateTimeOffset now) => WslcRules.Container(container, now, context.Config.Int(ConfigKeys.WslContainers.UnusedDays));

    private static ActionItem Item(WslcContainer container, WslcJudgement judgement) => new("container", container.Name, null, $"last used {Day(judgement.LastUse)}") { Key = container.Id };
}
