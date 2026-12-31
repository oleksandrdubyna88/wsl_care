using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Thresholds;

namespace WslCare.Core.Tests.Thresholds;

/// <summary>
/// E14 S6: is the machine too busy to START heavy work now? One pure rule, <see cref="MachineBusy.Judge"/>: cpu, io and memory
/// PSI <c>some avg60</c>, each against its key. BUSY when any crosses; CALM only when all three were read and none crosses;
/// UNKNOWN otherwise — an unread pressure is never calm (coai plan round 2026-10-09, finding 2).
/// </summary>
public sealed class MachineBusyTests
{
    private static readonly BusyLimits Limits = new(Cpu: 20, Io: 10, Memory: 10);

    private static Reading<Pressure> Psi(double avg60, double avg10 = 0) => Reading.Of(new Pressure(new PressureLine(avg10, avg60, 0, 0), Reading.Missing<PressureLine>("no full line")));

    [Theory]
    [Additional]
    [InlineData(31, 1, 0, "cpu", "thresholds.cpuPressureWarnPercent")]
    [InlineData(4, 12, 0, "io", "thresholds.ioPressureWarnPercent")]
    [InlineData(4, 1, 11, "memory", "thresholds.memoryPressureWarn")]
    public void A_cpu_io_or_memory_pressure_above_its_key_makes_the_machine_busy_naming_the_key(double cpu, double io, double memory, string resource, string key)
    {
        var judged = MachineBusy.Judge(new PressureSet(Psi(memory), Psi(io), Psi(cpu)), Limits);

        judged.State.Should().Be(BusyState.Busy);
        var reason = judged.Reasons.Should().ContainSingle().Subject;
        reason.Should().Be(new BusyReason(resource, MachineBusy.Window, resource switch { "cpu" => cpu, "io" => io, _ => memory }, resource switch { "cpu" => 20, "io" => 10, _ => 10 }, key));
    }
}
