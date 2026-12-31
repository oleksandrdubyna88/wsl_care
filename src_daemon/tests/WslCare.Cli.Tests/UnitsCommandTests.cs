using FluentAssertions;

using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>E7.S2c: <c>units dropin &lt;unit&gt;</c> renders the drop-in install.sh writes, from the machine configuration — and
/// <c>status --json</c> publishes the daemon values the extension mirrors as <c>limits</c>.</summary>
public sealed class UnitsCommandTests
{
    [Fact]
    [Additional]
    public void A_drop_in_says_the_machine_layer_s_timer_period_and_service_limits()
    {
        using var sandbox = new SandboxHost("units-dropin");
        sandbox.WriteMachineConfig("""{ "timer": { "periodHours": 8 }, "units": { "memoryMaxMb": 1536 } }""");

        var (timerExit, timer, timerErr) = CliRun.Over(sandbox, "units", "dropin", "wsl-care.timer");
        var (serviceExit, service, _) = CliRun.Over(sandbox, "units", "dropin", "wsl-care.service");

        timerExit.Should().Be((int)ExitCode.Ok, timerErr);
        CliRun.Lines(timer).Should().Contain(["[Timer]", "OnCalendar=", "OnCalendar=*-*-* 00/8:00:00", "RandomizedDelaySec=5min", "AccuracySec=1min"]);
        serviceExit.Should().Be((int)ExitCode.Ok);
        CliRun.Lines(service).Should().Contain(["[Service]", "Nice=19", "MemoryMax=1536M", "TimeoutStopSec=90"]);
    }
}
