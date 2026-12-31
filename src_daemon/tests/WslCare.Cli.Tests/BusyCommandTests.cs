using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Files;
using WslCare.Core.Json;
using WslCare.Core.Status;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// E14 S6: <c>wsl-care busy [--json]</c> — the "machine busy" signal agents poll before a heavy step. It reads
/// <c>/proc/pressure/{cpu,io,memory}</c> and <c>/proc/loadavg</c> and nothing else; exit <c>0</c> is calm or unknown (go),
/// <see cref="ExitCode.MachineBusy"/> is busy (wait), naming which pressure crossed which key.
/// </summary>
public sealed class BusyCommandTests : IDisposable
{
    private readonly TempRoot _root = new("busy");

    public void Dispose() => _root.Dispose();

    private Core.Hosting.LinuxHostPaths Paths => ProcfsFixture.PathsAt(_root.Path);

    private void Pressure(string resource, double avg10, double avg60) =>
        _root.File($"proc/pressure/{resource}", FormattableString.Invariant($"some avg10={avg10:0.00} avg60={avg60:0.00} avg300=1.00 total=1000\nfull avg10=0.00 avg60=0.00 avg300=0.00 total=0\n"));

    private (int Exit, string Stdout, string Stderr) Busy(params string[] args) =>
        CliRun.Over(new CliHost(Paths, new PhysicalFileSystem(Paths), new FixedTimeProvider(), new RecordingCommandRunner()), ["busy", .. args]);

    private static BusyReport Report(string stdout) => JsonSerializer.Deserialize(stdout, WslCareJsonContext.Default.BusyReport)!;

    [Fact]
    [Additional]
    public void Busy_answers_83_with_its_reasons_and_calm_answers_0()
    {
        Pressure("cpu", 31, 28.5);
        Pressure("io", 5, 1.2);
        Pressure("memory", 0, 0);
        _root.File("proc/loadavg", "36.10 30.02 22.50 3/2101 99999\n");

        var (busyExit, busyJson, busyErr) = Busy("--json");
        Pressure("cpu", 0.1, 4.18);
        var (calmExit, calmJson, _) = Busy("--json");
        var (_, text, _) = Busy();

        busyExit.Should().Be((int)ExitCode.MachineBusy, busyErr);
        var busy = Report(busyJson);
        busy.State.Should().Be("busy");
        busy.Reasons.Should().ContainSingle().Which.Should().Be(new BusyReasonReport("cpu", "avg60", 28.5, 20, "thresholds.cpuPressureWarnPercent"));
        busy.Load.Should().Be(new LoadReport(true, null, 36.10, 30.02, 22.50));
        calmExit.Should().Be((int)ExitCode.Ok);
        Report(calmJson).Should().Match<BusyReport>(r => r.State == "calm" && r.Reasons.Count == 0 && r.Pressure.Cpu.Available);
        text.Should().StartWith("calm").And.Contain("cpu 4.18").And.NotContain("\n\n");
    }
}
