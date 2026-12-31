using System.Text;

using FluentAssertions;
using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// E7.S2 in-process over the distro's layout (plan §15q D4, R2): <c>config set aiAgents.extra -</c> reads the list from stdin and
/// judges every entry against the disk before writing; <c>agents probe</c> refuses root naming uid 0 and the fix; the two-phase
/// host (review M1) rebuilds the deletion policy over the manual agents' folders.
/// </summary>
public sealed class AgentsCommandTests : IDisposable
{
    private static readonly ProcessPrivilege Root = new(true, "a test says so");

    private readonly LinuxSandbox _sandbox = new("agents-cmd");

    public void Dispose() => _sandbox.Dispose();

    private CliHost Host(string stdin = "") =>
        new CliHost(_sandbox.Paths, _sandbox.Files, new FixedTimeProvider(), new RecordingCommandRunner())
        {
            // Explicit: a CI runner may be elevated, and the probe and config set refuse a root process (exit 81).
            Privilege = new ProcessPrivilege(false, "a test says this process is not root"),
            StandardInput = () => new MemoryStream(Encoding.UTF8.GetBytes(stdin)),
            Rewire = static (paths, host) => (new PhysicalFileSystem(paths) { TrustedStateOwner = RegularFiles.EffectiveUid(), OwnersAreThisProcess = true }, host.Signals),
        };

    private static string Extra(string folder) =>
        $$"""[{ "cli": "/home/me/.local/bin/mycli", "side": "wsl", "name": "mycli", "dataFolders": ["{{folder}}"], "sessionGlob": "" }]""";

    /// <summary>Plan §15q D4, review C3: the probe never runs as root — refused whole with its own code, naming uid 0 and the fix.</summary>
    [Fact]
    [Additional]
    public void Agents_probe_as_root_is_refused_naming_uid_0_and_the_default_user_fix()
    {
        _sandbox.Executable("/home/me/.local/bin", "mycli");

        var probe = CliRun.Over(Host() with { Privilege = Root }, "agents", "probe", "/home/me/.local/bin/mycli", "--json");

        probe.Exit.Should().Be((int)ExitCode.NotAsRoot);
        probe.Stdout.Should().BeEmpty();
        probe.Stderr.Should().Contain("not as uid 0").And.Contain("--set-default-user").And.Contain("Nothing was looked at");
    }

    /// <summary>Review M1: phase one built the deletion policy before the configuration was read; phase two rebuilds it over the
    /// manual agents' folders — a delete under one is refused by the run's file system, and allowed by phase one's.</summary>
    [Fact]
    [Critical]
    public void The_second_phase_of_the_host_protects_the_manual_agents_folders()
    {
        var inside = _sandbox.Write("/home/me/.mycli/data/x.bin", "x");
        _sandbox.Write("/home/me/.config/wsl-care/config.json", $$"""{ "aiAgents": { "extra": {{Extra("/home/me/.mycli")}} } }""");
        var first = Host();
        var folder = Path.GetDirectoryName(inside)!;
        var scope = new DeletionScope(_sandbox.Paths.DistroPath("/home/me/.mycli"), "a test");

        var (second, _) = first.WithAgentExtras(first.LoadConfig());

        second.Paths.AgentRoots.Select(Path.GetFullPath).Should().Contain(Path.GetFullPath(_sandbox.Paths.DistroPath("/home/me/.mycli")));
        second.Files.DeleteDirectory(folder, scope).Should().BeOfType<DeletionVerdict.Refused>();
        Directory.Exists(folder).Should().BeTrue();
        first.Files.DeleteDirectory(folder, scope).Should().NotBeOfType<DeletionVerdict.Refused>("phase one's policy predates the extras — what phase two exists to fix");
    }
}
