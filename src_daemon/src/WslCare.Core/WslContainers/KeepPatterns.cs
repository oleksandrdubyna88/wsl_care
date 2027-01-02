using System.IO.Enumeration;

namespace WslCare.Core.WslContainers;

/// <summary>
/// The patterns of <c>wslContainers.keepFiles</c> as they are used: in lower case, without a <c>/</c> at either end. <c>*</c> stands for any
/// characters, a <c>/</c> too, and <c>?</c> for one. A pattern without <c>/</c> is compared with the name of the file and of each folder above
/// it; one with <c>/</c> with the path in the volume and with the path of each of those folders.
/// </summary>
public sealed class KeepPatterns(IReadOnlyList<string> settings)
{
    /// <summary>As the preview shows them.</summary>
    public IReadOnlyList<string> Used { get; } = [.. settings.Select(s => s.Trim('/')).Where(s => s.Length > 0)];

    public bool Keep(string path)
    {
        var parts = path.Split('/');
        var paths = Enumerable.Range(1, parts.Length).Select(n => string.Join('/', parts.Take(n))).ToList();
        return Used.Any(pattern => (pattern.Contains('/') ? paths : (IEnumerable<string>)parts).Any(text => FileSystemName.MatchesSimpleExpression(pattern, text, ignoreCase: true)));
    }
}
