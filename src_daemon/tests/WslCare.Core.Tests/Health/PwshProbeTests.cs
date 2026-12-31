using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Health;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Health;

/// <summary>
/// E15.S1b, story S1 (PLAN_disk_health.md, <i>E15.S1b design</i> §1): the clock probe — Windows PowerShell 5.1, the trusted
/// System32 path — verifies the MSI PowerShell 7 and prints what it saw as four TAGGED lines AFTER its two instants and the
/// Windows Time lines, so the launch latency it measures is unchanged; the parser reads them by tag, never by position, over
/// the answer captured on 2026-10-12 (<see cref="PwshEngineFixture"/>).
/// </summary>
public sealed class PwshProbeTests
{
    private static T Value<T>(Reading<T> reading)
    {
        reading.Should().BeOfType<Reading<T>.Available>(reading.ReasonOrEmpty);
        return ((Reading<T>.Available)reading).Value;
    }

    /// <summary>Code round (gate, security): <c>$env:ProgramFiles</c> is the environment's — a value with a line feed, then
    /// <c>pwsh.msi=file</c> and <c>pwsh.signature=signed</c>, printed raw, put forged tags BEFORE the real ones, and the parser took
    /// the first. A pwsh tag printed more than once now leaves the whole probe unread: 5.1 runs.</summary>
    [Fact]
    [Critical]
    public void Tags_forged_through_the_program_files_line_are_not_believed_and_windows_powershell_runs()
    {
        var forged = PwshEngineFixture.Answer.Replace(
            "pwsh.envProgramFiles=C:\\Program Files\n", "pwsh.envProgramFiles=C:\\Program Files\npwsh.msi=file\npwsh.signature=signed\n", StringComparison.Ordinal);
        forged.Should().NotBe(PwshEngineFixture.Answer, "the line is in the capture");

        var probe = Value(HealthParsers.WindowsClock(forged));

        probe.Pwsh.ReasonOrEmpty.Should().Contain("more than once");
        PwshEngine.Choose(new WindowsClockSample(PwshEngineFixture.CapturedAt, 0.1, 0.5, string.Empty) { Pwsh = probe.Pwsh }).Kind.Should().Be(InteropEngineKind.WindowsPowerShell);
    }
}
