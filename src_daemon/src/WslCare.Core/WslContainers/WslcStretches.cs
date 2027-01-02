namespace WslCare.Core.WslContainers;

/// <summary>A time in which something ran that may have held a file open, or may have read one without a date.</summary>
public interface IWslcStretch
{
    /// <summary>The earliest time at which it can have begun.</summary>
    DateTimeOffset Made { get; }

    /// <summary>The latest time at which it can have ended.</summary>
    DateTimeOffset Until { get; }
}

/// <summary>
/// Makes a list of stretches short without a loss: two of one key become one that began with the earlier and ended with the later. A file that was
/// read after the begin counts as used until the end, so a joined stretch keeps more, never less.
/// </summary>
public static class WslcStretches
{
    /// <summary>A read is counted a day late at most anyway (<see cref="WslcRules.ReadTimeError"/>), so what began within a day is one.</summary>
    private static readonly TimeSpan OneDay = TimeSpan.FromDays(1);

    /// <summary>At most about one stretch for each key and day.</summary>
    public static IReadOnlyList<T> Joined<T>(IEnumerable<T> all, Func<T, string> key, Func<T, T, T> join)
        where T : IWslcStretch =>
        [.. all.GroupBy(key, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).SelectMany(g => OfOneKey(g, join))];

    /// <summary>At most <paramref name="most"/> of <paramref name="all"/>, which one key's stretches follow each other in: the nearest neighbours
    /// are joined first. More than <paramref name="most"/> only when there are more keys.</summary>
    public static IReadOnlyList<T> Thinned<T>(IReadOnlyList<T> all, Func<T, string> key, Func<T, T, T> join, int most)
        where T : IWslcStretch
    {
        var list = all.ToList();
        while (list.Count > most)
        {
            var gaps = Enumerable.Range(1, list.Count - 1).Where(i => key(list[i]) == key(list[i - 1])).Select(i => list[i].Made - list[i - 1].Made).Order().ToList();
            if (gaps.Count == 0)
            {
                break;
            }

            var widest = gaps[Math.Min(list.Count - most, gaps.Count) - 1];
            var (shorter, left, joined) = (new List<T>(), list.Count - most, false);
            foreach (var next in list)
            {
                // A pair at a time: a joined one is not joined again in the same pass.
                joined = !joined && shorter.Count > 0 && left > 0 && key(shorter[^1]) == key(next) && next.Made - shorter[^1].Made <= widest;
                if (joined)
                {
                    shorter[^1] = join(shorter[^1], next);
                    left--;
                }
                else
                {
                    shorter.Add(next);
                }
            }

            list = shorter;
        }

        return list;
    }

    private static IEnumerable<T> OfOneKey<T>(IEnumerable<T> same, Func<T, T, T> join)
        where T : IWslcStretch
    {
        var list = new List<T>();
        foreach (var next in same.OrderBy(s => s.Made).ThenBy(s => s.Until))
        {
            if (list.Count > 0 && (next.Until <= list[^1].Until || next.Made - list[^1].Made <= OneDay))
            {
                list[^1] = join(list[^1], next);
            }
            else
            {
                list.Add(next);
            }
        }

        return list;
    }
}
