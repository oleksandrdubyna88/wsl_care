using System.Security.Cryptography;

using FluentAssertions;

using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Worktrees;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Worktrees;

/// <summary>
/// E19.S4 against the REAL <c>git.exe</c> (PLAN_disk_hygiene_windows_E19.md §3 decision 6): every test builds its own throw-away
/// <c>testsToDelete-…</c> repository, asks only read-only questions of it through the PRODUCT runner (the product policy, the real
/// <see cref="GitExecutable"/> with its real access-control checks), and removes it. Nothing here touches a real repository. The tests
/// whose claim is "X cannot leak in" each carry a CONTROL — the same situation without the protection, shown to leak — so a green run
/// proves the protection and not a quiet machine.
/// </summary>
public sealed class GitQuestionsRealGitTests
{
    private static readonly GitLimits Limits = new(TimeSpan.FromSeconds(60), 64, 7000);

    private static GitQuestions Product(Func<string, string>? parent = null) =>
        new(new ProcessCommandRunner(CommandPolicy.Product), Limits, parent ?? (name => GitEnvironment.ThisProcess(name)), Directory.Exists);

    private static GitQuestion Repository(ThrowAwayFolder repo, string root, params string[] names) => new(repo.Path, names, root, new GitFolder.Repository(repo.Path));

    private static GitVerdict Of(IReadOnlyList<GitAnswer> answers, string name) => answers.Single(a => a.Name == name).Verdict;

    private static void NeedGit() => Assert.SkipUnless(RealGit.Available, "this machine has no Git for Windows under Program Files (the real-git legs run on Windows)");

    [Fact]
    [Additional]
    public async Task A_tracked_file_under_a_differently_cased_index_spelling_retains_the_candidate()
    {
        NeedGit();
        // Windows folders are case-insensitive: the index can say Bin/x while the disk says bin. Git's ignore matcher honours core.ignorecase and
        // says "ignored", but its pathspec matcher does not — a literal ls-files for "bin" finds nothing, and a tracked file would be counted reclaimable.
        using var repo = new ThrowAwayGitRepo("git-icase");
        repo.Write(".gitignore", "bin/\nobj/\n");
        repo.Write("Bin/x", "x");
        repo.Write("src/Obj/y", "x");
        repo.Write("clean/bin/z", "x");
        repo.Track("Bin/x", force: true);
        repo.Track("src/Obj/y", force: true);
        Directory.Move(repo.Under("Bin"), repo.Under("bin-moving"));
        Directory.Move(repo.Under("bin-moving"), repo.Under("bin"));
        Directory.Move(repo.Under("src/Obj"), repo.Under("src/obj-moving"));
        Directory.Move(repo.Under("src/obj-moving"), repo.Under("src/obj"));

        // The control: git's own answers for the on-disk spelling are the hole — ignored, and no tracked file found by a literal pathspec.
        RealGit.Run(repo.Path, ["check-ignore", "-v", "-n", "--", "bin"]).Stdout.Should().Contain(".gitignore:1:bin/", "the ignore matcher honours core.ignorecase");
        RealGit.Run(repo.Path, ["--literal-pathspecs", "ls-files", "--cached", "--", "bin"]).Stdout.Trim().Should().BeEmpty("the control must show the literal pathspec missing the file, or this test proves nothing");

        var answers = await Product().AskAsync(Repository(repo, repo.Parent, "bin", "src/obj", "clean/bin"), CancellationToken.None);

        Of(answers, "bin").Should().Be(new GitVerdict.Retained(GitReasons.Tracked), "the index holds Bin/x");
        Of(answers, "src/obj").Should().Be(new GitVerdict.Retained(GitReasons.Tracked), "the index holds src/Obj/y");
        Of(answers, "clean/bin").Should().Be(new GitVerdict.Confirmed(TrackedFilesChecked: true), "nothing tracked: the case-insensitive match does not widen into other folders");
    }

    [Fact]
    [Additional]
    public async Task A_user_excludes_file_does_not_change_the_answer()
    {
        NeedGit();
        using var home = new ThrowAwayFolder("git-home");
        var excludes = home.Write("excludes", "docs/bin/\n");
        home.Write(".gitconfig", $"[core]\n\texcludesFile = {excludes.Replace('\\', '/')}\n");
        home.Write(".config/git/ignore", "xdg/bin/\n");
        using var repo = new ThrowAwayGitRepo("git-leak");
        repo.Write(".gitignore", "/bin/\n");
        repo.Write("bin/a.dll", "x");
        repo.Write("docs/bin/x.txt", "x");
        repo.Write("xdg/bin/y.txt", "x");
        var leakyParent = new Dictionary<string, string>
        {
            ["HOME"] = home.Path,
            ["USERPROFILE"] = home.Path,
            ["XDG_CONFIG_HOME"] = home.Under(".config"),
            ["SystemRoot"] = Environment.GetEnvironmentVariable("SystemRoot") ?? string.Empty,
            ["WINDIR"] = Environment.GetEnvironmentVariable("WINDIR") ?? string.Empty,
            ["TEMP"] = Environment.GetEnvironmentVariable("TEMP") ?? string.Empty,
            ["TMP"] = Environment.GetEnvironmentVariable("TMP") ?? string.Empty,
        };

        // The control: with that home in its environment, git DOES answer with the user's rules as if they were the repository's.
        var leak = RealGit.Run(repo.Path, ["check-ignore", "-v", "-n", "--", "docs/bin", "xdg/bin"], new Dictionary<string, string> { ["HOME"] = home.Path, ["USERPROFILE"] = home.Path, ["XDG_CONFIG_HOME"] = home.Under(".config") });
        leak.Stdout.Should().Contain("excludes").And.Contain("docs/bin", "the control must show the leak, or this test proves nothing");

        var answers = await Product(name => leakyParent.GetValueOrDefault(name, string.Empty)).AskAsync(Repository(repo, repo.Parent, "bin", "docs/bin", "xdg/bin"), CancellationToken.None);

        Of(answers, "bin").Should().Be(new GitVerdict.Confirmed(TrackedFilesChecked: true));
        Of(answers, "docs/bin").Should().Be(new GitVerdict.Retained(GitReasons.NotIgnored), "the user's core.excludesFile is not the repository's rule");
        Of(answers, "xdg/bin").Should().Be(new GitVerdict.Retained(GitReasons.NotIgnored), "nor is the user's XDG ignore file");
    }

    [Fact]
    [Critical]
    public async Task The_scan_never_changes_the_index_time()
    {
        NeedGit();
        // M2 (2026-10-15): a `git status --ignored` sweep over 321 worktrees made 9 of them look active for days because git refreshed their
        // index. The idle signal the scan reads must survive the scan's own questions.
        using var repo = new ThrowAwayGitRepo("git-index");
        repo.Write(".gitignore", "bin/\n");
        repo.Write("bin/a.dll", "x");
        repo.Write("src/a.cs", "x");
        repo.Track("src/a.cs");
        var past = DateTime.UtcNow.AddDays(-3);
        File.SetLastWriteTimeUtc(repo.IndexFile, past);
        File.SetLastWriteTimeUtc(repo.Under("src/a.cs"), DateTime.UtcNow); // the stat data in the index is now stale: a refresh WOULD rewrite it
        var before = (File.GetLastWriteTimeUtc(repo.IndexFile), Hash(repo.IndexFile));

        var answers = await Product().AskAsync(Repository(repo, repo.Parent, "bin", "src"), CancellationToken.None);

        answers.Should().NotBeEmpty();
        (File.GetLastWriteTimeUtc(repo.IndexFile), Hash(repo.IndexFile)).Should().Be(before, "the three questions are read-only to the index");

        // The control: a plain `git status` refreshes the stale entry and rewrites the index, so the setup above really is one a careless
        // question would have disturbed.
        RealGit.Run(repo.Path, ["status", "--short"]);
        File.GetLastWriteTimeUtc(repo.IndexFile).Should().NotBe(before.Item1, "the control must show git touching the index, or this test proves nothing");
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}
