using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Records;
using WslCare.Core.WslContainers;

namespace WslCare.Core.Actions.WslContainers;

/// <summary>A26: images of WSL containers that no container uses and that were not used for long. By the id that was judged, never by a name,
/// which can move to a fresh image meanwhile.</summary>
/// <remarks>
/// <para>Docker keeps no last use of an image. What is known: when Docker last read the file <c>link</c> of its top layer, which it does to
/// make a container from it; when it got its name; and the last use of every container that a look saw.</para>
/// <para>The TIMER keeps an image whose later uses are not known. A person may still choose it: the answer of the preview says so, and the run
/// removes only the images whose keys the person sent back, each still what it was (<see cref="WslcRules.Key(WslcImage, WslcJudgement)"/>).</para>
/// </remarks>
public sealed class WslcImageRemoval() : WslcAction("A26", "images of WSL containers that no container uses and that were not used for a long time", [WslcCleanupCommands.ImageRemove]), IBoundToShownList
{
    public const string NeedsShownList = "a run of A26 that is not the timer's must pass the images that its preview showed (--only): A26 removes only those, judged again";

    public IReadOnlyList<string> Shown(ActionPreview preview) => [.. preview.Targets.Select(t => t.Key).Take(ShownList.MaxNames)];

    protected override string What(EffectiveConfig config) => string.Create(
        CultureInfo.InvariantCulture,
        $"images of WSL containers that no container has and from which none is known to be made for {config.Int(ConfigKeys.WslContainers.UnusedDays)} days{(config.Bool(ConfigKeys.WslContainers.RemoveLocalImages) ? ", also images that were built here" : string.Empty)}; each is judged again right before");

    protected override ActionPreview? Stopped(ActionContext context, string what) => WithoutShownList(context, what, NeedsShownList);

    private protected override Task<ActionPreview> SelectAsync(ActionContext context, string what, WslcEntry.Open open, ActionCommands commands, CancellationToken cancellationToken)
    {
        var look = open.Look;
        var judged = look.Images.Select(i => (Image: i, Judgement: Judge(context, i, look))).ToList();
        var may = judged.Where(j => MayGo(context, j.Image, j.Judgement)).OrderByDescending(j => j.Image.Bytes).ThenBy(j => j.Image.Id, StringComparer.Ordinal).Select(j => Listed(j.Image, j.Judgement)).ToList();
        var goes = context.ShownVolumes.Given ? [.. may.Where(i => context.ShownVolumes.Names.Contains(i.Key))] : may;
        var kept = Counted(judged.Where(j => !MayGo(context, j.Image, j.Judgement)).Select(j => j.Judgement.Kept));
        var basis = Joined("the last time that Docker used each image to make a container, and the containers that were seen; a part that two images share is counted in both", kept.Length > 0 ? "kept: " + kept : string.Empty);
        var preview = Selected(context, what, look, [.. goes.Select(Item)], goes.Sum(i => i.Bytes), basis);
        return Task.FromResult(!preview.Available ? preview : preview with
        {
            Facts = context.ShownVolumes.Given ? new Dictionary<string, long>(preview.Facts, StringComparer.Ordinal) { [ShownNotCandidatesFact] = context.ShownVolumes.Names.Count - goes.Count } : preview.Facts,
            Images = new ImageList(Warning(context, goes), [.. goes.Take(ShownList.MaxNames)], ShownList.Truncates(goes.Count)),
        });
    }

    private protected override async Task<ActionRun> RemoveAsync(ActionContext context, ActionPreview preview, WslcRemoval removal, ActionCommands commands, string session, CancellationToken cancellationToken)
    {
        var unknown = 0;
        foreach (var (target, listed) in preview.Targets.Zip(preview.Images!.Images))
        {
            if (removal.Ended([target]))
            {
                continue;
            }

            var again = await removal.AskAsync(() => LookAgainAsync(context, commands, session, cancellationToken), Reading.Missing<WslcLook>("interrupted"), cancellationToken).ConfigureAwait(false);
            if (again is not Reading<WslcLook>.Available { Value: var look } || !IsStill(context, listed, look))
            {
                removal.Keep([target], again.IsAvailable ? "kept: it was used or changed since the look, or it is gone" : $"kept: {again.ReasonOrEmpty}");
                continue;
            }

            var before = removal.Removed.Count;
            await removal.RunAsync(WslcCleanupCommands.ImageRemove, [session, listed.Id], [target], exited => exited.ExitCode == 0 ? [target] : [], cancellationToken).ConfigureAwait(false);
            unknown += listed.Watched ? 0 : removal.Removed.Count - before;
        }

        IReadOnlyList<string> notes = unknown == 0 ? [] : [string.Create(CultureInfo.InvariantCulture, $"{unknown} image(s) were chosen by a person although it is not known whether they were used in the last {Days(context)} days")];
        return await removal.EndAsync(preview, null, notes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A whole look before each image: one removal can change another image, and a container may have been made meanwhile.</summary>
    private static Task<Reading<WslcLook>> LookAgainAsync(ActionContext context, ActionCommands commands, string session, CancellationToken cancellationToken) =>
        WslcLook.ReadAsync(new WslcQuestions(commands.AsRunner(), session), session, context.Clock, new WslcStateStore(context.Paths, context.Files).Read(), WslcMemory.Keep(context.Config), cancellationToken);

    /// <summary>Whether the image is there, may still go, and has the key it was shown with.</summary>
    private static bool IsStill(ActionContext context, ListedImage listed, WslcLook look) =>
        look.Images.FirstOrDefault(i => i.Id == listed.Id) is { } image && Judge(context, image, look) is var judgement && MayGo(context, image, judgement) && WslcRules.Key(image, judgement) == listed.Key;

    private static bool MayGo(ActionContext context, WslcImage image, WslcJudgement judgement) =>
        judgement.Goes || (context.Trigger != RunTrigger.Timer && WslcRules.AskPerson(image, judgement));

    private static WslcJudgement Judge(ActionContext context, WslcImage image, WslcLook look) =>
        WslcRules.Image(image, look, Days(context), context.Config.Bool(ConfigKeys.WslContainers.RemoveLocalImages));

    private static int Days(ActionContext context) => context.Config.Int(ConfigKeys.WslContainers.UnusedDays);

    /// <summary>What a person must read before choosing images; empty when the uses of all are known.</summary>
    private static string Warning(ActionContext context, IReadOnlyList<ListedImage> images) => images.Count(i => !i.Watched) is > 0 and var count
        ? string.Create(CultureInfo.InvariantCulture, $"AI OS Care does not know whether {count} of these {images.Count} image(s) were used in the last {Days(context)} days: it did not see every container of that time. A removed image must be downloaded again before it can be used. Delete only images that you know you do not need.")
        : string.Empty;

    private static ListedImage Listed(WslcImage image, WslcJudgement judgement) => new(WslcRules.Key(image, judgement), image.Shown, image.Bytes, judgement.LastUse, judgement.Goes) { Id = image.Id };

    private static ActionItem Item(ListedImage image) =>
        new("image", image.Name, image.Bytes, image.Watched ? $"last used {Day(image.LastKnownUse)}" : $"last known use {Day(image.LastKnownUse)}; it is not known whether it was used after") { Key = image.Key };
}
