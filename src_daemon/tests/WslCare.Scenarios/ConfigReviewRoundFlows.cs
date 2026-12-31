using System.Text.Json.Nodes;

using FluentAssertions;

using WslCare.Cli;
using WslCare.Core.Hosting;

namespace WslCare.Scenarios;

/// <summary>Plan §15q, the E7.S0 review round, through the BUILT CLI: S4 (root's doctor text carries no terminal control from
/// a user layer), C1 (a refused layer never prunes the logs with the default retention), C2 (an unprivileged answer says
/// which values the root timer will ignore) and C3 (<c>config set</c> repairs a linked layer and prints what it wrote).</summary>
public sealed class ConfigReviewRoundFlows
{

    [Fact]
    [Critical]
    public async Task A_refused_configuration_never_prunes_the_logs_with_the_default_retention()
    {
        using var home = new ScenarioHome("review-prune");
        home.WriteFile(Path.GetRelativePath(home.WorkingDirectory, home.Paths.MachineConfigFile), "{ \"logging\": { \"retentionDays\": 0 }, not json");
        // Both roots a run may log to (the sandbox's /var/log is writable by the test, so an unprivileged run may use it).
        var olds = LogRoots(home).Select(root => Path.Combine(root, "2020-01-01")).ToList();
        foreach (var old in olds)
        {
            Directory.CreateDirectory(old);
            File.WriteAllText(Path.Combine(old, "wsl-care-00-00-00-1.log"), "an old run\n");
        }

        var status = await home.RunAsync("status", "--json");

        status.Exit.Should().Be((int)ExitCode.Ok);
        JsonNode.Parse(status.Stdout)!["observeOnly"]!.GetValue<bool>().Should().BeTrue();
        olds.Should().OnlyContain(old => Directory.Exists(old), "a run whose configuration was refused does not know the retention the admin chose");
        Directory.EnumerateFiles(home.SandboxRoot, "*.log", SearchOption.AllDirectories).Should().Contain(f => !f.Contains("2020-01-01"), "the run logged, so a prune would have run had the configuration been taken");
    }

    private static IReadOnlyList<string> LogRoots(ScenarioHome home) =>
        home.Paths is LinuxHostPaths linux ? [linux.UserLogDirectory, linux.LogDirectory] : [home.Paths.LogDirectory];
}
