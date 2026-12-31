using FluentAssertions;

using WslCare.Core.Hosting;

namespace WslCare.Core.Tests.Hosting;

/// <summary>Plan §6 and §4.6 as paths, per OS — and the sandbox a test or a scenario run gets instead.</summary>
public sealed class HostPathsTests
{

    [Fact]
    [Additional]
    public void A_sandboxed_layout_keeps_every_path_under_the_root()
    {
        var paths = HostPaths.ForThisMachine(sandboxRoot: OperatingSystem.IsWindows() ? @"C:\sandbox\r1" : "/sandbox/r1");
        var root = OperatingSystem.IsWindows() ? @"C:\sandbox\r1" : "/sandbox/r1";

        var all = new[] { paths.Home, paths.StateDirectory, paths.LogDirectory, paths.TempDirectory, paths.MachineConfigFile, paths.UserConfigFile }
            .Concat(paths.AgentRoots).Concat(paths.GitRoots).Concat(paths.ClaudeTempRoots);

        all.Should().OnlyContain(p => paths.Rules.IsStrictlyUnder(p, root), "a sandbox must never reach a real folder");
        paths.MachineConfigFile.Should().NotBe(paths.UserConfigFile);
    }
}
