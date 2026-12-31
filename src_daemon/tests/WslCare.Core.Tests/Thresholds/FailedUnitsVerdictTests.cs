using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Records;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Thresholds;

/// <summary>
/// <c>systemd.failedUnits</c> warns only for REAL failures (the coordinator, 2026-10-12, after the first live full run): a unit in
/// <c>systemd.ignoredFailedUnits</c> — by default <c>getty@tty1.service</c>, which hits its start limit on every WSL boot because
/// WSL has no tty1 — is not counted, and the reason still names it, so nothing is hidden.
/// </summary>
public sealed class FailedUnitsVerdictTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 12, 10, 1, 0, TimeSpan.Zero);
    private readonly SandboxHost _sandbox = new("failed-units");

    public void Dispose() => _sandbox.Dispose();

    private EffectiveConfig Config(string userJson = "")
    {
        if (userJson.Length > 0)
        {
            _sandbox.WriteUserConfig(userJson);
        }

        return ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config;
    }

    private static HealthSample Health(params string[] failed)
    {
        var unread = HealthSample.Unavailable(Now.AddHours(-4), "not read in this test", new WindowsClockSample(Now, 0, 0, "not read in this test"), Reading.Missing<string>("n/a"), Reading.Missing<WslConfigAudit>("not read in this test"));
        return unread with { FailedUnits = Reading.Of<IReadOnlyList<FailedUnit>>([.. failed.Select(u => new FailedUnit(u, $"{u} description"))]) };
    }

    private Verdict Evaluate(HealthSample health, string config = "") =>
        ThresholdRules.Evaluate(
            new ThresholdInputs(
                Reading.Missing<MemorySnapshot>("not read"),
                Reading.Missing<VolumeUsage>("not read"),
                health,
                TimeSpan.FromHours(4),
                Reading.Missing<WindowsClockSample>("no earlier run"),
                [],
                Reading.Missing<long>("not read"),
                Reading.Missing<long>("not read")),
            Config(config)).Single(v => v.Id == "systemd.failedUnits");

    [Fact]
    [Additional]
    public void A_real_failure_beside_an_ignored_one_warns_and_counts_only_the_real_one()
    {
        var verdict = Evaluate(Health("getty@tty1.service", "docker.service"));

        verdict.Level.Should().Be(Level.Warn);
        verdict.Value.Should().Be("1");
        verdict.Reason.Should().Contain("docker.service").And.Contain("getty@tty1.service");
    }

    [Fact]
    [Additional]
    public void No_failed_unit_is_ok_and_an_unread_list_is_unknown()
    {
        Evaluate(Health()).Level.Should().Be(Level.Ok);
        var unread = Health() with { FailedUnits = Reading.Missing<IReadOnlyList<FailedUnit>>("systemctl did not answer") };
        Evaluate(unread).Level.Should().Be(Level.Unknown);
    }
}
