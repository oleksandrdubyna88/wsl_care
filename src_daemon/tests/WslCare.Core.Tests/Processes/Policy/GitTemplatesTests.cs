using FluentAssertions;

using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Worktrees;

namespace WslCare.Core.Tests.Processes.Policy;

/// <summary>
/// E19.S4: the three read-only git questions as DECLARED templates (<see cref="ReadCommandTemplates.GitTopLevel"/> and its siblings), the
/// two new slot kinds, and the proof that no instance of them can be bent into <c>worktree prune</c>, a removal or <c>clean</c>. The
/// property suite (<c>CommandPolicyPropertyTests</c>) covers the same templates with generated values; these are the named cases.
/// </summary>
public sealed class GitTemplatesTests
{
    private static readonly TimeSpan Ceiling = TimeSpan.FromSeconds(5);
    private static readonly SlotKind.RelativeName Name = new();
    private static readonly SlotKind.AdminFolder Admin = new();

    private static CommandRequest Request(IReadOnlyList<string> argv) => new(argv, Ceiling, @"D:\rsd\_wt\x");

    public static TheoryData<string> RefusedNames =>
    [
        "", "-x", "--force", "..", "../x", "a/../b", "a/./b", "./a", "a//b", "//a", "/abs", @"\x", @"a\b", @"C:\x", "C:x", ":x", "a:b", ":(glob)x", ":(top)", "clean", "CLEAN", "prune", "worktree", "worktree/",
        "a*b", "a?b", "a[b", "*", "a\nb", "a\0b", "a\tb", "a\u001bb", "a\"b", "a<b", "a>b", "a|b", new string('a', 261),
    ];

    [Theory]
    [Critical]
    [MemberData(nameof(RefusedNames))]
    public void A_relative_name_with_dot_dot_or_magic_is_refused(string name)
    {
        Name.Accepts(name).Should().BeFalse($"\"{name.Replace("\n", "\\n", StringComparison.Ordinal)}\" is not a literal name beneath the working directory");
    }

    [Theory]
    [Critical]
    [InlineData("")]
    [InlineData("C:")]
    [InlineData(@"C:\")]
    [InlineData(@"repo\.git")]
    [InlineData("/home/me/repo/.git")]
    [InlineData(@"\\server\share\.git")]
    [InlineData(@"\\?\C:\repo\.git")]
    [InlineData(@"C:\repo\..\x")]
    [InlineData(@"C:\repo\.\x")]
    [InlineData(@"C:\repo\\x")]
    [InlineData(@"C:\re*po\.git")]
    [InlineData(@"C:\re?po\.git")]
    [InlineData(@"C:\a|b")]
    [InlineData(@"C:\repo:stream\.git")]
    [InlineData("C:\\repo\n\\.git")]
    [InlineData("--git-dir=C:\\repo")]
    public void An_admin_folder_that_is_anything_else_is_refused(string path)
    {
        Admin.Accepts(path).Should().BeFalse();
    }

    private static IReadOnlyList<string> Questions(params string[] names) => names;

    public static TheoryData<string> GitTemplateNames => ["git-toplevel", "git-ls-files", "git-check-ignore", "git-check-ignore-orphan"];

    private static CommandTemplate Template(string name) => ReadCommandTemplates.All.Single(t => t.Name == name);

    [Theory]
    [Critical]
    [MemberData(nameof(GitTemplateNames))]
    public void Every_git_template_is_declared_on_the_bare_program_and_begins_with_the_isolating_options(string name)
    {
        var template = Template(name);

        template.Executable.Should().Be("git.exe", "the bare name is judged; the file started is GitExecutable's, never a PATH lookup");
        template.Parts.Take(7).Select(p => ((ArgPart.Literal)p).Text).Should().Equal(
            "-c", "core.fsmonitor=false", "-c", "core.excludesFile=", "-c", "core.quotePath=false", "--no-optional-locks");
        template.Scope.Should().Be(CommandScope.Machine);
    }

    [Fact]
    [Additional]
    public void The_four_commands_the_scan_builds_are_allowed_by_the_product_policy_and_are_instances_of_their_own_template()
    {
        IReadOnlyList<(IReadOnlyList<string> Argv, string Template)> built =
        [
            (GitCommands.TopLevel(), "git-toplevel"),
            (GitCommands.TrackedFiles(Questions("bin", "obj/")), "git-ls-files"),
            (GitCommands.CheckIgnore(Questions("bin", "obj/")), "git-check-ignore"),
            (GitCommands.CheckIgnoreOrphan(@"C:\repo\.git", Questions("bin", "obj/")), "git-check-ignore-orphan"),
        ];

        foreach (var (argv, name) in built)
        {
            var verdict = CommandPolicy.Product.Review(Request(argv));
            verdict.Should().Be(CommandVerdict.Allowed, (verdict as CommandVerdict.Refused)?.Reason ?? name);
            CommandCatalogue.Product.MatchMachine(argv)!.Name.Should().Be(name);
        }
    }
}
