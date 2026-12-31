using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Thresholds;

/// <summary>
/// E15.S5: Windows memory pressure, ONE pure rule on both roads — <c>host.commit</c> (warn above
/// <c>thresholds.hostCommitWarnPercent</c>, critical above <c>thresholds.hostCommitCriticalPercent</c>), <c>host.compression</c>
/// (warn above <c>thresholds.hostCompressionWarnGb</c> GiB) and <c>host.vmmem</c> (warn above the existing
/// <c>wslConfig.vmmemAdviceGb</c>, with the vmmem advice as its reason). An unread figure is <c>unknown</c> with its reason, never
/// <c>ok</c>. Facts are hand-built at the edges; the full-run road reads the Windows disk script's CAPTURED answer.
/// </summary>
public sealed class HostRulesTests : IDisposable
{
    private const long Gib = 1L << 30;
    private readonly SandboxHost _sandbox = new("host-rules");

    public void Dispose() => _sandbox.Dispose();

    private EffectiveConfig Config(string userJson = "")
    {
        if (userJson.Length > 0)
        {
            _sandbox.WriteUserConfig(userJson);
        }

        return ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config;
    }

    private static readonly Reading<WslConfigAudit> WslConfig =
        Reading.Of(new WslConfigAudit(@"C:\Users\user\.wslconfig", true, new WslConfigSettings("", "", "", ""), []));

    private static HostMemoryFacts Facts(
        Reading<long>? charge = null,
        Reading<long>? limit = null,
        Reading<long>? compression = null,
        Reading<long>? vmmem = null) =>
        new(
            charge ?? Reading.Of(50 * Gib),
            limit ?? Reading.Of(100 * Gib),
            compression ?? Reading.Of(2 * Gib),
            vmmem ?? Reading.Of(10 * Gib),
            Reading.Of(92 * Gib),
            WslConfig);

    /// <summary>A commit charge of <paramref name="permille"/> ‰ of a 1000-byte limit.</summary>
    private static HostMemoryFacts Commit(long permille) => Facts(Reading.Of(permille), Reading.Of(1000L));

    private Verdict Judge(HostMemoryFacts facts, string id) => HostRules.Verdicts(facts, Config()).Single(v => v.Id == id);

    [Theory]
    [Critical]
    [InlineData(860, Level.Warn)]
    [InlineData(910, Level.Critical)]
    [InlineData(799, Level.Ok)]
    [InlineData(800, Level.Ok)]
    [InlineData(801, Level.Warn)]
    [InlineData(900, Level.Warn)]
    [InlineData(901, Level.Critical)]
    public void The_commit_charge_warns_above_80_percent_of_the_limit_and_is_critical_above_90(long permille, Level level)
    {
        var verdict = Judge(Commit(permille), "host.commit");

        verdict.Level.Should().Be(level, verdict.Value);
        verdict.Limit.Should().Be("warn > 80 %, critical > 90 % of the commit limit (thresholds.hostCommitWarnPercent, thresholds.hostCommitCriticalPercent)");
    }
}
