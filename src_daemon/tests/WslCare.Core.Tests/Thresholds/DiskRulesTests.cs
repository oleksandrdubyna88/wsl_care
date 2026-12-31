using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Thresholds;

/// <summary>
/// E15.S2's three verdicts over hand-built facts, at their edges: <c>disk.vhdxGap</c> (the D2/D3 gap warns, with the sparse
/// advice as TEXT), <c>disk.vhdxGrowth</c> (unknown until two measured sizes exist), <c>disk.hostFree</c> (warns below the floor
/// or below the KNOWN possible growth; while any file's possible growth is unknown it is <c>unknown</c>, never <c>ok</c> — the
/// plan round, 2026-10-11) — and the four keys.
/// </summary>
public sealed class DiskRulesTests : IDisposable
{
    private const long Gib = 1L << 30;
    private static readonly DateTimeOffset Now = new(2026, 10, 11, 12, 0, 0, TimeSpan.Zero);
    private readonly SandboxHost _sandbox = new("disk-rules");

    public void Dispose() => _sandbox.Dispose();

    private EffectiveConfig Config(string userJson = "")
    {
        if (userJson.Length > 0)
        {
            _sandbox.WriteUserConfig(userJson);
        }

        return ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config;
    }

    private static VirtualDiskFacts Disk(
        string name,
        long size,
        Reading<long> used,
        MappedBy by = MappedBy.Mount,
        bool sparse = false,
        Reading<double>? growth = null,
        Reading<long>? possible = null) =>
        new(
            name,
            $@"C:\vhd\{name}\ext4.vhdx",
            Reading.Of(size),
            Reading.Of(sparse),
            Reading.Of("C"),
            by,
            by == MappedBy.DockerDf ? "Docker's own totals — an estimate, not the filesystem" : "this distro's own /",
            used,
            used.Map(u => size - u),
            growth ?? Reading.Missing<double>("one measurement so far: growth needs two measured sizes"),
            possible ?? Reading.Missing<long>("not mounted here"));

    private static VirtualDiskFacts Unmapped(string name, long size, string why = "Ubuntu-26.04 is not this distro; its file system is not mounted here") =>
        Disk(name, size, Reading.Missing<long>(why), MappedBy.None, possible: Reading.Missing<long>(why)) with { Note = why };

    private static HostingVolumeFacts Volume(long freeGib, long knownGib, params string[] unknown) =>
        new("C", Reading.Of(2400 * Gib), Reading.Of(freeGib * Gib), ["Ubuntu", .. unknown], Reading.Missing<double>("no growth yet"), knownGib * Gib, unknown);

    private static Reading<DiskFacts> Facts(IReadOnlyList<VirtualDiskFacts> disks, params HostingVolumeFacts[] volumes) =>
        Reading.Of(new DiskFacts(Now, Reading.Of("Ubuntu"), disks, volumes));

    private IReadOnlyList<Verdict> Evaluate(Reading<DiskFacts> facts, string config = "") => DiskRules.Evaluate(facts, Config(config));

    private static Verdict Find(IReadOnlyList<Verdict> verdicts, string id) => verdicts.Single(v => v.Id == id);

    /// <summary>D2/D3: Ubuntu's VHDX 237.7 GiB on the host, 194.0 GiB used by its <c>/</c>.</summary>
    private static VirtualDiskFacts MeasuredUbuntu(bool sparse = false) => Disk("Ubuntu", 255_195_086_848, Reading.Of(208_337_252_352L), sparse: sparse);

    [Fact]
    [Critical]
    public void The_measured_gap_of_43_6_GiB_warns_with_the_compaction_advice_and_never_advises_a_sparse_vhd()
    {
        var gap = Find(Evaluate(Facts([MeasuredUbuntu()])), DiskRules.GapId);

        gap.Level.Should().Be(Level.Warn);
        gap.Value.Should().Be("Ubuntu: 237.7 − 194.0 = 43.6 GiB", "file − guest = gap, named by the file");
        gap.Limit.Should().Contain("20 GiB").And.Contain("disk.vhdxGapWarnGib");
        gap.Reason.Should().NotContain("--set-sparse true", "WSL disabled sparse VHD after data-corruption reports, and a sparse VHDX cannot be compacted (research/2026-10-02_competitor_survey.md; the never-list's sparse-vhd rule)");
        gap.Reason.Should().Contain("wsl --shutdown").And.Contain("compact").And.Contain("wsl-care never compacts");
        gap.Reason.Should().Contain("sparse VHD is not advised");
        gap.Reason.Should().Contain($"Optimize-VHD -Path '{MeasuredUbuntu().Path}'", "the advice names the file it is about, usable as written (plan round)")
            .And.Contain($"select vdisk file=\"{MeasuredUbuntu().Path}\"").And.Contain("attach vdisk readonly").And.Contain("detach vdisk")
            .And.Contain("as an administrator");
    }

    [Fact]
    [Critical]
    public void The_suggested_powershell_command_carries_the_path_as_a_literal_that_expands_nothing()
    {
        var hostile = Disk("it's $(Remove-Item x)", 255_195_086_848, Reading.Of(208_337_252_352L));

        var reason = Find(Evaluate(Facts([hostile])), DiskRules.GapId).Reason;

        reason.Should().Contain(@"Optimize-VHD -Path 'C:\vhd\it''s $(Remove-Item x)\ext4.vhdx'",
            "a single-quoted PowerShell literal with the apostrophe doubled expands no $(...) or $env: in the administrator's session (code round)");
        reason.Should().NotContain("Optimize-VHD -Path \"");
    }

    [Fact]
    [Additional]
    public void Host_free_warns_below_the_known_possible_growth()
    {
        var free = Find(Evaluate(Facts([MeasuredUbuntu()], Volume(freeGib: 500, knownGib: 769))), DiskRules.HostFreeId);

        free.Level.Should().Be(Level.Warn);
        free.Reason.Should().Contain("769.0 GiB");
    }

    [Fact]
    [Critical]
    public void Host_free_with_150_GiB_free_20_GiB_known_and_one_unknown_file_reads_unknown_never_ok()
    {
        var facts = Facts([MeasuredUbuntu(), Unmapped("Ubuntu-26.04", 70 * Gib)], Volume(freeGib: 150, knownGib: 20, "Ubuntu-26.04"));

        var free = Find(Evaluate(facts), DiskRules.HostFreeId);

        free.Level.Should().Be(Level.Unknown);
        free.Value.Should().Contain("150.0 GiB", "the value still shows the free space");
        free.Reason.Should().Contain("the possible growth of 1 file is not known").And.Contain("Ubuntu-26.04").And.Contain("above the floor").And.Contain("20.0 GiB");
    }
}
