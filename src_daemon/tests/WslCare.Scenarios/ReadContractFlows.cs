using System.Text.Json;

using FluentAssertions;

using WslCare.Cli;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Files;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.Core.Status;
using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// E6.S0's read contract end to end over the BUILT CLI (plan §15j): <c>status --json</c>'s <c>running</c> block in every state
/// a scenario can stage against the REAL process table — and never a sweep, not even with the state directory unwritable;
/// <c>runs show</c> of a confirmed act (done, with its commands and exits), of the run that act swept (interrupted) and of a
/// stranger (unknown); <c>logs</c> / <c>runs</c> over a local day that crosses UTC midnight; A4's preview carrying all 387
/// names it selected; SIGHUP during a confirm recorded as <c>interrupted</c>; <c>--manual</c> with <c>--timer</c> refused.
/// </summary>
public sealed class ReadContractFlows
{
    private const string LinuxOnly = "the distro's binary: its actions (A4, A10) and its signals run on the Linux legs (and by hand in WSL)";

    private static StatusReport Status(ChildResult result) =>
        JsonSerializer.Deserialize(result.Stdout, WslCareJsonContext.Default.StatusReport) ?? throw new InvalidOperationException($"status printed null: {result.Stderr}");

    [Theory]
    [Critical]
    [InlineData("live", RunningStateName.Live)]
    [InlineData("wedged", RunningStateName.Wedged)]
    [InlineData("dead", RunningStateName.Dead)]
    [InlineData("unreadable", RunningStateName.Unreadable)]
    [InlineData("queued", RunningStateName.Queued)]
    public async Task Status_reads_each_staged_running_state_through_the_real_process_table(string staged, string expected)
    {
        using var home = new ScenarioHome($"running-{staged}");
        ReadContractScenes.Stage(home, staged);

        var result = await home.RunAsync("status", "--json");

        result.Exit.Should().Be((int)ExitCode.Ok, result.Stderr);
        var report = Status(result);
        report.Running!.State.Should().Be(expected, report.Running.Reason);
        report.SchemaVersion.Should().Be(1);
        report.Capabilities.Should().Equal(Capabilities.All);
        home.Calls.Should().BeEmpty("status starts no process");
    }

    /// <summary>§15j B2: SIGHUP — what a terminal or the wsl.exe relay delivers when it goes away — is a cancellation: the
    /// confirm stops, kills its child, and records itself <c>interrupted</c> with a detail naming SIGHUP.</summary>
    [Fact]
    [Critical]
    public async Task A_confirm_cut_off_by_SIGHUP_records_itself_interrupted_with_a_detail_naming_the_signal()
    {
        using var home = ReadContractScenes.Journal("act-sighup", vacuumDelayMilliseconds: 60_000);
        Assert.SkipUnless(OperatingSystem.IsLinux(), LinuxOnly);
        using var child = home.Start("act", "A10", "--confirm", "--json");
        (await RunningChild.WaitUntilAsync(() => home.Calls.Any(c => c.Argv.Contains("--vacuum-time=30d")), TimeSpan.FromSeconds(30))).Should().BeTrue("the vacuum started");

        child.Hangup();
        var result = await child.WaitAsync(TimeSpan.FromSeconds(30));

        result.Exit.Should().Be((int)ExitCode.Interrupted, result.Stderr);
        var files = new PhysicalFileSystem(home.Paths);
        var line = RunHistory.Read(home.Paths, files).Records.Should().ContainSingle().Subject;
        line.Outcome.Should().Be(RunOutcome.Interrupted);
        line.Reason.Should().Contain("SIGHUP");
        File.Exists(RunDetailStore.Absolute(home.Paths, line.DetailPath)).Should().BeTrue("the run's detail was written");
        // E6.S0 review D2: the detail names the action IN FLIGHT, interrupted — it held no action at all before.
        var detail = JsonSerializer.Deserialize(await File.ReadAllBytesAsync(RunDetailStore.Absolute(home.Paths, line.DetailPath), TestContext.Current.CancellationToken), WslCareJsonContext.Default.ActRunDetail)!;
        detail.Actions.Should().ContainSingle(a => a.Id == "A10").Which.Status.Should().Be(ActionStatus.Interrupted);
        line.Actions.Should().ContainSingle(a => a.Id == "A10").Which.Status.Should().Be(ActionStatus.Interrupted);
        File.Exists(RunningState.File(home.Paths)).Should().BeFalse("running.json goes when the run ends");
    }
}
