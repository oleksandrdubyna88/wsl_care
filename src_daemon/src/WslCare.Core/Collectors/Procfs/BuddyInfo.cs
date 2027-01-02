using System.Globalization;

namespace WslCare.Core.Collectors.Procfs;

/// <summary>One line of <c>/proc/buddyinfo</c>: a memory zone and its free blocks per order (index 0 is
/// order 0, one page; order <c>n</c> is 2^n contiguous pages).</summary>
public sealed record BuddyZone(int Node, string Zone, IReadOnlyList<long> FreeBlocksByOrder);

/// <summary>
/// <c>/proc/buddyinfo</c> (plan §4.1): <c>Node 0, zone   Normal   147  40  77 …</c>.
/// </summary>
public static class BuddyInfo
{
    public static IReadOnlyList<BuddyZone> Parse(string text) => [.. ProcText.Lines(text).SelectMany(ParseLine)];

    /// <summary>A line that is not a zone line yields nothing (empty = skip, never a guessed zone).</summary>
    private static IEnumerable<BuddyZone> ParseLine(string line)
    {
        var parts = line.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        if (!IsZoneLine(parts, out var node))
        {
            return [];
        }

        var counts = parts.Skip(4).Select(p => long.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1).ToList();
        return counts.Contains(-1) ? [] : [new BuddyZone(node, parts[3], counts)];
    }

    private static bool IsZoneLine(string[] parts, out int node)
    {
        node = 0;
        return parts.Length >= 5 && parts[0] == "Node" && parts[2] == "zone" && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out node);
    }
}

/// <summary>
/// Free contiguous memory in the zones an ordinary kernel request can use, summed over them and over NUMA nodes (plan §4.1, #250): how many free blocks
/// of order ≥ 4 (64 KiB with 4 KiB pages — what the 9p reads of 2026-10-01 asked for) and of order ≥ 7
/// (512 KiB — what the VMBus allocations of 2026-09-09/16 asked for) remain, and how many bytes they hold.
/// </summary>
public sealed record Fragmentation(string Zone, long BlocksOrder4Plus, long BlocksOrder7Plus, long BytesOrder4Plus, long BytesOrder7Plus)
{
    /// <summary>The orders the plan's thresholds are written in (§4.1).</summary>
    public const int SmallOrder = 4;

    public const int LargeOrder = 7;

    private const string Normal = "Normal";

    private const string Low = "DMA32";

    /// <summary>The low zone where the kernel lists no <see cref="Low"/> (arm64). Beside it (x86-64) this is 16 MB the kernel keeps for old
    /// devices: its one to three always-free large blocks would hide a shortage.</summary>
    private const string LowWithoutDma32 = "DMA";

    /// <summary>The zones a <c>GFP_KERNEL</c> request can use, summed: the one it asks first, <see cref="Normal"/>, and the low one it falls back
    /// to. <see cref="Normal"/> alone is often empty in normal work; measured at 15 failures (2027-01-01), both together held 0 to 2 blocks.</summary>
    public static Reading<Fragmentation> Usable(IReadOnlyList<BuddyZone> zones, long pageSizeBytes)
    {
        var low = zones.Any(z => z.Zone == Low) ? Low : LowWithoutDma32;
        var matching = zones.Where(z => z.Zone == low || z.Zone == Normal).ToList();
        return matching.Count == 0
            ? Reading.Missing<Fragmentation>($"/proc/buddyinfo lists no zone {Low}, {LowWithoutDma32} or {Normal}")
            : Reading.Of(new Fragmentation(
                string.Join('+', matching.Select(z => z.Zone).Distinct(StringComparer.Ordinal)),
                Blocks(matching, SmallOrder),
                Blocks(matching, LargeOrder),
                Bytes(matching, SmallOrder, pageSizeBytes),
                Bytes(matching, LargeOrder, pageSizeBytes)));
    }

    private static long Blocks(IEnumerable<BuddyZone> zones, int fromOrder) =>
        zones.Sum(z => z.FreeBlocksByOrder.Skip(fromOrder).Sum());

    private static long Bytes(IEnumerable<BuddyZone> zones, int fromOrder, long pageSizeBytes) =>
        zones.Sum(z => z.FreeBlocksByOrder.Select((count, order) => order >= fromOrder ? count * (pageSizeBytes << order) : 0).Sum());
}
