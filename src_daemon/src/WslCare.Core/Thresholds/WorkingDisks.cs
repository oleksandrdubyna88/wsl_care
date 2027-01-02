using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;

namespace WslCare.Core.Thresholds;

/// <summary>The physical disks that hold a lettered volume of at least <c>disk.volumeFreeMinSizeGib</c>: the keyboard's 30 MB stick is
/// none. By size and not by bus, because an external disk of 2 TB holds data that matters.</summary>
/// <param name="Unmapped">Why a large volume may stand on a disk that is not in <paramref name="Numbers"/>; empty when each named its disk.</param>
internal sealed record WorkingDisks(IReadOnlySet<int> Numbers, string Unmapped)
{
    private const double Gib = 1L << 30;

    internal bool Complete => Unmapped.Length == 0;

    /// <summary>Whether the disk holds a working volume, or may hold one that did not name its disk.</summary>
    internal bool MayHold(int number) => Numbers.Contains(number) || !Complete;

    internal static WorkingDisks From(Reading<IReadOnlyList<WindowsVolume>> volumes, EffectiveConfig config)
    {
        if (volumes is not Reading<IReadOnlyList<WindowsVolume>>.Available { Value: var list })
        {
            return new(new HashSet<int>(), $"the volumes were not read: {volumes.ReasonOrEmpty}");
        }

        var floor = config.Int(ConfigKeys.Disk.VolumeFreeMinSizeGib) * Gib;
        var large = list.Where(v => v.SizeBytes is not Reading<long>.Available { Value: var size } || size >= floor).ToList();
        var unmapped = large.Where(v => !v.DiskNumber.IsAvailable).Select(v => $"{v.Letter}: {v.DiskNumber.ReasonOrEmpty}");
        return new(large.Select(v => v.DiskNumber).OfType<Reading<int>.Available>().Select(n => n.Value).ToHashSet(), string.Join("; ", unmapped));
    }
}
