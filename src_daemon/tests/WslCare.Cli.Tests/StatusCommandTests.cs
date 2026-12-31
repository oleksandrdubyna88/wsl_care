using System.Text.Json;

using FluentAssertions;

using WslCare.Core;
using WslCare.Core.Collectors;
using WslCare.Core.Files;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.Core.Status;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary><c>status [--json]</c> in-process (plan §6): the Linux probe over the captured 2026-10-02 tree,
/// on every OS, with the history and configuration of a sandbox.</summary>
public sealed class StatusCommandTests
{
    private const long KiB = 1024;
    private const long GiB = 1024 * 1024 * KiB;

    /// <summary>The root volume the captured tree is measured on: half full, below <c>thresholds.rootUsedWarnPercent</c> (80).
    /// Fixed, because the probe would otherwise measure the REAL drive holding the fixture — on 2026-10-10 the owner's D: at
    /// 83 % turned <c>disk.root</c> warn and failed a test about the verdict line, for a reason that test does not guard.</summary>
    private static readonly VolumeReadResult.Measured HalfFullRoot = new(100 * GiB, 50 * GiB, 50 * GiB);

    private static (CliHost Host, RecordingCommandRunner Runner) FixtureHost(SandboxHost sandbox, DateTimeOffset now) =>
        FixtureHost(sandbox, now, HalfFullRoot);

    private static (CliHost Host, RecordingCommandRunner Runner) FixtureHost(SandboxHost sandbox, DateTimeOffset now, VolumeReadResult root)
    {
        var paths = ProcfsFixture.PathsAt(ProcfsFixture.Root);
        var clock = new FixedTimeProvider(now);
        var runner = new RecordingCommandRunner();
        var files = new FixedRootVolume(ProcfsFixture.LinkOverlay(new Core.Files.PhysicalFileSystem(paths), ProcfsFixture.Root), paths.FilesystemRoot, root);
        var probe = new LinuxProbe(files, paths, clock);
        return (new CliHost(sandbox.Paths, sandbox.Files, clock, runner) { Probe = probe }, runner);
    }

    /// <summary>Answers ONE path's volume — the distro root's — with a fixed reading, and hands everything else on.</summary>
    private sealed class FixedRootVolume(IFileSystem inner, string root, VolumeReadResult answer) : DelegatingFileSystem(inner)
    {
        public override VolumeReadResult MeasureVolume(string path) =>
            string.Equals(path, root, StringComparison.Ordinal) ? answer : base.MeasureVolume(path);
    }

    private static StatusReport Report(string stdout) =>
        JsonSerializer.Deserialize(stdout, WslCareJsonContext.Default.StatusReport) ?? throw new InvalidOperationException("status --json printed null");

    [Fact]
    [Additional]
    public void Status_json_answers_the_fast_snapshot_with_the_schema_version_and_starts_no_process()
    {
        using var sandbox = new SandboxHost("status-json");
        var (host, runner) = FixtureHost(sandbox, ProcfsFixture.CapturedAt);

        var (exit, stdout, stderr) = CliRun.Over(host, "status", "--json");

        exit.Should().Be((int)ExitCode.Ok, stderr);
        var report = Report(stdout);
        report.SchemaVersion.Should().Be(SchemaVersion.Current);
        report.Side.Should().Be("wsl");
        report.Vm.Memory!.Total!.Bytes.Should().Be(47_066_772 * KiB);
        report.Vm.Containers!.Count.Should().Be(10);
        report.Vm.Processes!.Top.Should().HaveCount(30).And.Subject.First().Pid.Should().Be(5949);
        report.Vm.Unattributed!.State.Should().Be("remainder");
        report.Host.Available.Should().BeFalse();
        report.Host.Reason.Should().Be(LinuxProbe.HostIsTheOtherBinary);
        report.Slow.ContainerStats.Reason.Should().Be(LastFullRun.NoFullRunYet);
        runner.Requests.Should().BeEmpty("status is a fast snapshot: no docker stats, no powershell.exe (plan §15b #5)");
    }

    [Fact]
    [Critical]
    public void A_broken_configuration_layer_is_named_in_the_status_answer_and_status_still_answers()
    {
        using var sandbox = new SandboxHost("status-observe");
        sandbox.WriteUserConfig("{ not json");
        var (host, _) = FixtureHost(sandbox, ProcfsFixture.CapturedAt);

        var (exit, stdout, _) = CliRun.Over(host, "status", "--json");

        exit.Should().Be((int)ExitCode.Ok, "plan §15a #1: status and doctor carry configError and still answer");
        var report = Report(stdout);
        report.ObserveOnly.Should().BeTrue();
        report.ConfigError.Should().ContainSingle().Which.File.Should().Be(sandbox.Paths.UserConfigFile);
    }
}
