using System.Reflection;
using System.Text.RegularExpressions;

using FluentAssertions;

namespace WslCare.Core.Tests;

/// <summary>
/// The two seams of plan §15a C1 are the ONLY files that may delete, move or start a process. A
/// red build, not a review comment.
/// </summary>
/// <remarks>The scan is written across whitespace (<c>File . Delete (</c> over three lines still
/// matches) because a line-by-line pattern once missed three of six sites in this family; and it has
/// a companion asserting it still matches a planted instance and the sanctioned sites, so a scanner
/// that silently stopped matching cannot pass forever.</remarks>
public sealed partial class ArchitectureTests
{
    [GeneratedRegex(@"\b(?:File|Directory)\s*\.\s*(?:Delete|Move)\s*\(|\.\s*(?:Delete|MoveTo)\s*\(|\bProcess\s*\.\s*Start\s*\(|\bnew\s+Process\s*[({]", RegexOptions.CultureInvariant)]
    private static partial Regex ForbiddenCall();

    /// <summary>Every match in <paramref name="source"/>: the 1-based line and the text matched.</summary>
    internal static IReadOnlyList<(int Line, string Text)> Scan(string source) =>
        [.. ForbiddenCall().Matches(source).Select(m => (LineOf(source, m.Index), m.Value))];

    private static IReadOnlyList<string> SourceFiles()
    {
        var root = Metadata("WslCare.SourceRoot");
        Directory.Exists(root).Should().BeTrue($"the build stamps the product source root; {root} should exist");
        return [.. Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))];
    }

    private static string Metadata(string key)
    {
        var value = typeof(ArchitectureTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key).Value;
        value.Should().NotBeNullOrWhiteSpace($"the test project stamps {key} at build time");
        return value!;
    }

    private static int LineOf(string source, int index) => source.AsSpan(0, index).Count('\n') + 1;
}
