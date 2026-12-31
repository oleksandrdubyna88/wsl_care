using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Config;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Thresholds;

/// <summary><c>memory.swapFree</c>.</summary>
public sealed class SwapLeftTests
{
    private const long Mib = 1L << 20;

    /// <summary>A 4 GiB swap under the default key of 4 warned for ever: any byte in use is less than 4 left (2026-12-31). Run it
    /// again when <see cref="SwapAndCommit"/> or the key's default changes.</summary>
    [Theory]
    [Additional]
    [InlineData(4096, 18, Level.Ok)]
    [InlineData(12288, 9000, Level.Warn)]
    public void A_swap_no_larger_than_the_key_never_warns_of_what_is_left(int totalMib, int usedMib, Level expected)
    {
        var none = Reading.Missing<long>("-");
        var memory = new MemorySnapshot(none, none, Reading.Missing<double>("-"), none, none, none, none, none, Reading.Of(totalMib * Mib), Reading.Of(usedMib * Mib), Reading.Missing<Fragmentation>("-"), null!);

        SwapAndCommit.Verdicts(Reading.Of(memory), Tuning.Default.Config).Single(v => v.Id == "memory.swapFree").Level.Should().Be(expected);
    }
}
