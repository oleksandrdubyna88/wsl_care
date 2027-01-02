using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.WslContainers;
using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Records;
using WslCare.Core.WslContainers;
using WslCare.TestSupport;

namespace WslCare.LiveContract;

/// <summary>
/// The real WSL containers of this PC against the product's parsers. It only asks: the actions are previewed and never run, the settings and the
/// state are in a temporary folder, and no name of a container, an image, a volume or a file is printed. It starts the virtual machine of WSL
/// containers when that does not run.
/// </summary>
public sealed class WslContainersContractTests
{
    [Fact]
    [Critical]
    public async Task The_three_cleanups_can_read_everything_they_judge_and_a_preview_removes_nothing()
    {
        using var sandbox = new LinuxSandbox("live-wslc");
        var caller = (await WslcQuestions.AskAsync(await RunnerAsync(), WslcCommands.Host, [], Cancel)).Bind(WslcCaller.Parse);
        if (caller is not Reading<WslcCaller>.Available { Value: { Installed: true, Elevated: false } me })
        {
            Live.Unavailable(caller.IsAvailable ? "no WSL containers for an unelevated caller here" : caller.ReasonOrEmpty);
            return;
        }

        var use = await new WslcQuestions(Live.Commands, me.Session).AskAsync(WslcCommands.DiskUse, [], WslcAnswers.Use, Cancel);
        use.ReasonOrEmpty.Should().BeEmpty();
        var volume = ((Reading<WslcUse>.Available)use).Value.Largest.FirstOrDefault(v => WslcPlaces.IsVolumeName(v.Name))?.Name ?? "none";
        sandbox.Write("/home/me/.config/wsl-care/config.json", $$"""{ "wslContainers": { "volumes": ["{{volume}}"] } }""");
        var context = new ActionContext(sandbox.Paths, sandbox.Files, TimeProvider.System, ConfigLoader.Load(sandbox.Paths, sandbox.Files).Config, RunTrigger.Cli, new TargetUserResult.None("live"));
        foreach (var action in new ICleanupAction[] { new WslcContainerRemoval(), new WslcImageRemoval(), new VolumeFileCleanup() })
        {
            var commands = new ActionCommands(action, Live.Commands, context.TargetUser, []);

            var preview = await action.PreviewAsync(context, commands, Cancel);

            (preview.Reason ?? string.Empty).Should().BeEmpty("{0} reads every answer", action.Id);
            TestContext.Current.SendDiagnosticMessage("{0}: {1} to remove, {2} GB", action.Id, preview.Count, (preview.Bytes ?? 0) / 1_000_000_000);
            // Only numbers and states: the names on this PC stay on it.
            TestContext.Current.SendDiagnosticMessage("{0}: {1}", action.Id, preview.VolumeFiles is { } list ? string.Join(", ", list.Volumes.Select(v => v.Reads)) : preview.Basis);
            commands.Ran.Should().OnlyContain(c => c.Outcome == "exited" && !c.Template.EndsWith("-remove"), "a preview only asks");
        }
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>The product's runner, after the same check for CI as every live command.</summary>
    private static async Task<Core.Processes.ICommandRunner> RunnerAsync()
    {
        await Live.RunAsync(WslcHostCommands.Host);
        return Live.Commands;
    }
}
