namespace WslCare.Core.WslContainers;

/// <summary>
/// The symbolic links of one volume, read backwards: under which names a file is known. A model cache keeps <c>blobs/&lt;hash&gt;</c> and
/// gives it its name by a link, so a pattern of the person matches the link and not the file.
/// </summary>
/// <remarks>A link is never followed. Where its target cannot be told for certain, more files get its name, never fewer: for an absolute one, as
/// a container sees it, or one that leaves the volume, every end of the target counts as a place in the volume; and behind <c>..</c> after a
/// folder, which may be a link itself, every path that ends with the words after it is the target.</remarks>
public sealed class VolumeLinks
{
    /// <summary>The most names that are looked at for one file; one with more is kept. Not configurable.</summary>
    private const int MaxNames = 1_000;

    public static readonly VolumeLinks None = new([], []);

    private readonly Dictionary<string, HashSet<string>> _byTarget = new(StringComparer.Ordinal);

    /// <summary>The links whose target is any path with this end; with an empty text any folder.</summary>
    private readonly Dictionary<string, HashSet<string>> _byEnd = new(StringComparer.Ordinal);

    /// <param name="links">The links.</param>
    /// <param name="destinations">The folders at which containers have the volume.</param>
    public VolumeLinks(IReadOnlyList<WslcLink> links, IEnumerable<string> destinations)
    {
        var roots = destinations.Select(d => d.TrimEnd('/')).ToHashSet(StringComparer.Ordinal);
        foreach (var link in links)
        {
            foreach (var target in Targets(link, roots))
            {
                Add(_byTarget, target, link.Path);
            }

            if (End(link.Target) is { } end)
            {
                Add(_byEnd, end, link.Path);
            }
        }
    }

    private static void Add(Dictionary<string, HashSet<string>> links, string target, string path)
    {
        if (!links.TryGetValue(target, out var names))
        {
            links[target] = names = new HashSet<string>(StringComparer.Ordinal);
        }

        names.Add(path);
    }

    /// <summary>The words of <paramref name="target"/> after its last <c>..</c> that follows a folder; <c>null</c> when it has none.</summary>
    private static string? End(string target)
    {
        var words = target.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(w => w != ".").ToList();
        return words.SkipWhile(w => w == "..").Contains("..", StringComparer.Ordinal) ? string.Join('/', words.Skip(words.LastIndexOf("..") + 1)) : null;
    }

    /// <summary>The links that may lead to the file or folder <paramref name="path"/>.</summary>
    private IEnumerable<string> To(string path) => Ends([.. path.Split('/')]).Append(string.Empty).SelectMany(e => _byEnd.GetValueOrDefault(e, [])).Concat(_byTarget.GetValueOrDefault(path, []));

    /// <summary>Every name of the file <paramref name="path"/>, its own first; <c>null</c> when there are too many to look at.</summary>
    public IReadOnlyCollection<string>? NamesOf(string path)
    {
        var names = new HashSet<string>(StringComparer.Ordinal) { path };
        var open = new Queue<(string Name, IReadOnlyList<string> Through)>([(path, [])]);
        while (open.TryDequeue(out var at))
        {
            foreach (var (target, link) in Above(at.Name).SelectMany(t => To(t).Select(l => (t, l))))
            {
                var name = target.Length == 0 ? $"{link}/{at.Name}" : link + at.Name[target.Length..];
                // A link to a folder above itself would give names without end; the second time through it adds no new word.
                if (at.Through.Contains(link, StringComparer.Ordinal) || !names.Add(name))
                {
                    continue;
                }

                if (names.Count > MaxNames)
                {
                    return null;
                }

                open.Enqueue((name, [.. at.Through, link]));
            }
        }

        return names;
    }

    /// <summary><paramref name="path"/> and every folder above it, the volume itself as an empty text.</summary>
    private static IEnumerable<string> Above(string path)
    {
        for (var end = path.Length; end > 0; end = path.LastIndexOf('/', end - 1))
        {
            yield return path[..end];
        }

        yield return string.Empty;
    }

    private static IEnumerable<string> Targets(WslcLink link, HashSet<string> roots)
    {
        var words = link.Target.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(w => w != ".").ToList();
        if (link.Target.StartsWith('/'))
        {
            return roots.Contains(link.Target.TrimEnd('/')) ? Ends(words).Append(string.Empty) : Ends(words);
        }

        var place = new List<string>(link.Path.Split('/')[..^1]);
        // Behind ".." after a folder that is itself a link, or above the volume, the place is not known.
        var certain = true;
        foreach (var (word, i) in words.Select((w, i) => (w, i)))
        {
            if (word != "..")
            {
                place.Add(word);
                continue;
            }

            certain &= place.Count > 0 && (i == 0 || words[i - 1] == "..");
            if (place.Count > 0)
            {
                place.RemoveAt(place.Count - 1);
            }
        }

        var named = string.Join('/', place);
        return certain ? [named] : Ends([.. words.Skip(words.LastIndexOf("..") + 1)]).Append(named);
    }

    /// <summary><c>c</c>, <c>b/c</c> and <c>a/b/c</c> for the words of <c>/a/b/c</c>.</summary>
    private static IEnumerable<string> Ends(List<string> words) => Enumerable.Range(0, words.Count).Select(i => string.Join('/', words.Skip(i)));
}
