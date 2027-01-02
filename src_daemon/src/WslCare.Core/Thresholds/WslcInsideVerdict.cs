using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.WslContainers;

namespace WslCare.Core.Thresholds;

/// <summary><c>disk.wslcInside</c>, PURE: the free space INSIDE the disk of WSL containers (#344). The disk file on the Windows drive says
/// nothing about it. An older figure never makes a level: then it is unknown, with that figure and its date.</summary>
public static class WslcInsideVerdict
{
    public const string Id = "disk.wslcInside";

    private const double Gib = 1L << 30;

    public static Verdict Evaluate(Reading<WslcFacts> facts, WslcInside inside, EffectiveConfig config)
    {
        var (warn, critical) = (config.Int(ConfigKeys.Disk.WslcFreeWarnPercent), config.Int(ConfigKeys.Disk.WslcFreeCriticalPercent));
        var limit = $"warn < {VerdictText.Number(warn)} % free, critical < {VerdictText.Number(critical)} % free (disk.wslcFreeWarnPercent, disk.wslcFreeCriticalPercent)";
        if (facts.Bind(f => f.Disks) is Reading<IReadOnlyList<WindowsVirtualDisk>>.Available { Value.Count: 0 })
        {
            return new(Id, Level.Ok, "none", limit, "no disk of WSL containers on this Windows account");
        }

        if (inside is not { NotNow.Length: 0, Sample: { Total: > 0 } sample })
        {
            return VerdictText.Unknown(Id, limit, "not measured: " + (inside.NotNow.Length > 0 ? inside.NotNow : "the disk has no size") + Before(inside));
        }

        var free = 100d * sample.Free / sample.Total;
        var level = free < critical ? Level.Critical : free < warn ? Level.Warn : Level.Ok;
        return new(Id, level, string.Create(CultureInfo.InvariantCulture, $"{Size(sample.Free)} of {Size(sample.Total)} free ({Math.Floor(free):0} %)"), limit, Holds(sample) + (level == Level.Ok ? string.Empty : Help));
    }

    private const string Help =
        ". Old stopped containers, unused images and unread large files can go by A25, A26 and A27 (off until you switch them on; A27 only in the volumes that you name). A volume may be the only copy of its data";

    private static string Holds(WslcDiskSample sample) =>
        sample.Largest.Count == 0 && sample.ImageBytes == 0
            ? "the disk of WSL containers, from inside"
            : $"images hold {Size(sample.ImageBytes)}{(sample.Largest.Count > 0 ? "; the largest volumes: " + string.Join(", ", sample.Largest.Select(v => $"{v.Name} {Size(v.Bytes)}")) : string.Empty)}";

    private static string Before(WslcInside inside) => inside.Sample is { } last && inside.NotNow.Length > 0
        ? string.Create(CultureInfo.InvariantCulture, $"; on {last.At.UtcDateTime:yyyy-MM-dd} {Size(last.Free)} of {Size(last.Total)} were free")
        : string.Empty;

    /// <summary>Rounded DOWN, so free space never reads as more than there is.</summary>
    private static string Size(long bytes) => (Math.Floor(bytes / Gib * 10) / 10).ToString("0.0", CultureInfo.InvariantCulture) + " GiB";
}
