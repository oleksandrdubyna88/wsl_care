using FluentAssertions;

using WslCare.Core.Config;
using WslCare.Core.Doctor;
using WslCare.Core.Docker;
using WslCare.Core.Events;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Processes;
using WslCare.Core.Records;
using WslCare.Core.Systemd;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Doctor;

/// <summary><c>doctor</c> (plan §6): healthy only when nothing is a problem; each part says what it found; it asks
/// the tools read-only questions and writes nothing.</summary>
public sealed class DoctorTests : IDisposable
{
    private static readonly DateTimeOffset Now = FixedTimeProvider.DefaultNow;
    private readonly TempRoot _root = new("doctor");

    public void Dispose() => _root.Dispose();

    private LinuxHostPaths Paths => new(LinuxEnvironment.Sandboxed(_root.Path));

    private static RecordingCommandRunner Runner(string unitState = "active")
    {
        var runner = new RecordingCommandRunner { Default = new CommandOutcome.FailedToStart("not scripted") }
            .Script(DockerCommands.Version.Argv, 0, DockerFixture.Read("version.out"))
            .Script(SystemdCommands.Version.Argv, 0, HealthFixture.Read("systemctl-version.out"));
        foreach (var unit in DoctorRun.Units)
        {
            runner.Script(SystemdCommands.ShowUnit(unit).Argv, 0, $"Id={unit}\nLoadState=loaded\nActiveState={unitState}\nSubState=running\nUnitFileState=enabled\n");
        }

        return runner;
    }

    private void Installed(DateTimeOffset lastRun, DateTimeOffset? covered)
    {
        var paths = Paths;
        var files = new PhysicalFileSystem(paths);
        var id = RunId.New(lastRun, 1);
        RunDetailStore.Write(paths, files, id, """{"schemaVersion":1}"""u8);
        new RunRecordWriter(paths, files).Append(new RunRecord(1, id, RunTrigger.Timer, lastRun, lastRun, RunOutcome.Completed, [], RunKind.Collect) { Detail = RunDetailStore.RelativePath(id) });
        if (covered is { } at)
        {
            new ContainerStartsStore(paths, files).Append(new CoverageLine.Covered(at));
        }

        File.SetLastWriteTimeUtc(_root.File("var/log/sysstat/sa02", "x"), Now.AddMinutes(-10).UtcDateTime);
        File.SetLastWriteTimeUtc(_root.File("var/log/atop/atop_20261002", "x"), Now.AddMinutes(-10).UtcDateTime);
        _root.File("proc/sys/kernel/osrelease", "6.18.33.2-microsoft-standard-WSL2\n");
    }

    private Task<DoctorReport> RunAsync(RecordingCommandRunner runner) =>
        new DoctorRun(Paths, new PhysicalFileSystem(Paths), runner, new FixedTimeProvider(Now))
            .RunAsync(ConfigLoader.Load(Paths, new PhysicalFileSystem(Paths)), "0.0.0", CancellationToken.None);

    [Fact]
    [Additional]
    public async Task An_installation_doing_its_job_is_healthy_and_names_its_versions()
    {
        Installed(lastRun: Now.AddHours(-1), covered: Now.AddMinutes(-3));

        var report = await RunAsync(Runner());

        report.Checks.Where(c => c.State == DoctorRun.Problem).Should().BeEmpty();
        report.Healthy.Should().BeTrue();
        report.Checks.Single(c => c.Id == "root").State.Should().Be(DoctorRun.NotChecked);
        report.Versions.Select(v => v.Component).Should().Contain(["wsl-care", "docker", "systemd", "kernel"]);
        report.Versions.Single(v => v.Component == "kernel").Version.Should().Be("6.18.33.2-microsoft-standard-WSL2");
    }

    [Fact]
    [Critical]
    public async Task A_stale_last_run_a_stopped_unit_a_silent_follower_and_a_stopped_collector_are_each_a_named_problem()
    {
        Installed(lastRun: Now.AddHours(-6), covered: Now.AddHours(-2));
        File.SetLastWriteTimeUtc(_root.File("var/log/sysstat/sa02", "x"), Now.AddHours(-3).UtcDateTime);
        File.SetLastWriteTimeUtc(_root.File("var/log/atop/atop_20261002", "x"), Now.AddHours(3).UtcDateTime);

        var report = await RunAsync(Runner(unitState: "inactive"));

        report.Healthy.Should().BeFalse();
        report.Checks.Single(c => c.Id == "collector.atop").State.Should().Be(DoctorRun.Unknown, "a sample from the future has no known age (#258)");
        report.Checks.Where(c => c.State == DoctorRun.Problem).Select(c => c.Id).Should().Contain(["lastRun", "unit.wsl-care.timer", "unit.wsl-care-watch.timer", "unit.wsl-care-events.service", "eventsFollower", "collector.sysstat"], "E14 S2b: a stopped watch timer is a problem too — A19 would act on the 4-hour timer only");
    }

    /// <summary>#270: the installer waits for a healthy doctor, so on a machine without Docker it ended as FAILED. A Docker that is
    /// there and does not answer is still a problem.</summary>
    [Theory]
    [Critical]
    [InlineData(false, false, DoctorRun.NotChecked)]
    [InlineData(false, true, DoctorRun.NotChecked)]
    [InlineData(true, false, DoctorRun.Problem)]
    [InlineData(true, true, DoctorRun.Problem)]
    public async Task Without_docker_a_follower_that_recorded_nothing_is_no_problem_and_with_it_it_is(bool dockerFound, bool anOldRecord, string expected)
    {
        Installed(lastRun: Now.AddHours(-1), covered: anOldRecord ? Now.AddDays(-30) : null);

        var report = await RunAsync(Runner().Script(DockerCommands.Version.Argv, new CommandOutcome.FailedToStart("no docker") { NotFound = !dockerFound }));

        report.Checks.Single(c => c.Id == "eventsFollower").State.Should().Be(expected);
        report.Healthy.Should().Be(!dockerFound);
    }

    /// <summary>The PR #16 retro round (consultation 0d924598): <c>lastRun</c> speaks of the last full run, so frequent <c>act</c>
    /// lines must not hide a timer that stopped running full checks.</summary>
    [Fact]
    [Additional]
    public async Task A_fresh_act_line_never_hides_a_stale_full_check()
    {
        Installed(lastRun: Now.AddHours(-6), covered: Now.AddMinutes(-3));
        var act = RunId.New(Now.AddMinutes(-10), 2);
        new RunRecordWriter(Paths, new PhysicalFileSystem(Paths)).Append(new RunRecord(1, act, RunTrigger.Manual, Now.AddMinutes(-10), Now.AddMinutes(-9), RunOutcome.Completed, [], RunKind.Act));

        var check = (await RunAsync(Runner())).Checks.Single(c => c.Id == "lastRun");

        check.State.Should().Be(DoctorRun.Problem, $"the newest FULL check is 6 h old, whatever acted since ({check.Detail})");
        check.Detail.Should().Contain(RunId.New(Now.AddHours(-6), 1).Text, "the message names the full check it judged").And.NotContain(act.Text);
    }

    /// <summary>Every prefix of the contract, read from <see cref="HistoryReasons.NotAFullCheckWithoutKind"/> — never retyped, so
    /// a prefix added later gets its doctor case (PR #44, third gate round: a hand list had missed the fourth).</summary>
    public static TheoryData<string> NotAFullCheckPrefixes => [.. HistoryReasons.NotAFullCheckWithoutKind.Select(p => p.Prefix)];

    /// <summary>E7.S2c: the timer's period is ONE key; a machine layer that changes it after the install leaves the installed
    /// drop-in saying the old period — doctor names that, and what the configuration wants.</summary>
    [Fact]
    [Additional]
    public async Task A_timer_drop_in_that_no_longer_matches_the_machine_configuration_is_a_named_problem()
    {
        Installed(lastRun: Now.AddHours(-1), covered: Now.AddMinutes(-3));
        WriteDropIns();
        _root.File("etc/wsl-care/config.json", """{ "timer": { "periodHours": 6 } }""");

        var report = await TunedRunAsync(Runner());

        var check = report.Checks.Single(c => c.Id == "unitConfig");
        check.State.Should().Be(DoctorRun.Problem);
        check.Detail.Should().Contain("wsl-care.timer").And.Contain("OnCalendar=*-*-* 00/6:00:00").And.Contain("run install.sh again");
        report.Healthy.Should().BeFalse();
    }

    /// <summary>What install.sh writes under the defaults.</summary>
    private void WriteDropIns()
    {
        foreach (var unit in UnitDropIns.Units)
        {
            _root.File($"etc/systemd/system/{unit}.d/{UnitDropIns.FileName}", UnitDropIns.Defaults(unit));
        }
    }

    /// <summary>The run as <c>Program.Main</c> makes it: the loaded configuration is the process's tuning.</summary>
    private async Task<DoctorReport> TunedRunAsync(RecordingCommandRunner runner)
    {
        // The machine layer is root's file on Linux: this sandbox's own files stand in for it, as SandboxHost's do.
        var trusted = new PhysicalFileSystem(Paths) { TrustedStateOwner = RegularFiles.EffectiveUid(), OwnersAreThisProcess = true };
        var loaded = ConfigLoader.Load(Paths, trusted);
        loaded.Errors.Should().BeEmpty();
        using (Tuning.Use(loaded.Config))
        {
            return await new DoctorRun(Paths, new PhysicalFileSystem(Paths), runner, new FixedTimeProvider(Now)).RunAsync(loaded, "0.0.0", CancellationToken.None);
        }
    }
}
