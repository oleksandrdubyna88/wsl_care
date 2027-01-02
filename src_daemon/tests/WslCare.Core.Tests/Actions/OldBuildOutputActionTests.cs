using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.BuildOutput;
using WslCare.Core.BuildOutput;
using WslCare.Core.Config;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.Core.Tests.Archive;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Actions;

/// <summary>A24 (#241) as root sees it: the account's own process does the work, and only a checked answer of it is counted.</summary>
public sealed class OldBuildOutputActionTests : IDisposable
{
    private const string Run = "20261006T120000Z-42";

    private readonly LinuxSandbox _sandbox = new("a24");

    public void Dispose() => _sandbox.Dispose();

    [Theory]
    [Critical]
    [InlineData(Run, 3, "")]
    [InlineData("20261006T120000Z-43", 0, "refused")]
    public async Task A24_counts_what_the_account_s_own_process_removed_in_this_run_only(string answeredFor, int counted, string failure)
    {
        _sandbox.Write("/etc/pam.d/runuser", ArchiveActionTests.SafeRunuserStack);
        var scan = new BuildOutputScanReport(SchemaVersion.Current, "buildOutput.scanMaxSeconds", 30, 3, 20_000_000_000, 9, [new("repo/App", 15_000_000_000, DateTimeOffset.UnixEpoch)], [], 0, "");
        var clean = new BuildOutputCleanReport(SchemaVersion.Current, answeredFor, "", 3, 19_000_000_000, 9, 1, 0, 0, []);
        var runner = new RecordingCommandRunner()
            .Script(argv => argv.Contains("scan"), RecordingCommandRunner.Exited(0, JsonSerializer.Serialize(scan, WslCareJsonContext.Compact.BuildOutputScanReport)))
            .Script(argv => argv.Contains("clean"), RecordingCommandRunner.Exited(0, JsonSerializer.Serialize(clean, WslCareJsonContext.Compact.BuildOutputCleanReport)));
        var context = new ActionContext(_sandbox.Paths, _sandbox.Files, new FixedTimeProvider(), ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config, RunTrigger.Timer, new TargetUserResult.Found(new TargetUser("me", 1000, "/home/me"), "test")) { RunId = Run };
        var action = new OldBuildOutput();
        var commands = ArchiveActionTests.Commands(action, runner, context);

        var preview = await action.PreviewAsync(context, commands, CancellationToken.None);
        var run = await action.RunAsync(context, preview, commands, CancellationToken.None);

        preview.Should().BeEquivalentTo(new { Available = true, Count = 3, Bytes = 20_000_000_000L });
        preview.Basis.Should().Contain("only a part").And.Contain("buildOutput.scanMaxSeconds");
        action.Trigger(preview, context.Config).Fired.Should().BeTrue();
        action.Trigger(preview with { Bytes = 9_000_000_000 }, context.Config).Fired.Should().BeFalse();
        run.Count.Should().Be(counted);
        (run.Failure.Length > 0, run.Failure.Contains(failure, StringComparison.Ordinal)).Should().Be((failure.Length > 0, true));
        runner.Commands.Should().OnlyContain(c => c.StartsWith("runuser -u me", StringComparison.Ordinal)).And.Contain(c => c.EndsWith($"build-output clean --run-id {Run} --budget-seconds 900 --json", StringComparison.Ordinal));
    }
}
