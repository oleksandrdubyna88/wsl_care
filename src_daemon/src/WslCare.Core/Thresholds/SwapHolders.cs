using System.Globalization;

using WslCare.Core.Collectors;

namespace WslCare.Core.Thresholds;

/// <summary>Who is in swap (#256): a swap warning alone did not say that a database lived there. PURE; it adds words and never
/// changes a level.</summary>
public static class SwapHolders
{
    private const int Shown = 3;
    private const long Mib = 1L << 20;
    private const long Gib = 1L << 30;

    /// <summary>The warning <paramref name="swap"/> with the largest swap users of the snapshot — which leaves out processes counted with
    /// their container, so it claims no share of the whole. Never an argument.</summary>
    public static Verdict Named(Verdict swap, Reading<ProcessSnapshot> processes)
    {
        if (swap.Level != Level.Warn)
        {
            return swap;
        }

        var holders = processes.Map(p => p.All.Where(e => e.SwapBytes.ValueOr(0) > 0).OrderByDescending(e => e.SwapBytes.ValueOr(0)).Take(Shown).ToList()).ValueOr([]);
        return holders.Count == 0 ? swap : swap with { Reason = $"{swap.Reason}; the largest outside the containers: {string.Join(", ", holders.Select(Line))}" };
    }

    private static string Line(ProcessEntry p) => $"{p.Name} {Size(p.SwapBytes.ValueOr(0))}";

    private static string Size(long bytes) => bytes switch
    {
        >= Gib => string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)Gib:0.0} GiB"),
        >= Mib => string.Create(CultureInfo.InvariantCulture, $"{bytes / Mib} MiB"),
        _ => "under 1 MiB",
    };
}
