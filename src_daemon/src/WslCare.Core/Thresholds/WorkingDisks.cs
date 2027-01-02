using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;

namespace WslCare.Core.Thresholds;

/// <summary>The physical disks that hold a lettered volume of at least <c>disk.volumeFreeMinSizeGib</c>: the keyboard's 30 MB stick is
/// none. By size and not by bus, because an external disk of 2 TB holds data that matters.</summary>
/// <param name="Unmapped">Why a large volume may stand on a disk that is not in <paramref name="Numbers"/>; empty when each size and each disk was read.</param>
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

        // A machine that runs Windows has a volume, so an empty list is an answer that was not read whole.
        if (list.Count == 0)
        {
            return new(new HashSet<int>(), "Windows listed no volume");
        }

        var floor = config.Int(ConfigKeys.Disk.VolumeFreeMinSizeGib) * Gib;
        var facts = list.Select(v => (v.Letter, Disk: Reading.Combine(v.SizeBytes, v.DiskNumber, (_, number) => number), Small: v.SizeBytes is Reading<long>.Available { Value: var s } && s < floor)).Where(v => !v.Small).ToList();
        var unmapped = facts.Where(v => !v.Disk.IsAvailable).Select(v => $"{v.Letter}: {v.Disk.ReasonOrEmpty}");
        return new(facts.Select(v => v.Disk).OfType<Reading<int>.Available>().Select(d => d.Value).ToHashSet(), string.Join("; ", unmapped));
    }
}
