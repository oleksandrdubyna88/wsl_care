using FluentAssertions;

using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;

namespace WslCare.Core.Tests.Files;

/// <summary>
/// The ONE deletion policy (plan §15a C1), as a table over both path families. Paths here are
/// already real; the file-system tests cover how a spelled path becomes one.
/// </summary>
public sealed class DeletionPolicyTests
{
    private static DeletionPolicy LinuxPolicy()
    {
        var paths = new LinuxHostPaths(new LinuxEnvironment("/home/me", "/etc", "/var", "/tmp", "/home/me/.config"));
        return new DeletionPolicy(ProtectedRoots.From(paths, p => p), PathRules.Linux);
    }

    private static DeletionPolicy WindowsPolicy()
    {
        var paths = new WindowsHostPaths(new WindowsEnvironment(
            @"C:\Users\me", @"C:\Users\me\AppData\Roaming", @"C:\Users\me\AppData\Local", @"C:\ProgramData", @"C:\Users\me\AppData\Local\Temp"));
        return new DeletionPolicy(ProtectedRoots.From(paths, p => p), PathRules.Windows);
    }

    private static DeletionRequest Delete(string path, string root, DeletionPermit permit = DeletionPermit.None) =>
        new(FileOperation.Delete, path, string.Empty, root, "test", permit);

    private static DeletionRequest Move(string from, string to, string root, DeletionPermit permit = DeletionPermit.None) =>
        new(FileOperation.Move, from, to, root, "test", permit);

    [Theory]
    [Critical]
    [InlineData("/var/log/wsl-care", "/var/log/wsl-care", DeletionRule.OutsideDeclaredRoot)]
    [InlineData("/var/log/other/x", "/var/log/wsl-care", DeletionRule.OutsideDeclaredRoot)]
    [InlineData("/var/log/wsl-care-old/x", "/var/log/wsl-care", DeletionRule.OutsideDeclaredRoot)]
    [InlineData("/home/me/.claude/projects/p/s.jsonl", "/home/me", DeletionRule.AgentFolder)]
    [InlineData("/home/me/.codex/sessions/2026/x.jsonl", "/home/me/.codex", DeletionRule.AgentFolder)]
    [InlineData("/home/me/.cache/antigravity/x", "/home/me/.cache", DeletionRule.AgentFolder)]
    [InlineData("/home/me/git/repo/bin", "/home/me/git/repo", DeletionRule.GitFolder)]
    [InlineData("/home/me/git/_wt/x", "/home/me", DeletionRule.GitFolder)]
    [InlineData("/tmp/claude/shell-snapshots/x", "/tmp", DeletionRule.ClaudeTemp)]
    [InlineData("/etc/x", "/", DeletionRule.RootTooBroad)]
    [InlineData("/home/me/anything", "/home/me", DeletionRule.RootTooBroad)]
    public void Linux_the_never_list_refuses_by_the_named_rule(string path, string root, DeletionRule expected)
    {
        var verdict = LinuxPolicy().Decide(Delete(path, root));

        verdict.Should().BeOfType<DeletionVerdict.Refused>().Which.Rule.Should().Be(expected);
    }

    /// <summary>A24 (#241): its permit opens <c>bin</c> and <c>obj</c> directly in a project below <c>~/git</c>, and nothing else there.</summary>
    [Theory]
    [Critical]
    [InlineData("/home/me/git/repo/App/bin", "/home/me/git/repo/App", true)]
    [InlineData("/home/me/git/repo/App/obj/Debug/App.dll", "/home/me/git/repo/App", true)]
    [InlineData("/home/me/git/repo/App", "/home/me/git/repo", false)]
    [InlineData("/home/me/git/repo/App/Program.cs", "/home/me/git/repo/App", false)]
    [InlineData("/home/me/git/repo/App/src/bin", "/home/me/git/repo/App", false)]
    [InlineData("/home/me/git/bin", "/home/me/git", false)]
    [InlineData("/home/me/git/repo/.git/bin", "/home/me/git/repo/.git", false)]
    [InlineData("/home/me/.claude/bin", "/home/me/.claude", false)]
    [InlineData("/home/me/other/App/bin", "/home/me/git/repo/App", false)]
    public void The_permit_for_old_build_output_opens_bin_and_obj_of_a_project_only(string path, string root, bool allowed)
    {
        LinuxPolicy().Decide(Delete(path, root, DeletionPermit.OldBuildOutput)).Should().Match<DeletionVerdict>(v => v is DeletionVerdict.Refused != allowed);
        LinuxPolicy().Decide(Move(path, "/home/me/git/repo/App/bin", root, DeletionPermit.OldBuildOutput)).Should().BeOfType<DeletionVerdict.Refused>();
    }

    [Theory]
    [Critical]
    [InlineData(@"C:\Users\me\AppData\Local\Temp\claude\x", @"C:\Users\me\AppData\Local\Temp", DeletionRule.ClaudeTemp)]
    [InlineData(@"C:\Users\me\AppData\Local\Temp\CLAUDE\x", @"C:\Users\me\AppData\Local\Temp", DeletionRule.ClaudeTemp)]
    [InlineData(@"C:\Users\me\.claude\projects\p\s.jsonl", @"C:\Users\me", DeletionRule.AgentFolder)]
    [InlineData(@"C:\Users\me\AppData\Local\AnthropicClaude\x", @"C:\Users\me\AppData\Local", DeletionRule.AgentFolder)]
    [InlineData(@"C:\Users\me\AppData\Roaming\Claude\x", @"C:\Users\me\AppData\Roaming", DeletionRule.AgentFolder)]
    [InlineData(@"C:\Users\me\git\repo\bin", @"C:\Users\me\git", DeletionRule.GitFolder)]
    [InlineData(@"D:\other\x", @"C:\Users\me\AppData\Local\Temp", DeletionRule.OutsideDeclaredRoot)]
    [InlineData(@"C:\Windows\Temp\x", @"C:\", DeletionRule.RootTooBroad)]
    public void Windows_the_never_list_refuses_by_the_named_rule_case_insensitively(string path, string root, DeletionRule expected)
    {
        var verdict = WindowsPolicy().Decide(Delete(path, root));

        verdict.Should().BeOfType<DeletionVerdict.Refused>().Which.Rule.Should().Be(expected);
    }

    [Theory]
    [Critical]
    [InlineData("/home/me/.codex/x", DeletionRule.ProtectedDestination)]
    [InlineData("/home/me/git/x", DeletionRule.ProtectedDestination)]
    [InlineData("/tmp/claude/x", DeletionRule.ProtectedDestination)]
    [InlineData("/mnt/elsewhere/x", DeletionRule.OutsideDeclaredRoot)]
    public void A_move_destination_is_judged_too(string destination, DeletionRule expected)
    {
        var verdict = LinuxPolicy().Decide(Move("/mnt/archive/staging/x", destination, "/mnt/archive"));

        verdict.Should().BeOfType<DeletionVerdict.Refused>().Which.Rule.Should().Be(expected);
    }

    [Theory]
    [Critical]
    [InlineData("/top/srv", "/top", DeletionRule.GitFolder)]
    [InlineData("/top/scratch", "/top", DeletionRule.ClaudeTemp)]
    [InlineData("/data/stuff", "/data", DeletionRule.GitFolder)]
    [InlineData("/cache/old", "/cache", DeletionRule.AgentFolder)]
    public void A_folder_that_holds_a_protected_root_is_never_deleted_or_moved_whole(string path, string root, DeletionRule expected)
    {
        var policy = new DeletionPolicy(new ProtectedRoots("/home/me", ["/cache/old/agent"], ["/top/srv/git", "/data/stuff/deep/git"], ["/top/scratch/claude"]), PathRules.Linux);

        policy.Decide(Delete(path, root)).Should().BeOfType<DeletionVerdict.Refused>().Which.Rule.Should().Be(expected);
        policy.Decide(Move(path, root + "/aside", root)).Should().BeOfType<DeletionVerdict.Refused>().Which.Rule.Should().Be(expected);
    }
}
