using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Systemd;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Health;

/// <summary>The health collectors of plan §4.5: the parsers over the answers CAPTURED on 2026-10-02 (the
/// <c>fixtures/health</c> tree), and the collector over a Linux sandbox and the recorded runner — read verbs only.</summary>
public sealed class HealthTests : IDisposable
{
    private readonly TempRoot _root = new("health");

    public void Dispose() => _root.Dispose();

    private static T Value<T>(Reading<T> reading)
    {
        reading.Should().BeOfType<Reading<T>.Available>(reading.ReasonOrEmpty);
        return ((Reading<T>.Available)reading).Value;
    }

    [Fact]
    [Additional]
    public void The_captured_answers_read_as_this_machine_was_that_afternoon()
    {
        Value(HealthParsers.FailedUnits(HealthFixture.Read("systemctl-failed.out"))).Should().Equal(new FailedUnit("getty@tty1.service", "Getty on tty1"));
        Value(HealthParsers.OldestJournalEntry(HealthFixture.Read("journalctl-list-boots.out"))).Should().Be(new DateTimeOffset(2026, 10, 1, 22, 10, 27, TimeSpan.Zero).AddTicks(1418300));
        Value(HealthParsers.FirstJournalEntry("""{"__REALTIME_TIMESTAMP":"1792924399736826","__MONOTONIC_TIMESTAMP":"16713920"}""" + "\n")).Should().Be(new DateTimeOffset(2026, 10, 25, 10, 33, 19, TimeSpan.Zero).AddTicks(7368260));
        Value(HealthParsers.TimeSync(HealthFixture.Read("timedatectl-show.out"))).Should().Be(new TimeSync(true, true));
        Value(HealthParsers.SystemdVersion(HealthFixture.Read("systemctl-version.out"))).Should().Be("systemd 255 (255.4-1ubuntu8.17)");
        Value(SystemdUnit.Parse(HealthFixture.Read("systemctl-show-wsl-pro.out"))).UnitFileState.Should().Be("enabled");
        Value(SystemdUnit.Parse(HealthFixture.Read("systemctl-show-fstrim.out"))).Should().Match<SystemdUnit>(u => u.UnitFileState == "enabled" && u.ActiveState == "inactive");
        HealthParsers.DisabledSnapRevisions(HealthFixture.Read("snap-list-all.out")).Should().BeEmpty();
        var clock = Value(HealthParsers.WindowsClock(HealthFixture.Read("powershell-clock.out")));
        clock.Profile.Should().Be(@"C:\Users\user");
        (clock.PrintedAt - clock.ProcessStartedAt).TotalSeconds.Should().BeApproximately(0.7509, 0.0001);
    }

    [Fact]
    [Critical]
    public void A_journal_search_counts_its_lines_and_journalctls_exit_1_with_nothing_printed_is_zero()
    {
        var command = SystemdCommands.Search(HealthFixture.CapturedAt, new JournalScope.Unit("systemd-resolved"), "Clock change detected");

        Value(HealthParsers.SearchMatches(command, RecordingCommandRunner.Exited(0, HealthFixture.Read("journalctl-search-clock.out")))).Should().HaveCount(875);
        Value(HealthParsers.SearchMatches(command, RecordingCommandRunner.Exited(1))).Should().BeEmpty();
        HealthParsers.SearchMatches(command, RecordingCommandRunner.Exited(1, stderr: "Failed to compile pattern")).IsAvailable.Should().BeFalse("an error is not a zero");
    }

    [Fact]
    [Critical]
    public void Snap_marks_superseded_revisions_disabled_and_the_parser_takes_only_those()
    {
        // SYNTHETIC: the capture had none disabled; the Notes column as `snap list --all` prints it.
        const string text = "Name    Version   Rev    Tracking       Publisher    Notes\ncore22  20260824  2955   latest/stable  canonical**  base\ncore22  20260701  2900   latest/stable  canonical**  base,disabled\nsnapd   2.76.3    27738  latest/stable  canonical**  snapd\n";

        HealthParsers.DisabledSnapRevisions(text).Should().Equal(new SnapRevision("core22", "2900"));
    }

    /// <summary>#255: on a plain Linux machine nothing asks about Windows; under WSL the same questions are asked.</summary>
    [Theory]
    [Critical]
    [InlineData("6.8.0-88-generic", false)]
    [InlineData("6.18.33.2-microsoft-standard-WSL2", true)]
    public async Task Only_a_WSL_machine_is_asked_about_Windows(string kernel, bool asked)
    {
        using var sandbox = new LinuxSandbox("health-host");
        sandbox.Write("/proc/sys/kernel/osrelease", kernel + "\n");
        var runner = HealthFixture.Script(new RecordingCommandRunner());

        var health = await new HealthCollector(runner, sandbox.Files, sandbox.Paths, new FixedTimeProvider(HealthFixture.CapturedAt)).CollectAsync(HealthFixture.CapturedAt.AddHours(-4), TestContext.Current.CancellationToken);

        string[][] questions =
        [
            [.. HealthCommands.WindowsClock.Argv],
            [.. HealthCommands.ClockReference(Tuning.Current.Config.Text(ConfigKeys.Clock.ReferenceUrl), HealthCommands.ReferenceSeconds).Argv],
            [.. WindowsDiskCommands.WindowsDisk.Argv],
            [.. SystemdCommands.ShowUnit("wsl-pro.service").Argv],
        ];
        questions.Select(question => runner.Requests.Any(r => r.Argv.SequenceEqual(question))).Should().AllBeEquivalentTo(asked);
        health.FailedUnits.IsAvailable.Should().BeTrue("the machine's own health is read on both");
    }

    /// <summary>#258: before systemd 254 journalctl reads <c>+1</c> as <c>1</c> and answers with the NEWEST entry, so a journal of a month
    /// would read as empty. The product policy judges both commands: a refused one fell back without a word.</summary>
    [Theory]
    [Critical]
    [InlineData(255, 1790892627141830)]
    [InlineData(252, 1790000000000000)]
    public async Task The_oldest_journal_entry_is_asked_for_in_the_way_this_systemd_understands(int release, long expectedMicros)
    {
        using var sandbox = new LinuxSandbox("journal-oldest");
        var runner = HealthFixture.Script(new RecordingCommandRunner { Policy = CommandPolicy.Product })
            .Script(SystemdCommands.Version.Argv, 0, $"systemd {release} ({release}.4-1ubuntu8)\n+PAM +AUDIT\n")
            .Script(SystemdCommands.ListBoots.Argv, 0, """[{"index":0,"first_entry":1790000000000000,"last_entry":1790900000000000}]""");

        var health = await new HealthCollector(runner, sandbox.Files, sandbox.Paths, new FixedTimeProvider(HealthFixture.CapturedAt)).CollectAsync(HealthFixture.CapturedAt.AddHours(-4), TestContext.Current.CancellationToken);

        Value(health.JournalOldestEntry).Should().Be(DateTimeOffset.UnixEpoch.AddTicks(expectedMicros * 10));
    }

    /// <summary>
    /// PR #10 retro round (consultation b41d9220, accepted): the system-drive lookup runs inside the launcher BEFORE the start
    /// and may take up to its ceiling; counted from an instant taken before the call, that time read as clock drift — and A16
    /// acts on drift. The offset is Windows' process start minus the instant the launcher STARTED it. One function serves the
    /// full run and A16 (<see cref="HealthCollector.MeasureWindowsClockAsync"/>), so this holds both.
    /// </summary>
    [Fact]
    [Additional]
    public async Task A_slow_executable_lookup_before_the_start_is_not_counted_as_clock_drift()
    {
        var clock = new ManualTimeProvider(HealthFixture.CapturedAt);
        var lookup = TimeSpan.FromSeconds(4);
        var drift = TimeSpan.FromMilliseconds(250);
        var runner = new RecordingCommandRunner().ScriptEffect(a => a.SequenceEqual(HealthCommands.WindowsClock.Argv), _ =>
        {
            clock.Advance(lookup);
            var startedAt = clock.GetUtcNow();
            var windowsStart = startedAt + drift;
            var printed = $"{(windowsStart + TimeSpan.FromSeconds(0.75)):O}\n{windowsStart:O}\nC:\\Users\\user\n";
            return new CommandOutcome.Exited(0, new CapturedText(printed, false), CapturedText.Empty, TimeSpan.FromSeconds(1)) { StartedAt = Reading.Of(startedAt) };
        });

        var sample = await HealthCollector.MeasureWindowsClockAsync(runner, clock, TestContext.Current.CancellationToken);

        sample.Measured.Should().BeTrue(sample.Unavailable);
        sample.OffsetSeconds.Should().BeApproximately(drift.TotalSeconds, 0.0001, "the {0} s lookup happened before the start and is not drift", lookup.TotalSeconds);
        sample.LaunchLatencySeconds.Should().BeApproximately(0.75, 0.0001);
    }
}
