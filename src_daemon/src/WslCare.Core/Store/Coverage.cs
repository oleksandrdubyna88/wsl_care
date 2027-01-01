namespace WslCare.Core.Store;

/// <summary>The time in which the runs of a machine were collected: from <paramref name="Since"/> to <paramref name="Until"/>, without the gaps.</summary>
internal sealed record Coverage(DateTimeOffset Since, DateTimeOffset Until, IReadOnlyList<StoreGap> Gaps)
{
    /// <summary>What several databases cover together. A gap stays only where none of them has the time.</summary>
    /// <param name="parts">At least one.</param>
    public static Coverage Join(IEnumerable<Coverage> parts)
    {
        var spans = parts.SelectMany(p => p.Spans()).OrderBy(s => s.From).ToList();
        var gaps = new List<StoreGap>();
        var until = spans[0].To;
        foreach (var span in spans)
        {
            if (span.From > until)
            {
                gaps.Add(new StoreGap(until, span.From));
            }

            until = span.To > until ? span.To : until;
        }

        return new Coverage(spans[0].From, until, gaps);
    }

    private IEnumerable<StoreGap> Spans()
    {
        var from = Since;
        foreach (var gap in Gaps.OrderBy(g => g.From))
        {
            yield return new StoreGap(from, gap.From);
            from = gap.To;
        }

        yield return new StoreGap(from, Until);
    }
}
