using System.Text.Json;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Actions.WslContainers;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// A26's line of an <c>act A26 --preview --json</c> answer: the images that a person chooses from, two whose uses are known and one that may
/// have been used after its last known date. Built as <see cref="A27PreviewGolden"/>, for the same reason.
/// </summary>
internal static class A26PreviewGolden
{
    public const string File = "act-a26-preview-action.json";

    public static async Task<string> TextAsync(ISet<string> matched)
    {
        using var sandbox = new LinuxSandbox("golden-a26");
        var world = new WslcWorld();
        WslcWorld.WeekOver(sandbox);
        world.Image(1, readDays: 90);
        world.Image(2, readDays: 45);
        world.Noticed(sandbox);
        world.Image(3, readDays: 60);
        world.Image(4, readDays: 3);
        var action = new WslcImageRemoval();
        var context = world.Context(sandbox, "{}", RunTrigger.Manual, runId: string.Empty);

        var preview = await action.PreviewAsync(context, world.Commands(action, context), CancellationToken.None);
        var line = new ActionOutcome(action.Id.Text, action.Summary, ActionStatus.Previewed, preview.Skip, preview, null)
        {
            Shown = action.Shown(preview),
            Images = preview.Images,
        };

        return GoldenContracts.Normalise(JsonSerializer.Serialize(line, WslCareJsonContext.Default.ActionOutcome), sandbox.Root.Path, matched);
    }
}
