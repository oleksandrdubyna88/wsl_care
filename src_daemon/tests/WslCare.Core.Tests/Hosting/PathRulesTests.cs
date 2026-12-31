using FluentAssertions;

using WslCare.Core.Hosting;

namespace WslCare.Core.Tests.Hosting;

/// <summary>
/// The one comparison every protective rule rests on, on both path families, on whichever OS runs
/// the suite.
/// </summary>
public sealed class PathRulesTests
{
    [Theory]
    [Critical]
    [InlineData("/home/me/git/repo", "/home/me/git", true)]
    [InlineData("/home/me/git", "/home/me/git", false)]
    [InlineData("/home/me/gitx/repo", "/home/me/git", false)]
    [InlineData("/home/me/Git/repo", "/home/me/git", false)]
    [InlineData("/home/me/git/", "/home/me/git", false)]
    [InlineData("/etc/x", "/", true)]
    public void Linux_strictly_under_is_a_proper_descendant_and_case_sensitive(string path, string root, bool expected)
    {
        PathRules.Linux.IsStrictlyUnder(path, root).Should().Be(expected);
    }

    [Theory]
    [Critical]
    [InlineData(@"C:\Users\me\git\repo", @"C:\Users\me\git", true)]
    [InlineData(@"C:\Users\ME\GIT\repo", @"c:\users\me\git", true)]
    [InlineData(@"C:/Users/me/git/repo", @"C:\Users\me\git", true)]
    [InlineData(@"C:\Users\me\gitx\repo", @"C:\Users\me\git", false)]
    [InlineData(@"C:\Users\me\git", @"C:\Users\me\git\", false)]
    [InlineData(@"D:\Users\me\git\repo", @"C:\Users\me\git", false)]
    [InlineData(@"C:\Windows", @"C:\", true)]
    public void Windows_strictly_under_is_case_insensitive_and_accepts_both_separators(string path, string root, bool expected)
    {
        PathRules.Windows.IsStrictlyUnder(path, root).Should().Be(expected);
    }
}
