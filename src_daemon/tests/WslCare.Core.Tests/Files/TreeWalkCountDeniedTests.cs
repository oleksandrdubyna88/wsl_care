using FluentAssertions;

using WslCare.Core.Files;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Files;

/// <summary>
/// E19.S3 (PLAN_disk_hygiene_windows.md §3.3 "The walk"): the walk that COUNTS what it could not open — a skipped, unreadable subtree
/// would hide a fresh write and let a worktree read idle — while every existing caller keeps ignoring it; and the three small things the
/// worktree scan asks of a walk: a folder it must not enter, names it must report, the newest write it saw.
/// </summary>
public sealed class TreeWalkCountDeniedTests : IDisposable
{
    private static readonly TreeLimits Limits = new(1_000_000, TimeSpan.FromMinutes(1));

    private readonly ToDeleteRoot _root = new("walk-denied");

    private readonly PhysicalFileSystem _files;

    public TreeWalkCountDeniedTests()
    {
        _files = new PhysicalFileSystem(Core.Hosting.HostPaths.ForThisMachine(_root.Path)) { OwnersAreThisProcess = true };
    }

    public void Dispose() => _root.Dispose();

    private TreeMeasure.Measured Walk(string path, TreeRules rules) =>
        _files.WalkTree(path, Limits, rules, CancellationToken.None).Should().BeOfType<TreeMeasure.Measured>().Subject;

    private string DeniedTree()
    {
        _root.File("tree/open/a.txt", new string('a', 10));
        _root.File("tree/closed/hidden.txt", new string('h', 20));
        return _root.Under("tree");
    }

    [Fact]
    [Critical]
    public async Task A_denied_subfolder_is_counted_when_asked()
    {
        var tree = DeniedTree();
        await using var denial = await AccessDenial.TryDenyAsync(_root.Under("tree/closed"));
        Assert.SkipWhen(denial is null, "this account cannot be denied a folder here (root or elevated)");

        var measured = Walk(tree, TreeRules.All with { CountDenied = true });

        measured.Denied.Should().BeGreaterThan(0, "the closed folder could not be opened");
        measured.Files.Should().Be(1);
        measured.Bytes.Should().Be(10);
    }

    [Fact]
    [Additional]
    public void The_newest_write_is_over_files_and_folders()
    {
        _root.File("t/d/f.txt", "x");
        var when = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(_root.Under("t/d/f.txt"), when);
        Directory.SetLastWriteTimeUtc(_root.Under("t/d"), when.AddDays(5));
        Directory.SetLastWriteTimeUtc(_root.Under("t"), when.AddDays(30));

        var measured = Walk(_root.Under("t"), TreeRules.All with { TrackNewest = true });

        measured.NewestWriteUtc.Should().Be(new DateTimeOffset(when.AddDays(5)), "the root's own time is the caller's; entries below it are the walk's");
    }

    [Fact]
    [Critical]
    public void Reported_names_are_found_whether_a_file_or_a_folder_and_even_when_never_entered()
    {
        _root.File("t/a/.git", "gitdir: x");
        _root.File("t/b/.GIT/HEAD", "ref");
        _root.File("t/c/readme.md", "x");
        var git = new HashSet<string>([".git"], StringComparer.OrdinalIgnoreCase);

        var measured = Walk(_root.Under("t"), TreeRules.All with { ReportNames = git, ReportNamesMax = 10, NeverEnter = git });

        measured.Found.Should().BeEquivalentTo([_root.Under("t/a/.git"), _root.Under("t/b/.GIT")]);
        measured.Files.Should().Be(2, "the folder named .git is not entered: its HEAD is not counted");
    }

    /// <summary>E19.S3 Fable review, condition 2: the counting walk counted only the files it yielded, so a tree of many EMPTY folders ignored the entry
    /// budget, the deadline and the token. Every folder it recurses into counts, and the token is asked.</summary>
    [Fact]
    [Additional]
    public void A_tree_of_many_empty_folders_still_stops_at_the_budget()
    {
        for (var i = 0; i < 300; i++)
        {
            Directory.CreateDirectory(_root.Under($"empty/d{i}"));
        }

        var stopped = _files.WalkTree(_root.Under("empty"), new TreeLimits(50, TimeSpan.FromMinutes(1)), TreeRules.All with { CountDenied = true }, CancellationToken.None)
            .Should().BeOfType<TreeMeasure.Measured>().Subject;

        stopped.Complete.Should().BeFalse("300 folders are past a budget of 50 entries, whether or not they hold a file");
        stopped.Note.Should().Contain("50 entries");
    }
}
