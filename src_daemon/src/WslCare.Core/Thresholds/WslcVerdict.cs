using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;

namespace WslCare.Core.Thresholds;

/// <summary><c>disk.wslc</c>, PURE: the disk file of WSL containers (#272). Each session has its own; the LARGEST is judged, and the
/// value names every file. How full a disk is inside is <see cref="WslcInsideVerdict"/>'s.</summary>
public static class WslcVerdict
{
    public const string Id = "disk.wslc";

    private const double Gib = 1L << 30;

    public static Verdict Evaluate(Reading<WslcFacts> facts, EffectiveConfig config)
    {
        var warn = config.Int(ConfigKeys.Disk.WslcWarnGib);
        var limit = warn == 0 ? "never warns (disk.wslcWarnGib is 0)" : $"warn >= {VerdictText.Number(warn)} GiB for one disk file (disk.wslcWarnGib)";
        return facts.Bind(f => f.Disks) switch
        {
            Reading<IReadOnlyList<WindowsVirtualDisk>>.Available { Value.Count: 0 } => new(Id, Level.Ok, "none", limit, "no disk file of WSL containers on this Windows account"),
            Reading<IReadOnlyList<WindowsVirtualDisk>>.Available { Value: var disks } => Judged(disks, facts.Bind(f => f.Machines), warn, limit),
            var unread => VerdictText.Unknown(Id, limit, unread.ReasonOrEmpty),
        };
    }

    private static Verdict Judged(IReadOnlyList<WindowsVirtualDisk> disks, Reading<WslcMachines> machines, int warnGib, string limit)
    {
        var value = $"{string.Join(" + ", disks.Select(d => $"{d.Name} {Size(d.SizeBytes)}"))}; {Machine(machines)}";
        var unread = disks.Where(d => !d.SizeBytes.IsAvailable).Select(d => d.SizeBytes.ReasonOrEmpty).ToList();
        var over = warnGib > 0 && disks.Any(d => d.SizeBytes.ValueOr(0) >= warnGib * Gib);
        return (over, unread.Count) switch
        {
            (true, _) => new(Id, Level.Warn, value, limit, "the disk file of WSL containers is large, and it may keep its size when something in it is removed. Its images and volumes may be the only copy: look with `wslc volume list` and `wslc images` before you remove any. wsl-care can remove old stopped containers (A25), unused images (A26) and unread large files in volumes that you name (A27); the file gets smaller only when it is compacted"),
            (_, > 0) => new(Id, Level.Unknown, value, limit, string.Join("; ", unread)),
            _ => new(Id, Level.Ok, value, limit, "the disk files of WSL containers on Windows"),
        };
    }

    /// <summary>Rounded DOWN, so a file under the limit never reads as one that reached it.</summary>
    private static string Size(Reading<long> bytes) =>
        bytes is Reading<long>.Available { Value: var b } ? (Math.Floor(b / Gib * 10) / 10).ToString("0.0", CultureInfo.InvariantCulture) + " GiB" : "not read";

    private static string Machine(Reading<WslcMachines> machines) => machines switch
    {
        Reading<WslcMachines>.Available { Value.Count: 0 } => "no virtual machine runs",
        Reading<WslcMachines>.Available { Value: var m } => $"{VerdictText.Number(m.Count)} virtual machine{(m.Count == 1 ? " holds" : "s hold")} {Size(Reading.Of(m.WorkingSetBytes))}",
        _ => "the memory of the virtual machines was not read",
    };
}
