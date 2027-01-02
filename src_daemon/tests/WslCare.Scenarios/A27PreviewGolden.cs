using System.Text.Json;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Actions.WslContainers;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.Core.WslContainers;
using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// A27's line of an <c>act A27 --preview --json</c> answer: the files that a person chooses from, with the three states of what is known about
/// the reads of their volume. The built CLI cannot answer it in a scenario, because a question to <c>wslc.exe</c> needs a PC with WSL
/// containers; so the daemon's OWN action previews over <see cref="WslcWorld"/>, and the line is built as the engine builds a previewed one.
/// </summary>
internal static class A27PreviewGolden
{
    public const string File = "act-a27-preview-action.json";

    public static async Task<string> TextAsync(ISet<string> matched)
    {
        using var sandbox = new LinuxSandbox("golden-a27");
        var world = new WslcWorld();
        world.Volume("models", WslcWorld.File(11, "hub/old-model/weights.bin", 90, mb: 7_000), WslcWorld.File(12, "hub/other-model/weights.bin", 45, mb: 3_000));
        world.Volume("cache", WslcWorld.File(21, "packages/big.tar", 120, mb: 400));
        world.Container(1, 3, image: 1, mounts: [new WslcMount("cache", "/cache", true)]);
        world.Image(2, readDays: 4);
        var action = new VolumeFileCleanup();
        var context = world.Context(sandbox, """{ "wslContainers": { "volumes": ["models", "cache"], "keepFiles": ["my-models"] } }""", RunTrigger.Manual, runId: string.Empty);

        var preview = await action.PreviewAsync(context, world.Commands(action, context), CancellationToken.None);
        var line = new ActionOutcome(action.Id.Text, action.Summary, ActionStatus.Previewed, preview.Skip, preview, null)
        {
            Shown = action.Shown(preview),
            VolumeFiles = preview.VolumeFiles,
        };

        return GoldenContracts.Normalise(JsonSerializer.Serialize(line, WslCareJsonContext.Default.ActionOutcome), sandbox.Root.Path, matched);
    }
}
