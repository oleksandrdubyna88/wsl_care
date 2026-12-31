using System.Runtime.Versioning;

using FluentAssertions;

using WslCare.TestSupport;

using static WslCare.Scenarios.InstallChecks;

namespace WslCare.Scenarios;

/// <summary><c>install.sh</c> over an installed daemon (E4.S1, E6.S1 — plan §15k #16): the follower restarted onto the new
/// binary, the binary renamed over the old one in one step, and never under a run in flight. See
/// <see cref="InstallFlows"/> for the harness. The wait's flows that hold a budget on the real clock are
/// <see cref="InstallUpgradeWallClockFlows"/>, which runs alone; the helpers they share stay here.</summary>
/// <remarks>Linux only: the script is POSIX sh over GNU coreutils and tar, which the Linux CI legs have and the Windows
/// leg does not. Run by hand in WSL from a copy of the worktree under <c>/tmp</c>, as the test user — never as root, so a
/// path that escaped the prefix would be refused by the operating system.</remarks>
[SupportedOSPlatform("linux")]
public sealed class InstallUpgradeFlows
{
    [Fact]
    [Critical]
    public async Task An_upgrade_restarts_the_running_follower_onto_the_new_binary()
    {
        Linux();
        using var world = new InstallWorld("upgrade");
        // Executable, as an installed binary is: one that cannot be started is no answer, and the wait refuses (retro of PR #11).
        // Its "old" is an answer with no running block — a binary older than E6.S0 — so nothing is in flight.
        Installed(world, "#!/bin/sh\necho old\n", InstallWorld.Executable);
        world.Override("systemctl", ["try-restart", "wsl-care-events.service"], 0);

        Succeeded(await world.RunAsync());

        File.ReadAllText(world.At(InstallWorld.BinaryPath)).Should().Be(world.StubScript());
        world.CallsOf("systemctl").Select(c => string.Join(' ', c.Argv)).Should().ContainInOrder(
            "daemon-reload", "try-restart wsl-care-events.service", string.Join(' ', EnableOurUnits));
    }

    /// <summary>The daemon's own update writes the same files. It holds its lock as .NET does, an exclusive open.</summary>
    [Fact]
    [Critical]
    public async Task An_upgrade_replaces_nothing_while_the_daemon_updates_itself()
    {
        Linux();
        using var world = new InstallWorld("upgrade-update-runs");
        const string old = "#!/bin/sh\necho old\n";
        Installed(world, old, InstallWorld.Executable);

        world.Write("/run/wsl-care-update.lock", string.Empty);
        ChildResult refused;
        using (new FileStream(world.At("/run/wsl-care-update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            refused = await world.RunAsync();
        }

        FailedAt(refused, "install-binary");
        refused.Stderr.Should().Contain("is running");
        File.ReadAllText(world.At(InstallWorld.BinaryPath)).Should().Be(old);
    }

    /// <summary>E6.S1 review S4: the wait failed OPEN — a status that crashed, timed out or printed nothing read as "nothing in
    /// flight" and the upgrade went ahead under whatever was running. No answer counts as in flight now; only an answer without a
    /// running block (a binary older than E6.S0) proceeds.</summary>
    [Theory]
    [Critical]
    [InlineData("#!/bin/sh\nexit 70\n")]
    [InlineData("#!/bin/sh\nexit 0\n")]
    public async Task An_upgrade_whose_installed_binary_gives_no_status_answer_waits_then_refuses(string oldBinary)
    {
        Linux();
        using var world = new InstallWorld("upgrade-no-answer") { RunWaitSeconds = "0" };
        world.Write(InstallWorld.BinaryPath, oldBinary);
        File.SetUnixFileMode(world.At(InstallWorld.BinaryPath), InstallWorld.Executable);
        world.Link(InstallWorld.LinkPath, InstallWorld.BinaryPath);

        var result = await world.RunAsync();

        FailedAt(result, "upgrade-wait");
        result.Stderr.Should().Contain("the installed binary gave no status answer");
        // coai E6 code round #5: the binary cannot answer, so advice that runs it again is useless — the manual escape is named.
        result.Stderr.Should().Contain("remove /var/lib/wsl-care/running.json and /var/lib/wsl-care/requests/*.json by hand")
            .And.Contain("WSL_CARE_INSTALL_SKIP_RUN_WAIT=1").And.NotContain("sudo wsl-care collect");
        File.ReadAllText(world.At(InstallWorld.BinaryPath)).Should().Be(oldBinary);
    }

    /// <summary>coai E6 code round #1: the wait decides from the STATE, never from the layout — each running-state golden (what
    /// the binary really prints) is put through the real guard: none / dead proceed, every other state waits, and a state with no
    /// decision here fails this test before it can silently switch the wait off.</summary>
    private static readonly IReadOnlyDictionary<string, bool> Waits = new Dictionary<string, bool>(StringComparer.Ordinal)
    {
        [Core.Status.RunningStateName.None] = false,
        [Core.Status.RunningStateName.Dead] = false,
        [Core.Status.RunningStateName.Queued] = true,
        [Core.Status.RunningStateName.Live] = true,
        [Core.Status.RunningStateName.Wedged] = true,
        [Core.Status.RunningStateName.Unknown] = true,
        [Core.Status.RunningStateName.Unreadable] = true,
    };

    public static TheoryData<string> StatusGoldens() =>
        [.. Directory.GetFiles(Path.Combine(ShippedFiles.RepositoryRoot, "contracts", "golden", "head"), "status*.json").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

    [Theory]
    [Critical]
    [MemberData(nameof(StatusGoldens))]
    public async Task The_upgrade_wait_decides_every_running_state_golden_by_its_state_never_by_its_layout(string golden)
    {
        Linux();
        var path = Path.Combine(ShippedFiles.RepositoryRoot, "contracts", "golden", "head", golden);
        var state = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!["running"]!["state"]!.GetValue<string>();
        Waits.Should().ContainKey(state, $"{golden} holds a state with no decision");
        foreach (var compact in new[] { false, true })
        {
            using var world = new InstallWorld($"upgrade-golden-{state}-{(compact ? "compact" : "indented")}") { RunWaitSeconds = "0" };
            var text = compact ? System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.ToJsonString() : File.ReadAllText(path);
            world.Write(InstallWorld.BinaryPath, $"#!/bin/sh\ncat '{world.Answer($"{golden}.{compact}", text)}'\n");
            File.SetUnixFileMode(world.At(InstallWorld.BinaryPath), InstallWorld.Executable);
            world.Link(InstallWorld.LinkPath, InstallWorld.BinaryPath);
            world.Override("systemctl", ["try-restart", "wsl-care-events.service"], 0);

            var result = await world.RunAsync();

            if (Waits[state])
            {
                FailedAt(result, "upgrade-wait");
                result.Stderr.Should().Contain($"a wsl-care run is {state}", $"{golden} ({(compact ? "compact" : "indented")})");
            }
            else
            {
                Succeeded(result);
            }
        }
    }

    // ---------- the retro review of PR #11 (2026-10-06): the wait ends AT its deadline ----------

    internal static void Installed(InstallWorld world, string binary, UnixFileMode mode)
    {
        world.Write(InstallWorld.BinaryPath, binary);
        File.SetUnixFileMode(world.At(InstallWorld.BinaryPath), mode);
        world.Link(InstallWorld.LinkPath, InstallWorld.BinaryPath);
    }
}
