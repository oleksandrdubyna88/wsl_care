using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Thresholds;
using WslCare.Core.Worktrees;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Worktrees;

/// <summary>
/// E19.S4 (PLAN_disk_hygiene_windows.md §3.3 "Reclaimable means only what a cleanup would actually be allowed to delete"): the scan runs git's
/// three questions for the candidates that passed every structural check in an eligible folder, and the report counts ONLY what passes every
/// check — as <c>a24</c> (worktrees) and <c>a24Orphans</c> (orphans, ignore-confirmed) — and names the rest by reason. A scripted
/// <c>git.exe</c> answers by the folder it was started in, through the PRODUCT policy; the real one runs in <c>GitQuestionsRealGitTests</c>.
/// </summary>
public sealed class ReclaimableTests
{
    private static readonly GitLimits Limits = new(TimeSpan.FromSeconds(30), 64, 7000);

    /// <summary>What the scripted git says per folder name: the names ignored and the tracked paths; a folder named nowhere is ignored nothing.</summary>
    private sealed class ScriptedGit(IReadOnlyDictionary<string, string[]> ignored, IReadOnlyDictionary<string, string[]> tracked)
    {
        public RecordingCommandRunner Runner { get; } = new RecordingCommandRunner { Policy = CommandPolicy.Product };

        /// <summary>How long every <c>rev-parse</c> takes: a slow git, for the scan's time budget.</summary>
        public TimeSpan Sleep { get; init; }

        public GitQuestions Questions(Func<string, bool>? exists = null)
        {
            Runner.ScriptEffect(argv => argv.Contains("rev-parse"), request =>
            {
                Thread.Sleep(Sleep);
                return RecordingCommandRunner.Exited(0, request.WorkingDirectory.Replace('\\', '/') + "\n");
            });
            Runner.ScriptEffect(argv => argv.Contains("ls-files"), request => RecordingCommandRunner.Exited(0, string.Concat(Of(tracked, request).Select(t => t + "\0"))));
            Runner.ScriptEffect(argv => argv.Contains("check-ignore"), request => Check(request));
            return new GitQuestions(Runner, Limits, _ => string.Empty, exists ?? Directory.Exists);
        }

        private static string[] Of(IReadOnlyDictionary<string, string[]> map, CommandRequest request) =>
            map.GetValueOrDefault(Path.GetFileName(request.WorkingDirectory.TrimEnd('\\')), []);

        private CommandOutcome Check(CommandRequest request)
        {
            var folder = Path.GetFileName(request.WorkingDirectory.TrimEnd('\\'));
            var names = request.Argv.SkipWhile(a => a != "--").Skip(1).ToList();
            var yes = ignored.GetValueOrDefault(folder, []);
            var lines = names.Select(n => yes.Contains(n, StringComparer.OrdinalIgnoreCase) ? $".gitignore:1:{n}\t{n}" : $"::\t{n}");
            return RecordingCommandRunner.Exited(names.Any(n => yes.Contains(n, StringComparer.OrdinalIgnoreCase)) ? 0 : 1, string.Join('\n', lines) + "\n");
        }
    }

    private static WorktreeScanResult Scan(WorktreeWorld world, ScriptedGit? git) =>
        world.Scanner(git: git?.Questions()).Run([world.Work], WorktreeWorld.DefaultSettings(), CancellationToken.None);

    private static IReadOnlyDictionary<string, string[]> Map(params (string Folder, string[] Names)[] entries) => entries.ToDictionary(e => e.Folder, e => e.Names, StringComparer.OrdinalIgnoreCase);

    /// <summary>A world with one candidate of each kind of fate (bin = 1 500 bytes, plus 12 of the project file outside it).</summary>
    private static WorktreeWorld Fates(string purpose)
    {
        var world = new WorktreeWorld(purpose);
        world.Main("main");
        foreach (var name in new[] { "wt-ok", "wt-tracked", "wt-locked", "wt-recent", "wt-notignored", "wt-structural" })
        {
            world.Worktree(name);
            world.BuildOutput(Path.Combine(world.Work, name));
        }

        world.Sandbox.File("work/wt-structural/bin/Debug/net10.0/cache.db", "x");
        world.Sandbox.File("work/main/.git/worktrees/wt-locked/locked", "in use\n");
        world.Pointing("orph", "gitdir: " + WorktreeWorld.Forward(world.AdminOf("orph")) + "\n");
        world.BuildOutput(Path.Combine(world.Work, "orph"));
        world.Pointing("orph-lost", "gitdir: C:/no/where/else/.git/worktrees/orph-lost\n");
        world.BuildOutput(Path.Combine(world.Work, "orph-lost"));
        foreach (var old in new[] { "main", "wt-ok", "wt-tracked", "wt-locked", "wt-notignored", "wt-structural", "orph", "orph-lost" })
        {
            world.Age(Path.Combine(world.Work, old));
        }

        return world;
    }

    private static ScriptedGit TheScript() => new(
        Map(("wt-ok", ["bin"]), ("wt-tracked", ["bin"]), ("wt-locked", ["bin"]), ("wt-recent", ["bin"]), ("wt-structural", ["bin"]), ("orph", ["bin"]), ("orph-lost", ["bin"])),
        Map(("wt-tracked", ["bin/Debug/net10.0/App.dll"])));

    private static long BinBytes => 1000 + 500 + 2;

    [Fact]
    [Critical]
    public void Reclaimable_counts_only_candidates_that_pass_every_check_and_names_the_rest()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WorktreeWorld.WindowsOnly);
        using var world = Fates("reclaim");
        var git = TheScript();

        var report = WorktreeReports.From(Scan(world, git), WorktreeWorld.DefaultSettings());

        var reclaimable = report.Reclaimable;
        reclaimable.Available.Should().BeTrue();
        reclaimable.A24.Should().Be(new Tally(1, BinBytes), "only wt-ok passes everything: idle, unlocked, structurally clean, ignored, nothing tracked");
        reclaimable.A24Orphans.Should().Be(new Tally(1, BinBytes), "orph's repository is still there and its ignore rules confirm it; orph-lost's repository is not");
        reclaimable.Retained!.ToDictionary(r => r.Reason, r => r.Count).Should().BeEquivalentTo(new Dictionary<string, int>
        {
            [WorktreeReports.RecentReason] = 1,
            [WorktreeReports.LockedReason] = 1,
            [GitReasons.Tracked] = 1,
            [GitReasons.NotIgnored] = 1,
            [GitReasons.OrphanNotConfirmed] = 1,
            ["holds a file that is not a build artifact"] = 1,
        });
        var all = report.Roots.Single().BuildOutput.All;
        (reclaimable.ConfirmedBytes + reclaimable.Retained!.Sum(r => r.Bytes)).Should().Be(all.Bytes, "every candidate lands in exactly one place: nothing counted twice, nothing dropped");
        (reclaimable.A24!.Count + reclaimable.A24Orphans!.Count + reclaimable.Retained!.Sum(r => r.Count)).Should().Be(all.Count);
    }

    [Fact]
    [Additional]
    public void A_scan_over_a_real_linked_worktree_confirms_its_ignored_bin_end_to_end()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && RealGit.Available, "the real git.exe of Git for Windows: the Windows legs");
        using var world = new WorktreeWorld("reclaim-real");
        var isolated = new Dictionary<string, string> { ["GIT_CONFIG_GLOBAL"] = "NUL", ["GIT_CONFIG_NOSYSTEM"] = "1" };
        var main = Path.Combine(world.Work, "main");
        var worktree = Path.Combine(world.Work, "wt1");
        RealGit.Run(world.Work, ["init", "-q", "main"], isolated).ExitCode.Should().Be(0);
        // `worktree add --orphan` makes a linked worktree on an unborn branch: no commit, so no identity is needed or set anywhere.
        var added = RealGit.Run(main, ["worktree", "add", "--orphan", "-b", "feature", "../wt1"], isolated);
        added.ExitCode.Should().Be(0, added.Stderr);
        world.Sandbox.File("work/wt1/.gitignore", "bin/\nobj/\n");
        world.Sandbox.File("work/wt1/src/Program.cs", "class P {}\n");
        world.BuildOutput(worktree);
        RealGit.Run(worktree, ["add", "--", ".gitignore", "src/Program.cs", "App.csproj"], isolated).ExitCode.Should().Be(0);
        world.Age(worktree);
        world.Age(world.AdminOf("wt1"));
        var questions = new GitQuestions(new ProcessCommandRunner(CommandPolicy.Product), Limits, name => GitEnvironment.ThisProcess(name), Directory.Exists);

        var result = world.Scanner(git: questions).Run([world.Work], WorktreeWorld.DefaultSettings(), CancellationToken.None);

        var facts = result.Roots.Single().Facts.Single(f => f.Name == "wt1");
        facts.Kind.Should().Be(FolderKind.Worktree, facts.Why);
        var walked = result.Roots.Single().Walked.Single(f => f.Facts.Name == "wt1");
        walked.Idle.Kind.Should().Be(IdleKind.Idle, walked.Idle.Reason);
        var bin = walked.Candidates.Single(c => c.Relative == "bin");
        bin.Retained.Should().BeEmpty();
        bin.Git.Should().Be(new CandidateGit.Confirmed(TrackedFilesChecked: true));
        var report = WorktreeReports.From(result, WorktreeWorld.DefaultSettings());
        report.Reclaimable.A24.Should().Be(new Tally(1, BinBytes), "the ignored, untracked bin of an idle linked worktree is what a cleanup may delete");
    }

    private static ReclaimableReport Confirmed(long a24, long orphans, params RetainedGroup[] kept) =>
        new(true, string.Empty) { A24 = new Tally(a24 > 0 ? 3 : 0, a24), A24Orphans = new Tally(orphans > 0 ? 1 : 0, orphans), Retained = kept };

    private static WorktreeReport ReportWith(ReclaimableReport reclaimable, bool complete = true, DateTimeOffset? at = null) =>
        new(Core.SchemaVersion.Current, at ?? Now.AddHours(-1), 3, complete, [], [], reclaimable);

    private static readonly DateTimeOffset Now = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    private const long Gib = 1L << 30;

    private static Verdict VerdictOf(WorktreeReport report) =>
        WorktreesStatus.From([@"D:\w"], Reading.Of(report), WorktreeWorld.DefaultSettings(), Now).Verdict;

    [Fact]
    [Additional]
    public void A_figure_below_the_limit_is_unknown_not_ok_when_the_scan_did_not_finish_or_git_could_not_be_asked()
    {
        var incomplete = VerdictOf(ReportWith(Confirmed(1 * Gib, 0), complete: false));
        var unasked = VerdictOf(ReportWith(Confirmed(1 * Gib, 0) with { NotAsked = 4 }));
        var warnsAnyway = VerdictOf(ReportWith(Confirmed(30 * Gib, 0), complete: false));

        incomplete.Level.Should().Be(Level.Unknown);
        incomplete.Reason.Should().Contain("lower bound");
        unasked.Level.Should().Be(Level.Unknown);
        unasked.Reason.Should().Contain("4 candidates could not be asked of git");
        warnsAnyway.Level.Should().Be(Level.Warn, "a lower bound already above the limit is still above it");
    }

    [Fact]
    [Additional]
    public void A_stale_scan_is_unknown_even_when_it_confirmed_a_figure_above_the_limit()
    {
        var verdict = VerdictOf(ReportWith(Confirmed(30 * Gib, 0), at: Now.AddDays(-9)));

        verdict.Level.Should().Be(Level.Unknown);
        verdict.Reason.Should().Contain("9 days old");
    }
}
