using System.Reflection;

using FluentAssertions;
using WslCare.Core.Worktrees;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Worktrees;

/// <summary>
/// E19.S3 (PLAN_disk_hygiene_windows.md §3.3 "What each direct child folder of a root is"): the classifier answers from bounded,
/// no-link file reads alone — a worktree, an orphan, a foreign pointer, a main clone, not a git folder — with a locked flag and a
/// test-leftover flag, and it starts no process. Windows legs over a <c>testsToDelete-</c> tree.
/// </summary>
public sealed class FolderKindsTests
{
    private static FolderFacts Classify(WorktreeWorld world, string name, WorktreeSettings? settings = null)
    {
        var entry = world.Files.ListEntries(world.Work).Single(e => e.Name == name);
        return FolderKinds.Classify(world.Files, world.Paths, settings ?? WorktreeWorld.DefaultSettings(), world.Work, entry);
    }

    [Fact]
    [Additional]
    public void A_pointer_that_cannot_be_read_is_unreadable_and_never_an_orphan()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WorktreeWorld.WindowsOnly);
        using var world = new WorktreeWorld("kinds-unreadable");
        world.Main("main");
        world.Pointing("big", "gitdir: " + new string('x', 100_000));
        world.Pointing("garbage", "this is not a pointer\n");

        Classify(world, "big").Kind.Should().Be(FolderKind.Unreadable, "a file past the cap is not read, and not guessed at");
        var garbage = Classify(world, "garbage");
        garbage.Kind.Should().Be(FolderKind.Unreadable);
        garbage.Why.Should().Contain("gitdir");
    }

    [Fact]
    [Additional]
    public void A_git_folder_is_a_main_clone_and_never_a_candidate()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WorktreeWorld.WindowsOnly);
        using var world = new WorktreeWorld("kinds-main");
        world.Main("main");

        var facts = Classify(world, "main");

        facts.Kind.Should().Be(FolderKind.MainClone);
        facts.AdminFolder.Should().BeEmpty();
    }

    [Fact]
    [Critical]
    public void A_folder_that_is_a_link_is_a_link_and_nothing_inside_it_is_read()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WorktreeWorld.WindowsOnly);
        using var world = new WorktreeWorld("kinds-link");
        world.Main("main");
        var real = world.Worktree("real-wt");
        Assert.SkipUnless(DirectoryLinks.TryCreate(Path.Combine(world.Work, "lnk"), real), "no junction could be made here");

        var facts = Classify(world, "lnk");

        facts.Kind.Should().Be(FolderKind.Link);
        facts.AdminFolder.Should().BeEmpty();
    }
}

/// <summary>Where the product's <c>Worktrees</c> source lives, stamped by the build.</summary>
internal static class WorktreeSources
{
    public static string Directory
    {
        get
        {
            var root = typeof(WorktreeSources).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "WslCare.SourceRoot").Value!;
            return Path.Combine(root, "WslCare.Core", "Worktrees");
        }
    }
}
