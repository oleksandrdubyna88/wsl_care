using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Collectors;

/// <summary>
/// The parsers over the files captured from WSL Ubuntu on 2026-10-02 (<see cref="ProcfsFixture"/>; its
/// <c>SOURCE.txt</c> names source, date and redactions). Expected values are the fixture's own numbers,
/// read off the captured files by eye, not recomputed by the code under test.
/// </summary>
public sealed class ProcfsParserTests
{

    private static string Fixture(string relative) => File.ReadAllText(Path.Combine(ProcfsFixture.Root, relative));

    [Fact]
    [Critical]
    public void A_stat_line_is_counted_from_the_last_parenthesis_so_a_name_with_spaces_and_parentheses_does_not_shift_it()
    {
        var real = ProcStat.Parse(Fixture("proc/1169/stat"), "1169").Should().BeOfType<Reading<ProcStat>.Available>().Subject.Value;
        var odd = ProcStat.Parse("42 (a (b) c) S 1 42 42 0 -1 0 0 0 0 0 7 3 0 0 20 0 1 0 999 0 0\n", "42").Should().BeOfType<Reading<ProcStat>.Available>().Subject.Value;

        real.Should().Be(new ProcStat(TtyNumber: 34816, CpuTicks: 9123 + 4169, StartTicks: 1948));
        odd.Should().Be(new ProcStat(0, 10, 999));
        ProcStat.Parse("42 (short) S 1", "42").IsAvailable.Should().BeFalse();
    }

    /// <summary>#250: at 15 refused connections DMA32 and Normal TOGETHER held 0 to 2 large blocks; Normal alone is often empty in normal work, and
    /// beside DMA32 the DMA zone is not for everyone.</summary>
    [Theory]
    [Critical]
    [InlineData("DMA32:426 Normal:0", "DMA32+Normal", 426)]
    [InlineData("DMA:3 DMA32:0 Normal:2", "DMA32+Normal", 2)]
    [InlineData("DMA:40 Normal:2", "DMA+Normal", 42)]
    [InlineData("DMA32:7", "DMA32", 7)]
    [InlineData("Movable:9", "", 0)]
    public void The_free_large_blocks_are_those_of_the_zones_an_ordinary_request_can_use(string zones, string summed, long blocks)
    {
        var listed = zones.Split(' ').Select(z => z.Split(':')).Select(z => $"Node 0, zone {z[0],8} 5 5 5 5 1 0 0 0 {z[1]} 0 0");

        var usable = Fragmentation.Usable(BuddyInfo.Parse(string.Join('\n', listed)), 4096);

        usable.Map(f => (f.Zone, f.BlocksOrder7Plus)).ValueOr((string.Empty, 0)).Should().Be((summed, blocks));
    }
}
