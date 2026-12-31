using System.Text.Json;

using FluentAssertions;
using WslCare.Core;
using WslCare.Core.Collect;
using WslCare.Core.Collectors;
using WslCare.Core.Files;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.Core.Status;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary><c>collect</c>, <c>doctor</c> and <c>events follow</c> in-process: their answers, their exit codes, and
/// <c>status</c> reading back what <c>collect</c> recorded. Docker and the tools answer from the captured fixtures.</summary>
public sealed class FullRunCommandTests
{
    private static RecordingCommandRunner Tools() =>
        HealthFixture.Script(DockerFixture.Runner());

    private static CliHost Host(SandboxHost sandbox, IFileSystem files, RecordingCommandRunner runner, DateTimeOffset now)
    {
        var paths = ProcfsFixture.PathsAt(ProcfsFixture.Root);
        var clock = new FixedTimeProvider(now);
        var probe = new LinuxProbe(ProcfsFixture.LinkOverlay(new PhysicalFileSystem(paths), ProcfsFixture.Root), paths, clock);
        return new CliHost(sandbox.Paths, files, clock, runner) { Probe = probe };
    }

    private static CollectReport Collect(string stdout) =>
        JsonSerializer.Deserialize(stdout, WslCareJsonContext.Default.CollectReport) ?? throw new InvalidOperationException("collect --json printed null");

    [Fact]
    [Critical]
    public void Collect_json_records_the_run_and_status_then_reads_its_slow_parts_back_with_their_age()
    {
        using var sandbox = new SandboxHost("collect-json");
        var runner = Tools();
        var host = Host(sandbox, sandbox.Files, runner, DockerFixture.CapturedAt);

        var (exit, stdout, stderr) = CliRun.Over(host, "collect", "--json");

        exit.Should().Be((int)ExitCode.Ok, stderr);
        var report = Collect(stdout);
        report.SchemaVersion.Should().Be(SchemaVersion.Current);
        report.Recording.Should().Be("recorded");
        report.Detail!.Sample.Vm.Memory!.Total!.Bytes.Should().Be(47_066_772L * 1024, "the fast sample is in the detail");
        report.Detail.Docker.Rows.Should().Contain(r => r.Id == "A4" && r.Available);
        report.Detail.Thresholds.Should().Contain(v => v.Id == "memory.available");
        File.Exists(RunDetailStore.Absolute(sandbox.Paths, report.DetailFile!)).Should().BeTrue();
        runner.Requests.Select(r => r.Argv[0]).Should().Contain("docker").And.OnlyContain(e => e == "docker" || e == "systemctl" || e == "journalctl" || e == "timedatectl" || e == "powershell.exe" || e == "snap" || e == "curl");

        var later = Host(sandbox, sandbox.Files, new RecordingCommandRunner(), DockerFixture.CapturedAt.AddMinutes(30));
        var (statusExit, statusOut, _) = CliRun.Over(later, "status", "--json");

        statusExit.Should().Be((int)ExitCode.Ok);
        var status = JsonSerializer.Deserialize(statusOut, WslCareJsonContext.Default.StatusReport)!;
        status.Slow.ContainerStats.Should().Match<SlowPartReport>(p => p.Available && p.RunId == report.Detail.RunId.Text && p.AgeSeconds >= 1800);
        status.ContainerStarts!.Complete.Should().BeFalse("the follower has never run here, and the count says so");
    }

    private sealed class NotWritable(IFileSystem inner) : DelegatingFileSystem(inner)
    {
        public override WriteAccess ProbeWriteAccess(string directory) => new WriteAccess.NotWritable($"{directory}: permission denied (test)");
    }
}
