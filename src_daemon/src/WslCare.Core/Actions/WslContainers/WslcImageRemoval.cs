using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.WslContainers;

namespace WslCare.Core.Actions.WslContainers;

/// <summary>A26: images of WSL containers that no container uses and that were not used for long. By the id that was judged, never by a name,
/// which can move to a fresh image meanwhile.</summary>
/// <remarks>Docker keeps no last use of an image. What is known: when Docker last read the file <c>link</c> of its top layer, which it does to
/// make a container from it; when it got its name; and the last use of every container that a look saw.</remarks>
public sealed class WslcImageRemoval() : WslcAction("A26", "images of WSL containers that no container uses and that were not used for a long time", [WslcCleanupCommands.ImageRemove])
{
    protected override string What(EffectiveConfig config) => string.Create(
        CultureInfo.InvariantCulture,
        $"images of WSL containers that no container has and from which none was made for {config.Int(ConfigKeys.WslContainers.UnusedDays)} days{(config.Bool(ConfigKeys.WslContainers.RemoveLocalImages) ? ", also images that were built here" : string.Empty)}; the run judges afresh");

    private protected override Task<ActionPreview> SelectAsync(ActionContext context, string what, WslcEntry.Open open, ActionCommands commands, CancellationToken cancellationToken)
    {
        var look = open.Look;
        var judged = look.Images.Select(i => (Image: i, Judgement: Judge(context, i, look))).ToList();
        var goes = judged.Where(j => j.Judgement.Goes).OrderByDescending(j => j.Image.Bytes).ToList();
        var kept = Counted(judged.Select(j => j.Judgement.Kept));
        var basis = Joined("the last time that Docker used each image to make a container, and the containers that were seen; a part that two images share is counted in both", kept.Length > 0 ? "kept: " + kept : string.Empty);
        return Task.FromResult(Selected(context, what, look, [.. goes.Select(j => Item(j.Image, j.Judgement))], goes.Sum(j => j.Image.Bytes), basis));
    }

    private protected override async Task<ActionRun> RemoveAsync(ActionContext context, ActionPreview preview, WslcRemoval removal, ActionCommands commands, string session, CancellationToken cancellationToken)
    {
        foreach (var target in preview.Targets)
        {
            if (removal.Ended([target]))
            {
                continue;
            }

            var again = await removal.AskAsync(() => LookAgainAsync(context, commands, session, cancellationToken), Reading.Missing<WslcLook>("interrupted"), cancellationToken).ConfigureAwait(false);
            if (again is not Reading<WslcLook>.Available { Value: var look } || look.Images.FirstOrDefault(i => i.Id == target.Key) is not { } image || !Judge(context, image, look).Goes)
            {
                removal.Keep([target], again.IsAvailable ? "kept: it was used since the look, or it is gone" : $"kept: {again.ReasonOrEmpty}");
                continue;
            }

            await removal.RunAsync(WslcCleanupCommands.ImageRemove, [session, target.Key], [target], exited => exited.ExitCode == 0 ? [target] : [], cancellationToken).ConfigureAwait(false);
        }

        return await removal.EndAsync(preview, null, [], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A whole look before each image: one removal can change another image, and a container may have been made meanwhile.</summary>
    private static Task<Reading<WslcLook>> LookAgainAsync(ActionContext context, ActionCommands commands, string session, CancellationToken cancellationToken) =>
        WslcLook.ReadAsync(new WslcQuestions(commands.AsRunner(), session), session, context.Clock, new WslcStateStore(context.Paths, context.Files).Read(), cancellationToken);

    private static WslcJudgement Judge(ActionContext context, WslcImage image, WslcLook look) =>
        WslcRules.Image(image, look, context.Config.Int(ConfigKeys.WslContainers.UnusedDays), context.Config.Bool(ConfigKeys.WslContainers.RemoveLocalImages));

    private static ActionItem Item(WslcImage image, WslcJudgement judgement) => new("image", image.Shown, image.Bytes, $"last used {Day(judgement.LastUse)}") { Key = image.Id };
}
