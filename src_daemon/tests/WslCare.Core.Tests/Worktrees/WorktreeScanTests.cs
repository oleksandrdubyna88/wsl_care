using FluentAssertions;

using WslCare.Core.Worktrees;

namespace WslCare.Core.Tests.Worktrees;

/// <summary>
/// E19.S3 (PLAN_disk_hygiene_windows.md §3.3 "Idle", "Build output", "The walk"; E19 stories §3 decisions 3, 11): the scan over real trees
/// under a <c>testsToDelete-</c> folder — what kind each child is, when a worktree is idle (outside its build output, plus each build
/// folder's own write, plus the admin files), which build-output folders are candidates and which are kept whole, and that a budget, a
/// denied entry or a link never makes a worktree look idle. Windows legs; read-only (nothing is deleted).
/// </summary>
public sealed class WorktreeScanTests
{
    private static WorktreeScanResult Scan(WorktreeWorld world, WorktreeSettings? settings = null, params string[] roots) =>
        world.Scanner().Run(roots.Length == 0 ? [world.Work] : roots, settings ?? WorktreeWorld.DefaultSettings(), CancellationToken.None);

    private static FolderScan Walked(WorktreeScanResult result, string name) =>
        result.Roots.SelectMany(r => r.Walked).Single(f => f.Facts.Name == name);

    [Fact]
    [Additional]
    public void A_walk_past_its_budget_is_unknown_never_idle()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WorktreeWorld.WindowsOnly);
        using var world = new WorktreeWorld("scan-budget");
        world.Main("main");
        world.Worktree("wt1");
        for (var i = 0; i < 12; i++)
        {
            world.Sandbox.File($"work/wt1/src/f{i}.cs", "x");
        }

        world.Age(world.Work);

        var result = Scan(world, WorktreeWorld.DefaultSettings() with { MaxEntries = 4 });

        var scanned = Walked(result, "wt1");
        scanned.Idle.Kind.Should().Be(IdleKind.Unknown);
        scanned.Idle.Reason.Should().Contain("entries");
        result.Complete.Should().BeFalse();
    }

    [Fact]
    [Additional]
    public void A_bin_holding_a_nested_repository_is_retained_whole()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WorktreeWorld.WindowsOnly);
        using var world = new WorktreeWorld("scan-nested-repo");
        world.Main("main");
        var folder = world.Worktree("wt1");
        world.BuildOutput(folder);
        world.Sandbox.File("work/wt1/bin/Debug/vendored/.git/HEAD", "ref: refs/heads/x");
        world.BuildOutput(Path.Combine(folder, "tools"), project: "Tools.csproj");
        world.Sandbox.File("work/wt1/tools/bin/Debug/net10.0/sub/.git", "gitdir: C:/elsewhere");
        world.Age(world.Work);

        var candidates = Walked(Scan(world), "wt1").Candidates;

        candidates.Should().HaveCount(2);
        candidates.Should().OnlyContain(c => c.Retained.Contains("nested repository"), "a .git folder or file anywhere inside retains the candidate WHOLE");
    }
}
