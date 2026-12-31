using System.Text;

using FluentAssertions;

using WslCare.Core.Config;
using WslCare.Core.Files;

namespace WslCare.Core.Tests.Config;

/// <summary>
/// E7.S2c, the owner's rule (2026-10-05): every behavioural number is configuration. Group A keys are ordinary; group B keys —
/// a limit on what ROOT reads, does or waits for — are machine-layer only, with a hard range; coupled limits are checked at load.
/// </summary>
public sealed class NumbersAreConfigurationTests
{
    private static readonly ConfigLayerFile Machine = new(ConfigLayer.Machine, "/etc/wsl-care/config.json");
    private static readonly ConfigLayerFile User = new(ConfigLayer.User, "/home/me/.config/wsl-care/config.json");

    private static (ConfigLayerFile, FileReadResult) Defaults() => (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults()));

    private static (ConfigLayerFile, FileReadResult) Layer(ConfigLayerFile file, string json) => (file, new FileReadResult.Content(Encoding.UTF8.GetBytes(json)));

    private static ConfigLoadResult Load(string machine, string user = "{}") => ConfigLoader.Load([Defaults(), Layer(Machine, machine), Layer(User, user)]);

    [Theory]
    [Additional]
    [InlineData("""{ "running": { "heartbeatSeconds": 20, "wedgedAfterSeconds": 30 } }""", "running.wedgedAfterSeconds")]
    [InlineData("""{ "requests": { "maxRead": 10, "maxQueued": 20 } }""", "requests.maxRead")]
    [InlineData("""{ "act": { "maxShownNames": 10000, "maxListBytes": 65536 } }""", "act.maxListBytes")]
    [InlineData("""{ "logs": { "maxRangeDays": 90 }, "runs": { "historyRetentionDays": 200 } }""", "logs.maxRangeDays")]
    [InlineData("""{ "units": { "stopTimeoutSeconds": 120 }, "systemd": { "unitStopTimeoutSeconds": 120 } }""", "systemd.unitStopTimeoutSeconds")]
    [InlineData("""{ "files": { "lockJitterMinMilliseconds": 50, "lockJitterMaxMilliseconds": 20 } }""", "files.lockJitterMaxMilliseconds")]
    [InlineData("""{ "timer": { "periodHours": 5 } }""", "timer.periodHours")]
    [InlineData("""{ "timer": { "runLimitMinutes": 60 } }""", "timer.runLimitMinutes")]
    [InlineData("""{ "running": { "noProgressMinutes": 5 } }""", "running.noProgressMinutes")]
    [InlineData("""{ "timer": { "lateSlackMinutes": 10, "randomizedDelayMinutes": 9, "accuracyMinutes": 1 } }""", "timer.lateSlackMinutes")]
    [InlineData("""{ "agentCpu": { "maxBytes": 16384 } }""", "agentCpu.maxBytes")]
    [InlineData("""{ "requests": { "maxBytes": 65536 } }""", "requests.maxBytes")]
    [InlineData("""{ "thresholds": { "hostCommitWarnPercent": 90, "hostCommitCriticalPercent": 90 } }""", "thresholds.hostCommitCriticalPercent")]
    [InlineData("""{ "disk": { "volumeFreeCriticalGib": 40 } }""", "disk.volumeFreeCriticalGib (40) must be below disk.volumeFreeWarnGib (30)")]
    [InlineData("""{ "disk": { "volumeFreeCriticalPercent": 15 } }""", "disk.volumeFreeCriticalPercent (15) must be below disk.volumeFreeWarnPercent (10)")]
    [InlineData("""{ "disk": { "volumeFreeMinSizeGib": 200 } }""", "disk.volumeFreeMinSizeGib (200) must be at most disk.volumeFreeAbsoluteMinSizeGib (100)")]
    [InlineData("""{ "disk": { "volumeFreeWarnGib": 200 } }""", "disk.volumeFreeWarnGib (200) must be below disk.volumeFreeAbsoluteMinSizeGib (100)")]
    [InlineData("""{ "disk": { "volumeFreeAbsoluteMinSizeGib": 20 } }""", "disk.volumeFreeWarnGib (30) must be below disk.volumeFreeAbsoluteMinSizeGib (20)")]
    public void Coupled_limits_that_contradict_each_other_refuse_the_layer_naming_the_rule(string machine, string named)
    {
        var result = Load(machine);

        result.IsObserveOnly.Should().BeTrue("a contradiction between two limits is a configuration error");
        result.Errors.Should().Contain(e => e.Message.Contains(named, StringComparison.Ordinal));
    }
}
