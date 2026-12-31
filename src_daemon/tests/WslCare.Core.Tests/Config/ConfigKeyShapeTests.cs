using FluentAssertions;

using WslCare.Core.Config;
using WslCare.Core.Processes.Policy;

namespace WslCare.Core.Tests.Config;

/// <summary>
/// Plan §15q R1.3 (review B1), restated as the register's own invariants: every text or list key is closed or a declared shape;
/// a path key is machine-only until its reader validates the filesystem; free-shaped text exists only where no daemon code
/// reads it; and every number a key puts into a command template is bounded by that key's range, exactly.
/// </summary>
public sealed class ConfigKeyShapeTests
{

    [Fact]
    [Critical]
    public void A_path_key_steers_no_root_write_and_a_pattern_key_is_read_by_no_daemon_code()
    {
        var texts = ConfigKeys.All.OfType<ConfigKey.TextKey>().ToList();

        // Plan §15r D1: the base folder is written by the TARGET USER's process, never by root, so it is an ordinary key — its
        // rules (D7) are judged by that process. Every OTHER path key is machine-only (§15q R1.3; E9.S0 review round C1).
        PathKeyProblems(texts).Should().BeEmpty();
        texts.Should().Contain(ConfigKeys.Archive.BaseFolder);
        texts.Where(k => k.Rule is TextRule.HttpsUrlOrEmpty).Should().OnlyContain(k => k.Trust.MachineOnly, "root sends the request (PLAN_windows_time_guard.md D2)")
            .And.Contain(ConfigKeys.Clock.ReferenceUrl);
        texts.Where(k => k.Rule is TextRule.Matching).Should().OnlyContain(k => k.Trust.DaemonUnused)
            .And.Contain(ConfigKeys.Distro);
    }

    /// <summary>The path keys that break the rule: the base folder when it steers root, any other one when it is not machine-only.</summary>
    private static IEnumerable<string> PathKeyProblems(IEnumerable<ConfigKey.TextKey> keys) =>
        keys.Where(k => k.Rule is TextRule.AbsolutePathOrEmpty)
            .Where(k => k.Name == ConfigKeys.Archive.BaseFolder.Name ? k.Trust.RootEffective : !k.Trust.MachineOnly)
            .Select(k => k.Name);

    private static SlotKind.Number? Number(SlotKind kind) => kind switch
    {
        SlotKind.Number number => number,
        SlotKind.Prefixed prefixed => Number(prefixed.Inner),
        _ => null,
    };
}
