using System.Text.Json;

using FluentAssertions;

using WslCare.Cli;
using WslCare.Core.Json;
using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// WR-D3 end to end over the BUILT CLI (PLAN_windows_runner.md §3.2, §3.3): on the Windows binary <c>tasks run watch --json</c> really
/// supervises — it creates its OWN built binary suspended inside a kill-on-close job as <c>watch --timer --json</c>, resumes it there
/// and waits. Since WR-D4 that worker is the Windows watch: inside the SAME <see cref="ScenarioHome"/> sandbox (the worker inherits
/// <c>WSL_CARE_ROOT</c>) it samples into the sandboxed ledger, writes no history line, and its answer is the supervisor's stdout (WR-D3
/// review n4: this flow never starts a watch outside the sandbox). <c>tasks run archive</c> (WR-D5) supervises the archive body: the dry window previews, a real one runs
/// <c>archive run</c>, both inside the same sandbox. On the distro's binary the verb is refused with exit 2.
/// </summary>
public sealed class WindowsTasksRunFlows
{
    /// <summary>The REAL supervisor over the built binary on every Windows leg. Unelevated, the worker samples; on an ELEVATED runner
    /// (CI's Windows runner is one) the worker refuses itself with 81 and the supervisor passes that through — so CI still runs the
    /// supervisor end to end (own review M1).</summary>
    [Fact]
    [Additional]
    public async Task The_built_binary_supervises_its_own_watch_which_samples_into_the_sandbox()
    {
        WindowsWatchFlows.OnWindowsAsTheTestExecutable();
        using var home = WindowsWatchFlows.Home("tasks-run-watch");

        var result = await home.RunAsync("tasks", "run", "watch", "--json");

        if (Environment.IsPrivilegedProcess)
        {
            ElevatedWorkerRefused(home, result);
            return;
        }

        result.Exit.Should().Be((int)ExitCode.Ok, "the supervised worker's own code: the Windows watch sampled; {0}", result.Stderr);
        result.Stderr.Should().Contain("tasks run watch: the worker exited 0");
        WindowsWatchFlows.SampledOnly(home, JsonSerializer.Deserialize(result.Stdout, WslCareJsonContext.Default.WatchReport)!);
    }

    /// <summary>The supervisor itself refuses an elevated process (WR-T2 own review, minor 2): 81 before the staging sweep and before any
    /// worker, its own line, nothing written.</summary>
    private static void ElevatedWorkerRefused(ScenarioHome home, ChildResult result)
    {
        result.Exit.Should().Be((int)ExitCode.NotAsRoot, "the supervisor refuses an elevated process before it starts anything; {0}", result.Stderr);
        result.Stderr.Should().Contain("tasks run watch").And.Contain("elevated").And.Contain("Nothing was started");
        result.Stdout.Should().BeEmpty();
        File.Exists(home.Paths.Rules.Join(home.Paths.StateDirectory, Core.Mcp.McpCpuLedger.FileName)).Should().BeFalse("the refused worker sampled nothing");
        File.Exists(Core.Records.RunHistory.File(home.Paths)).Should().BeFalse();
    }
}
