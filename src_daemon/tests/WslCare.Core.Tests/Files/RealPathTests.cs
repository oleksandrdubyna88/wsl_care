using FluentAssertions;

using WslCare.Core.Files;
using WslCare.Core.Hosting;

namespace WslCare.Core.Tests.Files;

/// <summary>
/// The walk that turns a spelled path into the path the kernel would act on. The disk is a
/// dictionary here: link path → target.
/// </summary>
public sealed class RealPathTests
{
    private static Func<string, LinkInspection> Links(PathRules rules, params (string Link, string Target)[] links)
    {
        var table = links.ToDictionary(l => rules.Normalize(l.Link), l => l.Target, StringComparer.FromComparison(rules.Comparison));
        return path => table.TryGetValue(rules.Normalize(path), out var target) ? new LinkInspection.Link(target) : LinkInspection.NotALink;
    }

    /// <summary>The walk's answer when it is expected to resolve.</summary>
    private static string Resolved(string path, PathRules rules, Func<string, LinkInspection> inspect) =>
        RealPath.Resolve(path, rules, inspect).Should().BeOfType<RealPathResult.Resolved>().Subject.Path;

    [Fact]
    [Critical]
    public void Dot_dot_after_a_link_climbs_from_the_link_target_not_from_the_link()
    {
        // ~/cleanup/link -> ~/.claude/projects; "link/../x" is therefore ~/.claude/x, inside the agent folder.
        var links = Links(PathRules.Linux, ("/home/me/cleanup/link", "/home/me/.claude/projects"));

        Resolved("/home/me/cleanup/link/../x", PathRules.Linux, links).Should().Be("/home/me/.claude/x");
    }

    [Fact]
    [Additional]
    public void A_relative_link_target_is_resolved_against_the_link_parent()
    {
        var links = Links(PathRules.Linux, ("/home/me/a/link", "../b/target"));

        Resolved("/home/me/a/link/file", PathRules.Linux, links).Should().Be("/home/me/b/target/file");
    }

    [Fact]
    [Additional]
    public void A_cycle_of_links_is_unresolvable_not_a_hang()
    {
        var links = Links(PathRules.Linux, ("/a", "/b"), ("/b", "/a"));

        var result = RealPath.Resolve("/a/x", PathRules.Linux, links);

        result.Should().BeOfType<RealPathResult.Unresolvable>().Which.Reason.Should().Contain("too many levels of links");
    }

    [Fact]
    [Additional]
    public void Windows_junction_to_another_drive_changes_the_root_prefix()
    {
        var links = Links(PathRules.Windows, (@"C:\Users\me\AppData\Local\Temp\junc", @"D:\data\claude"));

        Resolved(@"C:\Users\me\AppData\Local\Temp\junc\projects\x", PathRules.Windows, links)
            .Should().Be(@"D:\data\claude\projects\x");
    }
}
