using System.Globalization;

using WslCare.Core.Collectors;

namespace WslCare.Core.Thresholds;

/// <summary>Who is in swap (#256): a swap warning alone did not say that a database lived there. PURE; it adds words and never
/// changes a level.</summary>
public static class SwapHolders
{
    private const int Shown = 3;
    private const double Gib = 1024d * 1024 * 1024;

    /// <summary>The warning <paramref name="swap"/> with the largest swap users of the snapshot — which leaves out processes counted with
    /// their container, so it claims no share of the whole. Never an argument.</summary>
    public static Verdict Named(Verdict swap, Reading<ProcessSnapshot> processes)
    {
        var holders = processes.Map(p => p.All.Where(e => e.SwapBytes.ValueOr(0) > 0).OrderByDescending(e => e.SwapBytes.ValueOr(0)).Take(Shown).ToList()).ValueOr([]);
        return swap.Level == Level.Warn && holders.Count > 0
            ? swap with { Reason = $"{swap.Reason}; the largest outside the containers: {string.Join(", ", holders.Select(Line))}" }
            : swap;
    }

    private static string Line(ProcessEntry p) => string.Create(CultureInfo.InvariantCulture, $"{p.Name} {p.SwapBytes.ValueOr(0) / Gib:0.00} GiB");
}
