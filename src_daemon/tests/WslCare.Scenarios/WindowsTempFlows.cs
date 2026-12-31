using System.Text.Json;

using FluentAssertions;

using WslCare.Cli;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// WR-T1 end to end over the BUILT CLI (PLAN_windows_runner.md §3.12): A23, the Windows <c>%TEMP%</c> cleanup, on the Windows binary
/// whose layout is a sandbox (<c>WSL_CARE_ROOT</c>) — its <c>%TEMP%</c> is a folder under the scenario's <see cref="TempRoot"/>, and
/// the real one is never resolved. The first Windows-side action through the real engine: an unelevated <c>act A23 --confirm</c>
/// deletes the old allowed tree, keeps a young one, a tree outside the allow-list and the <c>claude</c> folder, records the run where
/// the existing readers look, and an elevated process is refused. The distro's binary refuses A23 naming the Windows host.
/// </summary>
public sealed class WindowsTempFlows
{
    private static string Make(string temp, string relative, int daysOld, string file) => TempTrees.Make(temp, relative, daysOld, (file, daysOld));

    private static ActReport Report(ChildResult result) =>
        JsonSerializer.Deserialize(result.Stdout, WslCareJsonContext.Default.ActReport) ?? throw new InvalidOperationException($"act printed no report: {result.Stderr}");

    [Fact]
    [Critical]
    public async Task An_unelevated_confirm_deletes_the_old_allowed_tree_and_keeps_everything_else_and_records_the_run()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "A23 is the Windows binary's action: the Windows legs (the refusal is the other test)");
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "this account is elevated: the child would be refused, which the next test shows");
        using var home = new ScenarioHome("temp-a23");
        var temp = home.Paths.TempDirectory;
        temp.Should().StartWith(home.SandboxRoot, "the scenario's %TEMP% is a sandbox folder, never the real one");
        var old = Make(temp, "coai-old", 30, "a.txt");
        var young = Make(temp, "coai-young", 0, "b.txt");
        var other = Make(temp, "sometool-old", 30, "c.txt");
        var claude = Make(temp, "claude", 30, "log.txt");

        var result = await home.RunAsync("act", "A23", "--confirm", "--json");

        result.Exit.Should().Be((int)ExitCode.Ok, result.Stderr);
        var report = Report(result);
        report.Actions.Should().ContainSingle().Which.Status.Should().Be(ActionStatus.Ran);
        Directory.Exists(old).Should().BeFalse("old, owned, allowed");
        Directory.Exists(young).Should().BeTrue();
        Directory.Exists(other).Should().BeTrue("not on the allow-list");
        Directory.Exists(claude).Should().BeTrue("claude is never touched");
        report.RunId.Should().NotBeNullOrEmpty();
        File.Exists(RunHistory.File(home.Paths)).Should().BeTrue("the run is recorded where the existing readers look");
        File.Exists(Path.Combine(home.Paths.StateDirectory, "temp-cursor.json")).Should().BeTrue();

        var shown = await home.RunAsync("runs", "show", report.RunId!);
        shown.Exit.Should().Be((int)ExitCode.Ok, shown.Stderr);
        shown.Stdout.Should().Contain("A23");
    }
}
