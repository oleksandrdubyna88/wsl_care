using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Actions.Engine;
using WslCare.Core.Collectors;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.Core.Status;
using WslCare.Core.Thresholds;
using WslCare.Core.Watch;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// #239 through the CLI, in-process, over a Windows layout and scripted drives: the Windows <c>watch</c> writes <c>volumes.json</c>, and the
/// Windows <c>status</c> judges <c>disk.volumeFree</c> from it with its real age, or reads the drives itself and says so.
/// </summary>
public sealed class WindowsVolumeTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

    private readonly WindowsSandbox _windows = new("windows-volumes");
    private readonly RecordingCommandRunner _commands = new();

    public void Dispose() => _windows.Dispose();

    private string SampleFile => $"{_windows.Paths.StateDirectory}\\volumes.json";

    /// <summary>D: has 5 of 195 GiB free: critical under the defaults.</summary>
    private static ScriptedVolumes Full() => ScriptedVolumes.Of(ScriptedVolumes.Volume("C", 953, 400), ScriptedVolumes.Volume("D", 195, 5));

    private static ScriptedVolumes Roomy() => ScriptedVolumes.Of(ScriptedVolumes.Volume("C", 953, 400), ScriptedVolumes.Volume("D", 195, 80));

    private CliHost Host(ScriptedVolumes drives, DateTimeOffset now) => On(_windows.Paths, _windows.Files, drives, now, root: false);

    /// <summary>Built over a Linux layout first: a host derives its probe from the layout, and the Windows one exists on Windows only.</summary>
    private CliHost On(IHostPaths paths, IFileSystem files, ScriptedVolumes drives, DateTimeOffset now, bool root)
    {
        var clock = new FixedTimeProvider(now);
        return new CliHost(ProcfsFixture.PathsAt("/nowhere"), files, clock, _commands) with
        {
            Paths = paths,
            Probe = new FakeProbe(paths.Side, clock),
            Processes = new FakeProcessTable(),
            Privilege = new ProcessPrivilege(root, "a test"),
            WindowsVolumes = drives,
            Wait = (_, _) => Task.CompletedTask,
        };
    }

    private static StatusReport Status(CliHost host)
    {
        var (exit, stdout, stderr) = CliRun.Over(host, "status", "--json");
        exit.Should().Be((int)ExitCode.Ok, stderr);
        return JsonSerializer.Deserialize(stdout, WslCareJsonContext.Default.StatusReport)!;
    }

    private static Verdict VolumeFree(StatusReport report) => report.Verdicts!.Should().ContainSingle(v => v.Id == "disk.volumeFree").Subject;

    [Fact]
    [Critical]
    public void The_watch_writes_a_sample_without_a_process_and_status_judges_it_with_its_real_age()
    {
        var abandoned = _windows.Write($"{SampleFile}.{new string('a', 32)}.tmp", "{", Now.AddHours(-1));
        var beingWritten = _windows.Write($"{SampleFile}.{new string('b', 32)}.tmp", "{", Now);
        var drives = Roomy();

        var (exit, stdout, stderr) = CliRun.Over(Host(Full(), Now), "watch", "--timer");
        var report = Status(Host(drives, Now.AddSeconds(150)));

        exit.Should().Be((int)ExitCode.Ok, stderr);
        stdout.Should().Contain("volumes sampled: 2");
        _commands.Requests.Should().BeEmpty("the reading starts no process");
        (File.Exists(abandoned), File.Exists(beingWritten)).Should().Be((false, true), "only a temp file that no write still owns is removed");
        drives.Calls.Should().Be(0, "a fresh sample is trusted");
        VolumeFree(report).Should().Match<Verdict>(v => v.Level == Level.Critical && v.Basis == new VerdictBasis(VerdictSource.Sample, null, Now, 150));
        report.Disk!.Lettered!.Single(v => v.Letter == "D").Should().Match<Core.Collect.LetteredVolumeReport>(v => v.Level == Level.Critical && v.FreeBytes == 5 * ScriptedVolumes.Gib);
        report.Disk.Available.Should().BeFalse("the virtual disks stay the distro's");
    }

    [Theory]
    [Critical]
    [InlineData(16, "", "16 min old")]
    [InlineData(-1, "", "in the future")]
    [InlineData(1, "{ \"schemaVersion\": 99, \"sampledAt\": \"2027-01-02T11:59:00+00:00\", \"volumes\": [] }", "schema 99")]
    [InlineData(1, "{ \"schemaVersion\": 1 }", "lacks its volumes")]
    [InlineData(1, "{ \"schemaVersion\": 1, \"sampledAt\": \"2027-01-02T11:59:00+00:00\", \"volumes\": [ { \"letter\": \"D\", \"size\": { \"bytes\": 200 }, \"free\": { \"bytes\": 400 } } ] }", "D: has more free bytes")]
    [InlineData(1, "half a fi", "not a volume sample")]
    public void Status_reads_the_drives_itself_when_the_sample_can_not_be_used_and_says_why(int ageMinutes, string content, string why)
    {
        CliRun.Over(Host(Roomy(), Now.AddMinutes(-ageMinutes)), "watch", "--timer");
        if (content.Length > 0)
        {
            _windows.Write(SampleFile, content, Now);
        }

        var before = File.ReadAllText(_windows.Real(SampleFile));

        var verdict = VolumeFree(Status(Host(Full(), Now)));

        verdict.Should().Match<Verdict>(v => v.Level == Level.Critical && v.Basis == new VerdictBasis(VerdictSource.Sample, null, Now, 0));
        verdict.Reason.Should().StartWith("read live by status (no watch sample within 15 min): ").And.Contain(why);
        File.ReadAllText(_windows.Real(SampleFile)).Should().Be(before, "status writes no sample");
    }

    /// <summary>Before the first watch, or on a computer without the watch task.</summary>
    [Fact]
    [Critical]
    public void Without_a_sample_and_without_an_answer_of_the_drives_the_verdict_is_unknown_and_no_volume_is_listed()
    {
        var report = Status(Host(ScriptedVolumes.Unread("the drives are not there"), Now));

        VolumeFree(report).Level.Should().Be(Level.Unknown);
        VolumeFree(report).Reason.Should().Contain("does not exist").And.Contain("the drives are not there");
        report.Disk!.Lettered.Should().BeNull("a table that was not read is absent, not empty");
    }

    [Fact]
    [Additional]
    public void The_two_settings_say_how_old_a_sample_may_be()
    {
        _windows.Write(_windows.Paths.UserConfigFile, """{ "disk": { "volumeSampleMaxAgePeriods": 6 } }""", Now);
        _windows.Write(_windows.Paths.MachineConfigFile, """{ "mcpWatchdog": { "periodMinutes": 2 } }""", Now);
        CliRun.Over(Host(Full(), Now), "watch", "--timer");

        VolumeFree(Status(Host(Roomy(), Now.AddMinutes(11)))).Level.Should().Be(Level.Critical);
        VolumeFree(Status(Host(Roomy(), Now.AddMinutes(13)))).Reason.Should().Contain("no watch sample within 12 min");
    }

    [Fact]
    [Critical]
    public void A_sample_that_can_not_be_written_is_reported_and_the_watch_goes_on()
    {
        var host = Host(Full(), Now) with { Files = new FailingVolumeWrites(_windows.Files, new IOException("the disk is full")) };

        var (exit, stdout, stderr) = CliRun.Over(host, "watch", "--timer", "--json");

        exit.Should().Be((int)ExitCode.Ok, stderr);
        var report = JsonSerializer.Deserialize(stdout, WslCareJsonContext.Default.WatchReport)!;
        report.Volumes.Should().Match<VolumeSampleReport>(v => !v.Written && v.Reason!.Contains("the disk is full"));
        report.Retention.Should().NotBeNull("the rest of the watch ran");
    }

    [Fact]
    [Critical]
    public void A_busy_watch_reads_no_drive_and_writes_no_sample()
    {
        var drives = Full();
        using var held = RunLock.TryTake(_windows.Paths, _windows.Files).Should().BeOfType<ExclusiveLock.Held>().Subject.Handle;

        CliRun.Over(Host(drives, Now), "watch", "--timer").Exit.Should().Be((int)ExitCode.Busy);

        drives.Calls.Should().Be(0);
        File.Exists(_windows.Real(SampleFile)).Should().BeFalse();
    }

    [Fact]
    [Critical]
    public void The_distro_binary_reads_no_windows_volume()
    {
        using var distro = new LinuxSandbox("distro-volumes");
        var drives = Full();
        var host = On(distro.Paths, distro.Files, drives, Now, root: true);

        var (exit, stdout, stderr) = CliRun.Over(host, "watch", "--timer", "--json");
        var report = Status(host);

        exit.Should().Be((int)ExitCode.Ok, stderr);
        JsonSerializer.Deserialize(stdout, WslCareJsonContext.Default.WatchReport)!.Volumes.Should().BeNull();
        drives.Calls.Should().Be(0);
        VolumeFree(report).Basis!.Source.Should().Be(VerdictSource.FullRun);
    }
}
