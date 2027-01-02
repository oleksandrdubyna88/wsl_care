using WslCare.Core.Collectors;
using WslCare.Core.Records;

namespace WslCare.Core.Health;

/// <summary>The CPU time of all wsl-care units since <paramref name="Since"/>, when their slice became active: another instant is another counter.</summary>
public sealed record SliceCpu(DateTimeOffset Since, double Seconds);

/// <summary>What one unit held that the kernel cannot give back, against the limit of that unit.</summary>
public sealed record UnitMemory(string Unit, long Bytes, long LimitBytes)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public double Share => (double)Bytes / LimitBytes;
}

/// <summary>Bytes that really went from and to a disk, not those a cache answered.</summary>
public sealed record DiskBytes(long Read, long Written);

/// <summary>What wsl-care itself costs, as one full run read it (#230).</summary>
/// <param name="Memory">The unit that came nearest to its own limit while the run lasted.</param>
public sealed record SelfCost(DateTimeOffset At, Reading<SliceCpu> Cpu, Reading<UnitMemory> Memory, Reading<DiskBytes> Disk)
{
    /// <summary>The older records, in any order: a day's figure needs more than one run.</summary>
    public IReadOnlyList<SelfCostRecord> Earlier { get; init; } = [];

    public static SelfCost Unavailable(DateTimeOffset at, string reason) =>
        new(at, Reading.Missing<SliceCpu>(reason), Reading.Missing<UnitMemory>(reason), Reading.Missing<DiskBytes>(reason));

    /// <summary>What the history line keeps; <c>null</c> when nothing was read.</summary>
    public SelfCostRecord? ToRecord()
    {
        var record = new SelfCostRecord(At, OrNull(Cpu), OrNull(Memory), OrNull(Disk));
        return record is { Cpu: null, Memory: null, Disk: null } ? null : record;
    }

    private static T? OrNull<T>(Reading<T> reading) where T : class => reading is Reading<T>.Available { Value: var value } ? value : null;
}

/// <summary>The same on a history line. A member is absent when the figure was not read, never 0.</summary>
public sealed record SelfCostRecord(DateTimeOffset At, SliceCpu? Cpu, UnitMemory? Memory, DiskBytes? Disk)
{
    public static IReadOnlyList<SelfCostRecord> In(IEnumerable<RunRecord> records) => [.. records.Select(r => r.SelfCost).OfType<SelfCostRecord>()];
}

/// <summary>The CPU seconds of the last day, and the hours of it that are covered.</summary>
public sealed record CpuDay(double Seconds, TimeSpan Covered)
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    /// <summary>
    /// The counter's growth between the readings of the last 24 hours, PURE. A growth that began before them counts for its part inside them,
    /// as if it were even. A new counter (another start of the slice, or a value that fell) counts whole from its own start. A
    /// shorter history is never scaled up.
    /// </summary>
    public static CpuDay Of(IReadOnlyList<SelfCostRecord> earlier, DateTimeOffset now, SliceCpu cpu)
    {
        var from = now - Day;
        var readings = earlier.Where(r => r.Cpu is not null && r.At < now).OrderBy(r => r.At).Select(r => (r.At, Cpu: r.Cpu!)).Append((At: now, Cpu: cpu)).ToList();
        var growths = readings.Select((r, i) => Growth(i == 0 ? null : readings[i - 1], r)).Where(g => g.To > from).ToList();
        var first = growths.Min(g => g.From);
        return new CpuDay(growths.Sum(g => g.Seconds * Inside(g.From, g.To, from)), now - (first > from ? first : from));
    }

    private static (DateTimeOffset From, DateTimeOffset To, double Seconds) Growth((DateTimeOffset At, SliceCpu Cpu)? before, (DateTimeOffset At, SliceCpu Cpu) after)
    {
        if (before is { } b && b.Cpu.Since == after.Cpu.Since && after.Cpu.Seconds >= b.Cpu.Seconds)
        {
            return (b.At, after.At, after.Cpu.Seconds - b.Cpu.Seconds);
        }

        var since = before is { } older && older.At > after.Cpu.Since ? older.At : after.Cpu.Since;
        return (since < after.At ? since : after.At, after.At, after.Cpu.Seconds);
    }

    private static double Inside(DateTimeOffset start, DateTimeOffset end, DateTimeOffset from) => start >= from ? 1 : (end - from) / (end - start);
}
