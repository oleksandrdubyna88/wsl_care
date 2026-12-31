using System.Text;

using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Doctor;
using WslCare.Core.Files;
using WslCare.Core.Health;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Records;
using WslCare.Core.Status;
using WslCare.Core.Systemd;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Health;

/// <summary>
/// The Windows Time guard (PLAN_windows_time_guard.md D1–D5) over the answers captured on 2026-10-08
/// (<see cref="TimeGuardFixture"/>) and the incident's numbers (research/2026-10-08_windows_time_stopped.md): the probe's
/// tagged service lines, the reference's parsers, the closed verdict of which clock is wrong, the three verdicts, the clock
/// fight's monotonic window, and <c>doctor</c>'s two checks.
/// </summary>
public sealed class ClockGuardTests
{
    private static readonly DateTimeOffset Now = TimeGuardFixture.CapturedAt;

    private static EffectiveConfig Machine(string json)
    {
        var loaded = ConfigLoader.Load(
        [
            (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults())),
            (new ConfigLayerFile(ConfigLayer.Machine, "/etc/wsl-care/config.json"), new FileReadResult.Content(Encoding.UTF8.GetBytes(json))),
        ]);
        loaded.Errors.Should().BeEmpty();
        return loaded.Config;
    }

    private static EffectiveConfig Defaults => Machine("{}");

    private static WindowsClockSample Windows(double offsetSeconds, WindowsTimeService? service = null) =>
        new(Now, offsetSeconds, 0.5, string.Empty) { TimeService = service };

    private static Reading<ClockReference> Reference(double referenceMinusWsl) => Reading.Of(new ClockReference("the reference", referenceMinusWsl, Now));

    private static ClockJudgement Judge(double w, double r) => ClockStandings.Judge(Windows(w), Reference(r), 30);

    // ---- D3: which clock is wrong ----

    [Theory]
    [Critical]
    [InlineData(-30.1, 0, ClockStanding.WindowsSlow)]
    [InlineData(-30, 0, ClockStanding.Agree)]
    [InlineData(30.1, 0, ClockStanding.WindowsFast)]
    [InlineData(31, 31, ClockStanding.WslWrong)]
    [InlineData(12, 0, ClockStanding.Agree)]
    [InlineData(-7200.42, 0, ClockStanding.WindowsSlow)]
    [InlineData(0, 7200, ClockStanding.WindowsSlow)]
    public void The_standing_judges_windows_first_then_the_distro(double w, double r, ClockStanding expected) =>
        Judge(w, r).Standing.Should().Be(expected);

    [Fact]
    [Critical]
    public void No_observation_or_no_reference_is_unknown_with_the_reason()
    {
        ClockStandings.Judge(new WindowsClockSample(Now, 0, 0, "no interop"), Reference(0), 30).Should()
            .Match<ClockJudgement>(j => j.Standing == ClockStanding.Unknown && j.Reason.Contains("no interop"));
        ClockStandings.Judge(Windows(-7200), Reading.Missing<ClockReference>("curl is not installed"), 30).Reason.Should().Contain("curl is not installed");
    }

    [Fact]
    [Additional]
    public async Task A_large_last_ntp_offset_is_no_reference_and_names_the_fight()
    {
        var runner = new RecordingCommandRunner()
            .Script(DefaultHead().Argv, new CommandOutcome.FailedToStart("curl is not installed"))
            .Script(SystemdCommands.TimeSync.Argv, 0, "NTP=yes\nNTPSynchronized=yes\n")
            .Script(SystemdCommands.TimesyncStatus.Argv, 0, "       Server: 185.125.190.57 (ntp.ubuntu.com)\n       Offset: +2h 420.512ms\n");
        var clock = new FixedTimeProvider(Now);

        var reference = await ClockReferences.MeasureAsync(runner, clock, ClockMark.Now(clock), CancellationToken.None);

        reference.ReasonOrEmpty.Should().Contain("curl could not be started").And.Contain("+7200.4 s off").And.Contain("something else set it");
    }

    [Fact]
    [Additional]
    public async Task A_wall_clock_that_jumps_during_the_measurement_voids_it()
    {
        var clock = new JumpingClock(Now, TimeSpan.FromSeconds(7200));
        var mark = ClockMark.Now(clock);
        var runner = new RecordingCommandRunner().Script(DefaultHead().Argv, 0, "date: Thu, 08 Oct 2026 08:58:11 GMT\n");

        var reference = await ClockReferences.MeasureAsync(runner, clock, mark, CancellationToken.None);

        reference.ReasonOrEmpty.Should().Contain("jumped by +7200.0 s during the measurement");
    }

    [Fact]
    [Critical]
    public void The_reference_command_passes_the_product_policy_for_any_configured_address_and_timeout_and_nothing_else()
    {
        var policy = CommandPolicy.Product;
        policy.Review(new CommandRequest(HealthCommands.ClockReference("https://time.example:8443/a/b", 7).Argv, TimeSpan.FromSeconds(7))).IsAllowed.Should().BeTrue("after a config change the product's own curl still passes");
        foreach (var bad in new[] { "http://www.microsoft.com", "https://www.microsoft.com/?q=1", "https://a=b", "-K/etc/x", "https://x/#f", "https://x y" })
        {
            policy.Review(new CommandRequest(HealthCommands.ClockReference(bad, 10).Argv, TimeSpan.FromSeconds(10))).IsAllowed.Should().BeFalse(bad);
        }

        policy.Review(new CommandRequest(HealthCommands.ClockReference("https://www.microsoft.com", 31).Argv, TimeSpan.FromSeconds(31))).IsAllowed.Should().BeFalse("the timeout slot is the key's range");
        new TextRule.HttpsUrlOrEmpty().Problem("https://www.microsoft.com/?q=1").Should().NotBeEmpty("the key holds the same rule");
        new TextRule.HttpsUrlOrEmpty().Problem(string.Empty).Should().BeEmpty("empty turns the HTTP reference off");
    }

    [Theory]
    [Additional]
    [InlineData("Stopped", "Manual", ClockStanding.Agree, Level.Warn)]
    [InlineData("Stopped", "Manual", ClockStanding.WindowsSlow, Level.Critical)]
    [InlineData("Stopped", "Disabled", ClockStanding.Unknown, Level.Warn)]
    [InlineData("Running", "Manual", ClockStanding.Agree, Level.Warn)]
    [InlineData("Running", "Automatic", ClockStanding.Agree, Level.Ok)]
    public void The_service_verdict_is_critical_only_while_the_windows_clock_is_actually_wrong(string status, string startType, ClockStanding standing, Level level)
    {
        var judgement = new ClockJudgement(standing, -7200, 0, false, "the reference", "the Windows clock is 7200.0 s slow against the reference");

        ClockVerdicts.TimeService(Reading.Of(new WindowsTimeService(status, startType)), judgement, Defaults).Level.Should().Be(level);
    }

    // ---- D5: doctor ----

    [Fact]
    [Additional]
    public void Doctor_reads_the_newest_full_runs_verdicts_critical_is_a_problem_a_warning_is_ok()
    {
        var run = new RecordedVerdicts(RunId.New(Now.AddHours(-1), 7), Now.AddHours(-1),
        [
            new Verdict(ClockVerdicts.TimeServiceId, Level.Warn, "Running, StartType Manual", "l", "does not start Automatic"),
            new Verdict(ClockVerdicts.ReferenceId, Level.Critical, "windowsSlow: Windows -7200.4 s", "l", "the Windows clock is 7200.4 s slow"),
        ]);

        var checks = ClockChecks.From(Reading.Of(run), Now);

        checks.Should().ContainSingle(c => c.Id == ClockChecks.WindowsTimeId).Which.Should().Match<DoctorCheck>(c => c.State == DoctorRun.Ok && c.Detail.StartsWith("warning:", StringComparison.Ordinal));
        checks.Should().ContainSingle(c => c.Id == ClockChecks.ClockReferenceId).Which.State.Should().Be(DoctorRun.Problem);
        ClockChecks.From(Reading.Missing<RecordedVerdicts>("no full run has run yet"), Now).Should().OnlyContain(c => c.State == DoctorRun.Unknown);
        ClockChecks.From(Reading.Of(run with { Verdicts = [] }), Now).Should().OnlyContain(c => c.State == DoctorRun.Unknown && c.Detail.Contains("older than the Windows Time guard"));
    }

    private static ToolCommand DefaultHead() =>
        HealthCommands.ClockReference(Tuning.Default.Config.Text(ConfigKeys.Clock.ReferenceUrl), Tuning.Default.Int(ConfigKeys.Clock.ReferenceTimeoutSeconds));

    /// <summary>A wall clock that jumps by <paramref name="jump"/> after its first reading, while the monotonic clock does not.</summary>
    private sealed class JumpingClock(DateTimeOffset start, TimeSpan jump) : TimeProvider
    {
        private int _reads;

        public override DateTimeOffset GetUtcNow() => Interlocked.Increment(ref _reads) == 1 ? start : start + jump;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
