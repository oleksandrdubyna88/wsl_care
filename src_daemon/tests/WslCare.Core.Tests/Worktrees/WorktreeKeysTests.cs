using FluentAssertions;

using WslCare.Core.Config;

namespace WslCare.Core.Tests.Worktrees;

/// <summary>
/// E19.S3 (PLAN_disk_hygiene_windows.md §3.9, E19 stories §3 decisions 3, 8, 11): the <c>worktrees.*</c> keys — their defaults, their
/// trust (<c>roots</c> is the USER layer's, judged at every use, like <c>archive.baseFolder</c>; the lists that loosen what a cleanup may
/// delete are the machine layer's) and the shape of a root.
/// </summary>
public sealed class WorktreeKeysTests
{

    [Theory]
    [Critical]
    [InlineData("worktrees.maxRoots")]
    [InlineData("worktrees.buildArtifactPatterns")]
    [InlineData("worktrees.wslAutomountRoots")]
    public void A_key_that_widens_what_a_cleanup_may_delete_is_the_machine_layers(string name)
    {
        ConfigKeys.Find(name)!.Trust.MachineOnly.Should().BeTrue($"{name} loosens what is deleted");
    }

    [Fact]
    [Additional]
    public void The_idle_threshold_and_the_budgets_only_tighten_from_the_user_layer()
    {
        ConfigKeys.Find("worktrees.idleDays")!.Trust.Safe.Should().Be(SafeDirection.Higher, "a shorter idle loosens what is deleted");
        ConfigKeys.Find("worktrees.artifactSkewMinutes")!.Trust.Safe.Should().Be(SafeDirection.Lower, "a larger skew admits more files as artifacts");
        ConfigKeys.Find("worktrees.scanMaxEntries")!.Trust.Safe.Should().Be(SafeDirection.Lower);
        ConfigKeys.Find("worktrees.scanMaxSeconds")!.Trust.Safe.Should().Be(SafeDirection.Lower);
        ConfigKeys.Find("worktrees.projectFileExtensions")!.Trust.Safe.Should().Be(SafeDirection.Subset, "a new extension widens the rule");
    }

    [Theory]
    [Additional]
    [InlineData(@"D:\work", true)]
    [InlineData(@"d:\work\sub dir\x", true)]
    [InlineData(@"D:\", true)]
    [InlineData("", false)]
    [InlineData("work", false)]
    [InlineData("D:work", false)]
    [InlineData("/mnt/d/work", false)]
    [InlineData("/work", false)]
    [InlineData(@"\\server\share\work", false)]
    [InlineData(@"\\?\D:\work", false)]
    [InlineData(@"\\.\D:\work", false)]
    [InlineData(@"D:\work\..\x", false)]
    [InlineData(@"D:\work\.\x", false)]
    [InlineData(@"D:\work\\x", false)]
    [InlineData("D:\\work\u0007x", false)]
    [InlineData("D:\\work\nx", false)]
    public void A_root_member_is_a_drive_letter_path_and_nothing_else(string value, bool accepted)
    {
        var rule = new TextRule.WindowsLocalPath();

        (rule.Problem(value).Length == 0).Should().Be(accepted, rule.Problem(value));
    }
}
