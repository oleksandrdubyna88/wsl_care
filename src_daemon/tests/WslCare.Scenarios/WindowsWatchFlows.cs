using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Actions.Engine;
using WslCare.Core.Json;
using WslCare.Core.Mcp;
using WslCare.Core.Records;
using WslCare.Core.Watch;

namespace WslCare.Scenarios;

/// <summary>
/// WR-D4 of PLAN_windows_runner.md §3.2 over the BUILT Windows binary, in a <see cref="ScenarioHome"/> (every path under
/// <c>WSL_CARE_ROOT</c>): <c>watch --timer --json</c> samples the Windows MCP servers into the SANDBOXED ledger and writes no history
/// line — A22 is not built, so the timer branch acts on nothing and the dry-run week is not started. The servers it counts are this
/// test runner itself (the sandbox's user layer lists its program name), so one reading exists on any machine; the process table is
/// only read. An elevated process — here the sandbox's own privilege claim — is refused with exit 81 before anything is written.
/// </summary>
public sealed class WindowsWatchFlows
{
    /// <summary>This test runner's program name (<c>WslCare.Scenarios</c> when run as its executable).</summary>
    private static string Runner => Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? string.Empty);

    /// <summary>The Windows legs, run as the test executable — or skipped, naming why.</summary>
    internal static void OnWindowsAsTheTestExecutable()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the Windows binary's watch: the Windows legs");
        Assert.SkipWhen(Runner is "" or "dotnet", "the flow counts this runner's own process as the MCP server; run the test executable");
    }

    /// <summary>A sandbox whose user layer has the Windows watch count this test runner as an MCP server.</summary>
    internal static ScenarioHome Home(string purpose)
    {
        var home = new ScenarioHome(purpose);
        Directory.CreateDirectory(Path.GetDirectoryName(home.Paths.UserConfigFile)!);
        File.WriteAllText(home.Paths.UserConfigFile, $$"""{ "mcpServers": { "programs": ["{{Runner}}"] } }""");
        return home;
    }

    /// <summary>The sandbox's ledger, read as the Windows binary reads it.</summary>
    internal static McpCpuFile Ledger(ScenarioHome home)
    {
        var file = home.Paths.Rules.Join(home.Paths.StateDirectory, McpCpuLedger.FileName);
        return JsonSerializer.Deserialize(File.ReadAllBytes(file), WslCareJsonContext.Compact.McpCpuFile)!;
    }

    /// <summary>What every sampling-only Windows watch leaves: the ledger with this runner's reading, no history line, no detail, no
    /// dry-run stamp.</summary>
    internal static void SampledOnly(ScenarioHome home, WatchReport report)
    {
        report.Outcome.Should().Be("sampled", report.Reason);
        report.Reason.Should().Be(WatchRun.NoWindowsAct);
        report.LedgerRecorded.Should().BeTrue(report.LedgerReason);
        report.Act.Should().BeNull();
        Ledger(home).Entries.Select(e => e.Pid).Should().Contain(Environment.ProcessId, "this runner is the one server the sandbox lists");
        File.Exists(RunHistory.File(home.Paths)).Should().BeFalse("until A22 the Windows watch writes no history line");
        Directory.Exists(RunDetailStore.Root(home.Paths)).Should().BeFalse();
        File.Exists(DryRunWindow.File(home.Paths)).Should().BeFalse("a watch with nothing to act on never starts the dry-run week");
    }
}
