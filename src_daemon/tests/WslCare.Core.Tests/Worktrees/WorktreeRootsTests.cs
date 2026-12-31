using FluentAssertions;

using WslCare.Core.Files;
using WslCare.Core.Collectors;
using WslCare.Core.Hosting;
using WslCare.Core.Worktrees;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Worktrees;

/// <summary>
/// E19.S3 (PLAN_disk_hygiene_windows.md §3.3, E19 stories §3 decision 3): the rules a worktree root must pass — absolute, on a local
/// FIXED drive, a folder that exists, not a drive root, no link on the way, not the profile or an ancestor of it, not in or around an
/// agent's folder or Claude's temporary folder, not nested in or over another root, at most <c>worktrees.maxRoots</c>. Judged over a
/// Windows layout on every operating system (the disk is a table), plus the Windows legs over the real disk.
/// </summary>
public sealed class WorktreeRootsTests
{
    private const string Sandbox = @"D:\sandbox";

    private static readonly WindowsHostPaths Paths = new(WindowsEnvironment.Sandboxed(Sandbox));

    private static readonly PathRules Rules = PathRules.Windows;

    private static IReadOnlyList<RootVerdict> Judge(RootsDisk disk, int maxRoots, params string[] given) =>
        WorktreeRoots.Judge(Paths, disk, letter => disk.DriveOf(letter), maxRoots, given);

    private static RootVerdict JudgeOne(RootsDisk disk, string given) => Judge(disk, 8, given).Single();

    private static RootsDisk Disk(params string[] folders) => new(Paths, folders);

    [Fact]
    [Additional]
    public void A_root_holding_an_agent_folder_or_inside_one_or_around_claudes_temp_is_refused()
    {
        var agent = Paths.AgentRoots.First();
        var claudeTemp = Paths.ClaudeTempRoots.Single();
        var insideAgent = Rules.Join(agent, "sessions");
        var aroundClaudeTemp = Rules.Parent(claudeTemp);
        var insideClaudeTemp = Rules.Join(claudeTemp, "work");
        var disk = Disk(agent, insideAgent, claudeTemp, aroundClaudeTemp, insideClaudeTemp);

        JudgeOne(disk, agent).Rule.Should().Be(RootRule.Protected);
        JudgeOne(disk, insideAgent).Rule.Should().Be(RootRule.Protected, "inside an agent's folder");
        JudgeOne(disk, claudeTemp).Rule.Should().Be(RootRule.Protected);
        JudgeOne(disk, insideClaudeTemp).Rule.Should().Be(RootRule.Protected, "inside Claude's temp folder, which is never cleaned");
        JudgeOne(disk, aroundClaudeTemp).Rule.Should().Be(RootRule.Protected, "a root that HOLDS Claude's temp folder would take it along");
    }

    /// <summary>A table standing in for the disk: the folders and files that exist, the links among them and the drives' kinds.</summary>
    private sealed class RootsDisk : DelegatingFileSystem
    {
        public RootsDisk(WindowsHostPaths paths, IEnumerable<string> folders)
            : base(new PhysicalFileSystem(paths))
        {
            Folders = [.. folders.Select(Rules.Normalize)];
        }

        public HashSet<string> Folders { get; }

        public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> Links { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<char, DriveType> Drives { get; } = new();

        public DriveType DriveOf(char letter) => Drives.GetValueOrDefault(char.ToUpperInvariant(letter), DriveType.Fixed);

        public override bool DirectoryExists(string path) => Folders.Contains(Rules.Normalize(path), StringComparer.OrdinalIgnoreCase);

        public override bool FileExists(string path) => Files.Contains(Rules.Normalize(path));

        /// <summary>The table spells every folder as it is written: no 8.3 names here (the real-disk legs cover those).</summary>
        public override Reading<string> FolderFinalPath(string path) =>
            FinalPathUnreadable ? Reading.Missing<string>("the test's file system cannot read a folder's real name") : Reading.Of(Rules.Normalize(path));

        /// <summary>The disk answers no real name (the interface's own default since the code round).</summary>
        public bool FinalPathUnreadable { get; set; }

        public override RealPathResult ResolvePath(string path) =>
            new RealPathResult.Resolved(Links.TryGetValue(Rules.Normalize(path), out var target) ? target : Rules.Normalize(path));
    }
}
