using System.Text;

using FluentAssertions;

using WslCare.Core.Config;
using WslCare.Core.Files;

namespace WslCare.Core.Tests.Config;

/// <summary>
/// Plan §15r E9.S0 — the archive's keys: every number a key (the owner's rule, 2026-10-05), the coupled rules that keep the
/// archive ahead of the agents' own deletion, <c>archive.agents</c> a closed list, and <c>archive.baseFolder</c> an ordinary key
/// once root never writes it (§15r D1, D7).
/// </summary>
public sealed class ArchiveKeysTests
{
    private static readonly ConfigLayerFile Machine = new(ConfigLayer.Machine, "/etc/wsl-care/config.json");
    private static readonly ConfigLayerFile User = new(ConfigLayer.User, "/home/me/.config/wsl-care/config.json");

    private static (ConfigLayerFile, FileReadResult) Defaults() => (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults()));

    private static (ConfigLayerFile, FileReadResult) Layer(ConfigLayerFile file, string json) => (file, new FileReadResult.Content(Encoding.UTF8.GetBytes(json)));

    private static ConfigLoadResult Load(string machine, string user = "{}") => ConfigLoader.Load([Defaults(), Layer(Machine, machine), Layer(User, user)]);

    /// <summary>§15r D10: ⌈removeAfterHours / 24⌉ + olderThanDays + marginDays ≤ agentRetentionDays — 1 + 14 + 7 ≤ 30 by default; a
    /// machine layer archiving at day 25 would let Claude's 30-day sweep win.</summary>
    [Theory]
    [Critical]
    [InlineData("""{ "archive": { "olderThanDays": 25 } }""", "archive.olderThanDays")]
    [InlineData("""{ "archive": { "removeAfterHours": 240 } }""", "archive.olderThanDays")]
    [InlineData("""{ "archive": { "agentRetentionDays": 20 } }""", "archive.olderThanDays")]
    [InlineData("""{ "archive": { "urgentWithinDays": 8 } }""", "archive.urgentWithinDays")]
    [InlineData("""{ "running": { "noProgressMinutes": 5 }, "archive": { "progressSilenceSeconds": 600 } }""", "archive.progressSilenceSeconds")]
    [InlineData("""{ "commands": { "maxTimeoutHours": 1 }, "archive": { "runBudgetMinutes": 55, "finishGraceMinutes": 10 } }""", "archive.runBudgetMinutes")]
    [InlineData("""{ "archive": { "maxSessionsPerRun": 100000 } }""", "archive.maxStateFileBytes")]
    [InlineData("""{ "archive": { "minRunMinutes": 30, "runBudgetMinutes": 20 } }""", "archive.minRunMinutes")]
    [InlineData("""{ "timer": { "periodHours": 1 }, "archive": { "maxStateFileBytes": 8388608 } }""", "archive.maxStateFileBytes")]
    public void An_archive_rule_a_machine_layer_breaks_refuses_the_layer_naming_it(string machine, string named)
    {
        var result = Load(machine);

        result.IsObserveOnly.Should().BeTrue("a contradiction between two limits is a configuration error");
        result.Errors.Should().Contain(e => e.Message.Contains(named, StringComparison.Ordinal));
    }
}
