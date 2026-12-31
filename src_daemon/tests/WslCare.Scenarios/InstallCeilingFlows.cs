using System.Runtime.Versioning;

using FluentAssertions;

using WslCare.FakeTool;

using static WslCare.Scenarios.InstallChecks;

namespace WslCare.Scenarios;

/// <summary>
/// <c>install.sh</c>'s ceilings (the retro review of PR #8, 2026-10-06): every wait the installer starts ends on the WALL clock —
/// a systemctl call that waits for a job, the health wait, a child that ignores SIGTERM — and every ceiling it reads from the
/// environment is a whole number of seconds or a refusal before anything runs. Also the line that says the first full run may take
/// minutes, before it starts. See <see cref="InstallFlows"/> for the harness.
/// </summary>
/// <remarks>Linux only: the script is POSIX sh over GNU coreutils and tar, which the Linux CI legs have and the Windows leg does
/// not. The timed flows measure on the real clock from where their wait BEGINS (a stamp the stub binary writes at its first
/// <c>doctor --json</c>), never the whole run: on a machine at load 100 the install's prelude alone took tens of seconds.
/// In <see cref="WallClock"/>, which runs alone (the retro round over PR #14, 2026-10-07): the health wait's ~17 s against 28 s
/// and the SIGTERM flow's ~20 s against 35 s are the same kind of budget as the upgrade wait's, which a parallel install class
/// pushed to 26.8 s and 34 s against its 24 s; no bound was loosened.</remarks>
[SupportedOSPlatform("linux")]
[Collection(WallClock.Name)]
public sealed class InstallCeilingFlows
{
    private const string SystemctlSeconds = "WSL_CARE_INSTALL_SYSTEMCTL_SECONDS";

    /// <summary>G2: on WSL Ubuntu sysstat.service is Type=oneshot with TimeoutStartUSec=infinity and JobTimeoutUSec=infinity, so
    /// <c>systemctl enable --now sysstat.service atop.service</c> had no ceiling. Here it never answers (45 s, standing for
    /// forever): the install fails at its ceiling, naming the step and saying the job may still be running.</summary>
    [Fact]
    [Additional]
    public async Task A_systemctl_job_that_never_finishes_fails_the_install_at_its_ceiling_naming_the_step()
    {
        Linux();
        using var world = new InstallWorld("systemctl-hangs");
        world.Variables[SystemctlSeconds] = "8";
        world.Override(new FakeAnswer("systemctl", ["enable", "--now", "sysstat.service", "atop.service"], 0, string.Empty, string.Empty, DelayMilliseconds: 45_000));

        var result = await world.RunAsync();

        FailedAt(result, "enable-units");
        // Said only when `timeout` ended the call (124 / 137): the call was cut at its ceiling, not waited out — the run's wall
        // time is not asserted, because on a loaded machine the install's own prelude moves it by tens of seconds.
        result.Stderr.Should().Contain("systemctl enable --now sysstat.service atop.service did not finish within 8s")
            .And.Contain("the systemd job may still be running");
        world.CallsOf("wsl-care").Select(c => string.Join(' ', c.Argv)).Should().NotContain("collect", "the failed step stops the run");
    }
}
