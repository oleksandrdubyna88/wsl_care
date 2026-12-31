using System.Runtime.Versioning;

using FluentAssertions;

using WslCare.Core.Actions;

using static WslCare.Scenarios.InstallChecks;

namespace WslCare.Scenarios;

/// <summary><c>install.sh --set-default-user</c> and <c>/etc/wsl.conf</c> (E4.S1): never written without the flag, a default
/// user added and read back by the daemon, an existing one kept, the refusals — and the installer and the daemon reading the
/// same user from every shape. See <see cref="InstallFlows"/> for the harness.</summary>
/// <remarks>Linux only: the script is POSIX sh over GNU coreutils and tar, which the Linux CI legs have and the Windows
/// leg does not. Run by hand in WSL from a copy of the worktree under <c>/tmp</c>, as the test user — never as root, so a
/// path that escaped the prefix would be refused by the operating system.</remarks>
[SupportedOSPlatform("linux")]
public sealed class InstallDefaultUserFlows
{

    [Fact]
    [Critical]
    public async Task With_the_flag_and_no_default_user_wsl_conf_gains_one_that_the_daemon_reads_back()
    {
        Linux();
        using var world = new InstallWorld("wslconf-write");
        const string conf = "[boot]\nsystemd=true\n";
        world.Write("/etc/wsl.conf", conf);

        var result = await world.RunAsync("--set-default-user", "alice");

        Succeeded(result);
        var written = File.ReadAllText(world.At("/etc/wsl.conf"));
        written.Should().StartWith(conf, "what was there stays").And.EndWith("[user]\ndefault=alice\n");
        TargetUserDiscovery.DefaultUser(written).Should().Be("alice", "the daemon's own reader finds the user the installer wrote");
        File.GetUnixFileMode(world.At("/etc/wsl.conf")).Should().Be(InstallWorld.Regular);
        result.Stdout.Should().Contain("In WSL it also becomes the login");
    }

    [Fact]
    [Additional]
    public async Task With_the_flag_an_existing_default_user_is_never_rewritten()
    {
        Linux();
        using var world = new InstallWorld("wslconf-keep");
        const string conf = "[user]\ndefault=zed\n";
        world.Write("/etc/wsl.conf", conf);

        var result = await world.RunAsync("--set-default-user", "alice");

        Succeeded(result);
        File.ReadAllText(world.At("/etc/wsl.conf")).Should().Be(conf);
        result.Stdout.Should().Contain("names the default user \"zed\"");
        result.Stderr.Should().Contain("--set-default-user alice ignored");
    }

    /// <summary>#255: on a plain Linux machine the installer refuses the name of a distribution, and its advice names no command of WSL.</summary>
    [Fact]
    [Critical]
    public async Task On_a_server_the_installer_refuses_a_distribution_name_and_gives_no_WSL_command()
    {
        Linux();
        using var world = new InstallWorld("server-words");
        world.Write("/proc/sys/kernel/osrelease", "6.8.0-88-generic\n");
        var before = world.Tree();

        var refused = await world.RunAsync("--distro-name", "Ubuntu");

        refused.Exit.Should().NotBe(0);
        refused.Stderr.Should().Contain("--distro-name is for WSL only");
        world.Tree().Should().Equal(before, "a refusal changes nothing");

        // The documented line gives an empty name outside WSL, where the variable is not set.
        var installed = await world.RunAsync("--distro-name", "");

        Succeeded(installed);
        installed.Stdout.Should().Contain("With several, only what belongs to the machine itself is cleaned").And.NotContain("wsl.exe");

        using var second = new InstallWorld("server-user");
        second.Write("/proc/sys/kernel/osrelease", "6.8.0-88-generic\n");
        var named = await second.RunAsync("--set-default-user", "alice");

        Succeeded(named);
        named.Stdout.Should().Contain("the timer cleans for that account").And.NotContain("wsl --terminate");
    }
}
