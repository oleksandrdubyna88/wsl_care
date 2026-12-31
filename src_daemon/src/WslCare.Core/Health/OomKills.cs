namespace WslCare.Core.Health;

/// <summary>A limited group (a systemd unit or scope, a container) that ran out of its own memory, and how often.</summary>
public sealed record OomGroup(string Name, int Kills);

/// <summary>
/// The kernel's OOM kills of one window, split by WHO ran out of memory: the machine, or one group that hit its own limit (#256: a
/// machine with a limited unit read "critical" 119 times while it never ran out itself).
/// </summary>
/// <param name="Machine">Kills that are not proven to be one group's: another constraint, or no summary line to say.</param>
/// <param name="Groups">The groups that hit their own limit, most kills first.</param>
/// <remarks>
/// <para>The kernel holds one lock for a kill, so its "invoked oom-killer" line is followed by ITS summary
/// (<c>oom-kill:constraint=…</c>) before the next kill starts. The lines are therefore paired in journal order, never by their
/// numbers: an equal number of unrelated lines proves nothing.</para>
/// <para>The limit of that: neither line names the other's process, so when the journal lost a kill's summary AND the next kill's first
/// line, the two halves left over read as one kill. Nothing the kernel prints tells it.</para>
/// </remarks>
public sealed record OomKills(int Machine, IReadOnlyList<OomGroup> Groups)
{
    public const string Invoked = "invoked oom-killer";

    /// <summary>What the journal is searched for; the policy's text slot takes no "=".</summary>
    public const string SummaryWords = "oom-kill:constraint";

    private const string Summary = SummaryWords + "=";

    private const string GroupConstraint = "CONSTRAINT_MEMCG";
    private const string GroupField = "oom_memcg=";
    private const int IdLength = 64;
    private const int ShownIdLength = 12;

    public static readonly OomKills None = new(0, []);

    public int Total => Machine + Groups.Sum(g => g.Kills);

    /// <summary>The kills in <paramref name="lines"/>, the kernel's lines in journal order; lines of anything else do not count.</summary>
    public static OomKills Of(IEnumerable<string> lines)
    {
        var groups = new List<string>();
        var (machine, open) = (0, false);
        foreach (var line in lines)
        {
            if (line.Contains(Invoked, StringComparison.Ordinal))
            {
                machine += open ? 1 : 0;
                open = true;
            }
            else if (line.IndexOf(Summary, StringComparison.Ordinal) is >= 0 and var at)
            {
                open = false;
                machine += AddGroup(line[(at + Summary.Length)..], groups) ? 0 : 1;
            }
        }

        return new(machine + (open ? 1 : 0), Counted(groups));
    }

    private static List<OomGroup> Counted(IEnumerable<string> groups) =>
        Named([.. groups.GroupBy(g => g, StringComparer.Ordinal).Select(g => new OomGroup(g.Key, g.Count()))]);

    /// <summary>Counted by the whole path; shown by the last segment, with the one above it where two groups share it.</summary>
    private static List<OomGroup> Named(IReadOnlyList<OomGroup> byPath)
    {
        var shared = byPath.GroupBy(g => ShortName(g.Name), StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        return [.. byPath.Select(g => g with { Name = shared.Contains(ShortName(g.Name)) ? WithParent(g.Name) : ShortName(g.Name) })
            .OrderByDescending(g => g.Kills).ThenBy(g => g.Name, StringComparer.Ordinal)];
    }

    private static string WithParent(string path) => $"{ShortName(path[..Math.Max(0, path.LastIndexOf('/'))])}/{ShortName(path)}";

    private static bool AddGroup(string summary, List<string> groups)
    {
        var fields = summary.Split(',');
        var path = fields[0] == GroupConstraint ? fields.FirstOrDefault(f => f.StartsWith(GroupField, StringComparison.Ordinal)) : null;
        if (path is null || path.Length == GroupField.Length)
        {
            return false;
        }

        groups.Add(path[GroupField.Length..]);
        return true;
    }

    /// <summary>The group's own name: the last segment of its path, a container's 64-digit id cut as Docker shows it.</summary>
    private static string ShortName(string path)
    {
        var name = Collectors.Procfs.ProcText.LastSegment(path);
        var id = Enumerable.Range(0, Math.Max(0, name.Length - IdLength + 1)).Where(i => name.Skip(i).Take(IdLength).All(char.IsAsciiHexDigitLower)).Cast<int?>().FirstOrDefault();
        return id is { } start ? name.Remove(start + ShownIdLength, IdLength - ShownIdLength) : name;
    }
}
