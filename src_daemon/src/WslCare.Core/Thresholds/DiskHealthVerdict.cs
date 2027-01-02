using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;

namespace WslCare.Core.Thresholds;

/// <summary><c>disk.physical</c>, PURE: what Windows says about the health of each physical disk. A fault counts on every disk. A health
/// that Windows does not know counts only on a disk that holds, or may hold, a working volume: a USB stick often has none.</summary>
public static class DiskHealthVerdict
{
    public const string Id = "disk.physical";

    private const string Limit = "warn: Warning, critical: Unhealthy (Windows' own health of a disk)";

    public static Verdict Evaluate(Reading<WindowsDiskFacts> facts, EffectiveConfig config) => facts.Bind(f => f.PhysicalDisks) switch
    {
        Reading<IReadOnlyList<WindowsPhysicalDisk>>.Available { Value.Count: 0 } => VerdictText.Unknown(Id, Limit, "Windows listed no physical disk"),
        Reading<IReadOnlyList<WindowsPhysicalDisk>>.Available { Value: var disks } => Judged(disks, WorkingDisks.From(facts.Bind(f => f.Volumes), config)),
        var unread => VerdictText.Unknown(Id, Limit, unread.ReasonOrEmpty),
    };

    private static Verdict Judged(IReadOnlyList<WindowsPhysicalDisk> disks, WorkingDisks working)
    {
        var levels = disks.Select(d => (Disk: d, Level: LevelOf(d.Health))).Where(d => d.Level != Level.Unknown || working.MayHold(d.Disk.Number)).ToLookup(d => d.Level, d => d.Disk);
        if (levels.Count == 0)
        {
            return VerdictText.Unknown(Id, Limit, "Windows knows the health of no disk");
        }

        return Worst(levels) switch
        {
            Level.Critical => new(Id, Level.Critical, Named(levels[Level.Critical].Concat(levels[Level.Warn])), Limit, "Windows reports the disk as failing: copy its data to a healthy disk now, then replace it"),
            Level.Warn => new(Id, Level.Warn, Named(levels[Level.Warn]), Limit, "Windows warns about the disk: copy its data to a healthy disk, then check it with its maker's tool"),
            Level.Unknown => new(Id, Level.Unknown, Named(levels[Level.Unknown]), Limit, "Windows does not know the health of the disk"),
            _ => new(Id, Level.Ok, $"{VerdictText.Number(levels[Level.Ok].Count())} healthy", Limit, "the health of the physical disks, as Windows reports it"),
        };
    }

    private static Level Worst(ILookup<Level, WindowsPhysicalDisk> levels) =>
        new[] { Level.Critical, Level.Warn, Level.Unknown }.FirstOrDefault(levels.Contains, Level.Ok);

    private static Level LevelOf(string health) => health switch
    {
        "Healthy" => Level.Ok,
        "Warning" => Level.Warn,
        "Unhealthy" => Level.Critical,
        _ => Level.Unknown,
    };

    private static string Named(IEnumerable<WindowsPhysicalDisk> disks) =>
        string.Join("; ", disks.Select(d => $"disk {VerdictText.Number(d.Number)} ({d.Model}): {(d.Health.Length == 0 ? "no answer" : d.Health)}, {d.OperationalStatus}"));
}
