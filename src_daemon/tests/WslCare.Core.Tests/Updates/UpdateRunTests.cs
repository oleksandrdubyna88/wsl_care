using FluentAssertions;

using WslCare.Core.Updates;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Updates;

/// <summary>The daemon's update by itself (#257): a good release is installed whole, and every other ending leaves the old one as it was.</summary>
public sealed class UpdateRunTests : IDisposable
{
    private readonly UpdateWorld _world = new();

    public void Dispose() => _world.Dispose();

    [Fact]
    [Critical]
    public async Task A_good_release_replaces_the_program_and_its_units_and_leaves_the_configuration()
    {
        var result = await _world.RunAsync();

        result.Should().Be(new UpdateResult(UpdateRecord.Installed, "0.8.0+old → 0.9.0"));
        _world.Read("/opt/wsl-care/bin/wsl-care").Should().Be(UpdateWorld.NewProgram);
        _world.Read("/etc/systemd/system/wsl-care.service").Should().Contain("# new");
        _world.Read("/etc/systemd/system/wsl-care.service.d/50-wsl-care-config.conf").Should().Be("# new drop-in of wsl-care.service\n");
        _world.Has("/etc/systemd/system/wsl-care-recover.service").Should().BeTrue();
        _world.Has("/etc/systemd/system/wsl-care-recover.service.d/50-wsl-care-config.conf").Should().BeFalse("this unit has none");
        _world.Read("/etc/wsl-care/config.json").Should().Be(UpdateWorld.Configuration);
        _world.Read("/opt/wsl-care/previous/wsl-care").Should().Be(UpdateWorld.OldProgram, "a cut update is undone by the old program");
        _world.Runner.Commands.Should().ContainInOrder("systemctl daemon-reload", "systemctl enable wsl-care-recover.service", "systemctl enable --now wsl-care-watch.timer", "systemctl try-restart wsl-care-events.service", "systemctl disable --now wsl-care-old.timer");
        _world.Runner.Commands.Should().NotContain(c => c.Contains("enable") && c.Contains("wsl-care.timer"), "the administrator may have turned an old unit off");
        _world.Has("/etc/systemd/system/wsl-care-old.timer").Should().BeFalse("this release has no such unit");
        _world.Record.Should().Match<UpdateRecord>(r => r.Outcome == UpdateRecord.Installed && r.To == "0.9.0");
        _world.Has("/var/lib/wsl-care/update-pending.json").Should().BeFalse();
        Directory.Exists(_world.PathOf("/opt/wsl-care/update")).Should().BeFalse("the downloads are not kept");
    }

    [Theory]
    [Critical]
    [InlineData(false, "eventsFollower")]
    [InlineData(true, "try-restart")]
    public async Task A_new_version_that_does_not_work_is_taken_back_file_by_file_and_not_tried_again_at_once(bool healthy, string why)
    {
        var before = _world.Files();
        _world.NewIsHealthy = healthy;
        _world.Systemctl = call => RecordingCommandRunner.Exited(healthy && call.StartsWith("try-restart", StringComparison.Ordinal) ? 1 : 0);

        var result = await _world.RunAsync();

        result.Outcome.Should().Be(UpdateRecord.RolledBack);
        result.Reason.Should().Contain(why);
        _world.Files().Should().BeEquivalentTo(before);
        _world.Has("/var/lib/wsl-care/update-pending.json").Should().BeFalse();
        (await _world.RunAsync()).Outcome.Should().Be(UpdateResult.Nothing, "the same release failed here a moment ago");
    }

    /// <summary>The power goes while systemd is asked: nothing of this process runs any more. The next start puts the old files back.</summary>
    [Fact]
    [Critical]
    public async Task A_cut_update_is_undone_at_the_next_start()
    {
        var before = _world.Files();
        _world.Systemctl = _ => throw new NotSupportedException("the power is gone");
        await _world.Invoking(w => w.RunAsync()).Should().ThrowAsync<NotSupportedException>();
        _world.Read("/opt/wsl-care/bin/wsl-care").Should().Be(UpdateWorld.NewProgram, "the cut came after the program was replaced");
        _world.Systemctl = _ => RecordingCommandRunner.Exited(0);

        var result = await _world.RecoverAsync();

        result.Outcome.Should().Be(UpdateRecord.RolledBack);
        _world.Files().Should().BeEquivalentTo(before);
        _world.Record!.Outcome.Should().Be(UpdateRecord.RolledBack);
        (await _world.RecoverAsync()).Outcome.Should().Be(UpdateResult.Nothing);
    }

    /// <summary>systemd ends the unit, as <c>install.sh</c> asks it to before a manual installation.</summary>
    [Fact]
    [Critical]
    public async Task An_update_that_is_stopped_puts_the_old_files_back_before_it_ends()
    {
        var before = _world.Files();
        _world.NewIsHealthy = false;
        _world.Systemctl = _ =>
        {
            _world.Stop.Cancel();
            return RecordingCommandRunner.Exited(0);
        };

        (await _world.RunAsync()).Outcome.Should().Be(UpdateRecord.RolledBack);

        _world.Files().Should().BeEquivalentTo(before);
    }

    public static TheoryData<string> Refused => ["archive", "gh", "origin", "version", "configuration", "link"];

    /// <summary>What is not proven is never started, and nothing is replaced.</summary>
    [Theory]
    [Critical]
    [MemberData(nameof(Refused))]
    public async Task A_release_that_fails_a_check_changes_nothing(string what)
    {
        var before = _world.Files();
        switch (what)
        {
            case "archive": _world.ReleaseDigest = new string('0', 64); break;
            case "gh": _world.KnownGh = new string('0', 64); break;
            case "origin": _world.Bundle = "bad"; break;
            case "version": _world.StagedVersion = "0.7.0"; break;
            case "configuration": _world.StagedObserveOnly = true; break;
            default:
                _world.Archive = UpdateWorld.Tar(($"{UpdateSource.Folder("0.9.0")}/systemd", "/etc"), []);
                _world.ReleaseDigest = UpdateWorld.Hash(_world.Archive);
                break;
        }

        var result = await _world.RunAsync();

        result.Outcome.Should().Be(UpdateRecord.Failed, result.Reason);
        _world.Files().Should().BeEquivalentTo(before);
        _world.Runner.Commands.Should().NotContain(c => c.StartsWith("systemctl", StringComparison.Ordinal));
        if (what is "archive" or "gh" or "origin" or "link")
        {
            _world.Runner.Commands.Should().NotContain(c => c.StartsWith(UpdateCommands.StagedName, StringComparison.Ordinal), "an unproven program never starts");
        }
    }

    /// <summary>The marker is what the next start of the machine works from, so nothing removes it while old files are missing.</summary>
    [Fact]
    [Critical]
    public async Task Old_files_that_can_not_be_put_back_leave_the_marker_and_fail_the_unit()
    {
        _world.Systemctl = _ => RecordingCommandRunner.Exited(1);

        (await _world.RunAsync()).Outcome.Should().Be(UpdateResult.NotRestored);

        _world.Has("/var/lib/wsl-care/update-pending.json").Should().BeTrue();
        _world.Record.Should().BeNull("its outcome is not known yet");
        _world.Systemctl = _ => RecordingCommandRunner.Exited(0);
        (await _world.RunAsync()).Outcome.Should().Be(UpdateRecord.RolledBack, "the next update first ends the cut one");
    }

    [Theory]
    [Critical]
    [InlineData("wsl-care.lock")]
    [InlineData("wsl-care-update.lock")]
    public async Task A_run_or_another_update_in_flight_puts_the_update_off_without_counting_as_a_failure(string held)
    {
        var before = _world.Files();
        using (_world.Hold(held))
        {
            (await _world.RunAsync()).Outcome.Should().Be(UpdateResult.Busy);
        }

        _world.Files().Should().BeEquivalentTo(before);
        _world.Record.Should().BeNull();
        (await _world.RunAsync()).Outcome.Should().Be(UpdateRecord.Installed);
    }

    [Fact]
    [Critical]
    public async Task Switched_off_it_installs_only_when_a_person_asks()
    {
        _world.Switch(on: false).Should().BeEmpty();
        _world.Read("/etc/wsl-care/config.json").Should().StartWith("// mine\n").And.Contain("\"A7\": true", "the other settings stay");

        (await _world.RunAsync()).Outcome.Should().Be(UpdateResult.Nothing);
        (await _world.RunAsync(byHand: true)).Outcome.Should().Be(UpdateRecord.Installed);
    }

    /// <summary>Run it again when <see cref="UpdateSwitch"/> changes.</summary>
    [Fact]
    [Additional]
    public void A_machine_configuration_with_a_mistake_is_not_rewritten()
    {
        _world.Configure("{ \"dryRun\": ");

        _world.Switch(on: true).Should().Contain("correct it by hand");
        _world.Read("/etc/wsl-care/config.json").Should().Be("{ \"dryRun\": ");
    }
}
