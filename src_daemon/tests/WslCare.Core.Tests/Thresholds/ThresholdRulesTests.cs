using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Preview;
using WslCare.Core.Records;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Thresholds;

/// <summary>
/// Plan §4's thresholds at their edges (plan §12: "each threshold … at its edge"), the 2026-10-01 18:36 state and a
/// fresh boot, the two-observation clock rule (§15 #10), the 36 GB <c>.wslconfig</c> recommendation, and an unread
/// figure is <c>unknown</c> — never <c>ok</c>. Memory snapshots are SYNTHETIC, in the collector's own types.
/// </summary>
public sealed class ThresholdRulesTests : IDisposable
{
    private const long Gib = 1L << 30;
    private static readonly DateTimeOffset Now = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);
    private readonly SandboxHost _sandbox = new("thresholds");

    public void Dispose() => _sandbox.Dispose();

    private EffectiveConfig Config(string userJson = "")
    {
        if (userJson.Length > 0)
        {
            _sandbox.WriteUserConfig(userJson);
        }

        return ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config;
    }

    private static MemorySnapshot Memory(double availablePercent, long totalGib = 46, long order7 = 100, long order4 = 1000, long pageCacheGib = 5, long swapUsedGib = 0, double psi60 = 0) =>
        new(
            Reading.Of(totalGib * Gib),
            Reading.Of((long)(totalGib * Gib * availablePercent / 100)),
            Reading.Of(availablePercent),
            Reading.Of(1 * Gib),
            Reading.Of(10 * Gib),
            Reading.Of(2 * Gib),
            Reading.Of(1 * Gib),
            Reading.Of(pageCacheGib * Gib),
            Reading.Of(8 * Gib),
            Reading.Of(swapUsedGib * Gib),
            Reading.Of(new Fragmentation("Normal", order4, order7, order4 * 65536, order7 * 524288)),
            new PressureSet(Reading.Of(new Pressure(new PressureLine(psi60, psi60, psi60, 0), Reading.Missing<PressureLine>("none"))), Reading.Missing<Pressure>("n/a"), Reading.Missing<Pressure>("n/a")))
        {
            // E14 S5: what a calm machine promised (the captured 2026-10-02 tree: 46 % of MemTotal).
            Committed = Reading.Of(totalGib * Gib * 46 / 100),
        };

    private static HealthSample Health(int allocationFailures = 0, WindowsClockSample? clock = null)
    {
        var unread = HealthSample.Unavailable(Now.AddHours(-4), "not read in this test", clock ?? new WindowsClockSample(Now, 0, 0, "not read in this test"), Reading.Missing<string>("n/a"), Reading.Missing<WslConfigAudit>("not read in this test"));
        return unread with { Kernel = Reading.Of(new KernelSignals(allocationFailures, OomKills.None, [])) };
    }

    private IReadOnlyList<Verdict> Evaluate(Reading<MemorySnapshot> memory, HealthSample? health = null, Reading<WindowsClockSample>? previous = null, double rootPercent = 13, IReadOnlyList<CleanupRow>? rows = null, string config = "") =>
        ThresholdRules.Evaluate(
            new ThresholdInputs(
                memory,
                Reading.Of(Root(rootPercent)),
                health ?? Health(),
                TimeSpan.FromHours(4),
                previous ?? Reading.Missing<WindowsClockSample>("no earlier run"),
                rows ?? [],
                Reading.Missing<long>("not read"),
                Reading.Missing<long>("not read")),
            Config(config));

    private static VolumeUsage Root(double usedPercent) => new("/", 1000, (long)(usedPercent * 10), 1000 - (long)(usedPercent * 10));

    private static Verdict Find(IReadOnlyList<Verdict> verdicts, string id) => verdicts.Single(v => v.Id == id);

    [Theory]
    [Critical]
    [InlineData(25.0, Level.Ok)]
    [InlineData(24.9, Level.Warn)]
    [InlineData(15.0, Level.Warn)]
    [InlineData(14.9, Level.Critical)]
    public void MemAvailable_is_judged_against_the_two_settings_at_their_edges(double percent, Level expected) =>
        Find(Evaluate(Reading.Of(Memory(percent))), "memory.available").Level.Should().Be(expected);

    [Fact]
    [Additional]
    public void The_settings_move_the_edge()
    {
        var verdict = Find(Evaluate(Reading.Of(Memory(35)), config: """{ "thresholds": { "memAvailableWarnPercent": 40 } }"""), "memory.available");

        verdict.Level.Should().Be(Level.Warn);
        verdict.Limit.Should().Contain("warn < 40 %");
    }

    [Fact]
    [Critical]
    public void The_2026_10_01_18_36_state_is_critical_on_memory_fragmentation_and_the_vm_ceiling()
    {
        // 0.27 GB free of 46 GB and no free order >= 4 block (plan §1, §12).
        var verdicts = Evaluate(Reading.Of(Memory(availablePercent: 0.6, order7: 0, order4: 0)), Health(allocationFailures: 1));

        Find(verdicts, "memory.available").Level.Should().Be(Level.Critical);
        Find(verdicts, "memory.fragmentation").Level.Should().Be(Level.Critical);
        Find(verdicts, "wslconfig.memory").Level.Should().Be(Level.Critical);
        Find(verdicts, "kernel.allocationFailures").Level.Should().Be(Level.Critical);
    }

    [Fact]
    [Additional]
    public void A_wslconfig_that_could_not_be_read_is_not_called_one_without_a_size()
    {
        var unread = new WslConfigAudit("C:/Users/x/.wslconfig", true, new WslConfigSettings(string.Empty, string.Empty, string.Empty, string.Empty), ["the file could not be read"]) { Read = false };

        Find(Evaluate(Reading.Of(Memory(50)), Health() with { WslConfig = Reading.Of(unread) }), "wslconfig.memory").Value.Should().Contain("could not be read").And.NotContain("sets no memory=");
    }

    /// <summary>#250: the verdict is critical exactly where A2 compacts at once (<c>MemoryWatchTests</c> holds A2 to the same rows).</summary>
    [Theory]
    [Critical]
    [InlineData("", 3, Level.Critical)]
    [InlineData("", 4, Level.Warn)]
    [InlineData("""{ "thresholds": { "order7ActBlocks": 2 } }""", 1, Level.Critical)]
    [InlineData("""{ "thresholds": { "order7ActBlocks": 2 } }""", 2, Level.Warn)]
    public void The_kernel_is_critically_short_of_large_blocks_below_the_limit_that_A2_acts_on(string config, long blocks, Level expected) =>
        Find(Evaluate(Reading.Of(Memory(50, order7: blocks)), config: config), "memory.fragmentation").Level.Should().Be(expected);

    [Theory]
    [Additional]
    [InlineData(80.0, Level.Ok)]
    [InlineData(80.1, Level.Warn)]
    public void The_root_filesystem_warns_above_80_percent(double percent, Level expected) =>
        Find(Evaluate(Reading.Of(Memory(50)), rootPercent: percent), "disk.root").Level.Should().Be(expected);

    [Fact]
    [Critical]
    public void An_unread_figure_is_unknown_with_its_reason_never_ok()
    {
        var verdicts = Evaluate(Reading.Missing<MemorySnapshot>("/proc/meminfo does not exist"));

        Find(verdicts, "memory.available").Should().Match<Verdict>(v => v.Level == Level.Unknown && v.Reason.Contains("/proc/meminfo", StringComparison.Ordinal) && v.Value.Length == 0);
        Find(verdicts, "journal.size").Level.Should().Be(Level.Unknown);
    }

    /// <summary>#258: the age was counted to the PREVIOUS run's start, so a collector that had stopped read as fresh.</summary>
    [Theory]
    [Critical]
    [InlineData(-10, Level.Ok)]
    [InlineData(-200, Level.Warn)]
    [InlineData(40, Level.Unknown)]
    public void A_collectors_sample_is_aged_to_the_instant_it_was_read_and_one_from_the_future_is_unknown(int writtenMinutes, Level expected)
    {
        var health = Health() with { Sysstat = Reading.Of(new CollectorFreshness("sa02", Now.AddMinutes(writtenMinutes), Now)) };

        Find(Evaluate(Reading.Of(Memory(50)), health), "collectors.sysstat").Level.Should().Be(expected);
    }
}
