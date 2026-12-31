using FluentAssertions;

using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Worktrees;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Worktrees;

/// <summary>
/// E19.S4: git's three read-only questions, answered by a scripted <c>git.exe</c> that prints what the real one printed in the probe of
/// 2026-10-15 (git 2.55.0.windows.3). Every request goes through the PRODUCT policy, so a command the policy would refuse shows up here as
/// a retained candidate; the real <c>git.exe</c> runs in <c>GitQuestionsRealGitTests</c>.
/// </summary>
public sealed class GitQuestionsTests
{
    private const string Root = @"D:\rsd\_wt";
    private const string Folder = @"D:\rsd\_wt\app";
    private static readonly GitLimits Limits = new(TimeSpan.FromSeconds(30), 64, 7000);

    /// <summary>A scripted repository: what is ignored, what is tracked, and how git answers each of the three commands.</summary>
    private sealed class FakeRepository
    {
        public string TopLevel { get; init; } = "D:/rsd/_wt/app";

        public HashSet<string> Ignored { get; init; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> Negated { get; init; } = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<string> Tracked { get; init; } = [];

        public CommandOutcome? RevParse { get; init; }

        public CommandOutcome? LsFiles { get; init; }

        public CommandOutcome? CheckIgnore { get; init; }

        public RecordingCommandRunner Runner() => new RecordingCommandRunner { Policy = CommandPolicy.Product }
            .ScriptEffect(argv => argv.Contains("rev-parse"), _ => RevParse ?? RecordingCommandRunner.Exited(0, TopLevel + "\n"))
            .ScriptEffect(argv => argv.Contains("ls-files"), request => LsFiles ?? RecordingCommandRunner.Exited(0, TrackedUnder(Names(request.Argv))))
            .ScriptEffect(argv => argv.Contains("check-ignore"), request => CheckIgnore ?? Decide(Names(request.Argv)));

        private static IReadOnlyList<string> Names(IReadOnlyList<string> argv) => [.. argv.SkipWhile(a => a != "--").Skip(1)];

        /// <summary>What <c>ls-files --cached -- &lt;pathspecs&gt;</c> prints: the tracked paths a pathspec names or lies inside, or — a gitlink — lies above. The
        /// pathspec magic is stripped and the match ignores case, as the real <c>:(literal,icase)</c> does.</summary>
        private string TrackedUnder(IReadOnlyList<string> names) =>
            string.Concat(Tracked.Where(t => names.Select(n => n.Replace(":(literal,icase)", string.Empty, StringComparison.Ordinal).TrimEnd('/')).Any(n =>
                t.StartsWith(n + "/", StringComparison.OrdinalIgnoreCase) || n.StartsWith(t + "/", StringComparison.OrdinalIgnoreCase))).Select(t => t + "\0"));

        private CommandOutcome Decide(IReadOnlyList<string> names)
        {
            var lines = names.Select(n => Negated.Contains(n) ? $".gitignore:2:!{n}\t{n}" : Ignored.Contains(n) ? $".gitignore:1:{n}\t{n}" : $"::\t{n}");
            return RecordingCommandRunner.Exited(names.Any(Ignored.Contains) ? 0 : 1, string.Join('\n', lines) + "\n");
        }
    }

    private static GitQuestions Asker(RecordingCommandRunner runner, GitLimits? limits = null, Func<string, string>? parent = null, Func<string, bool>? exists = null) =>
        new(runner, limits ?? Limits, parent ?? (_ => string.Empty), exists ?? (_ => true));

    private static GitQuestion Repo(params string[] names) => new(Folder, names, Root, new GitFolder.Repository(Folder));

    private static GitVerdict Of(IReadOnlyList<GitAnswer> answers, string name) => answers.Single(a => a.Name == name).Verdict;

    private static GitVerdict.Retained Retained(string reason) => new(reason);

    private static GitVerdict.Confirmed Confirmed => new(TrackedFilesChecked: true);

    [Fact]
    [Additional]
    public async Task A_batch_is_judged_per_path_not_by_the_exit_code()
    {
        var repository = new FakeRepository { Ignored = { "a/bin", "c/bin" } };

        var answers = await Asker(repository.Runner()).AskAsync(Repo("a/bin", "b/bin", "c/bin"), CancellationToken.None);

        Of(answers, "a/bin").Should().Be(Confirmed);
        Of(answers, "b/bin").Should().Be(Retained(GitReasons.NotIgnored), "exit 0 means 'at least one is ignored', not 'this one'");
        Of(answers, "c/bin").Should().Be(Confirmed);
    }

    [Fact]
    [Additional]
    public async Task Git_discovery_that_escapes_the_root_retains_every_candidate()
    {
        var repository = new FakeRepository { TopLevel = "D:/rsd" };
        var runner = repository.Runner();

        var answers = await Asker(runner).AskAsync(Repo("bin", "obj"), CancellationToken.None);

        answers.Should().OnlyContain(a => a.Verdict.Equals(Retained(GitReasons.AnotherRepository)));
        runner.Commands.Should().ContainSingle("only rev-parse ran: nothing is asked of another repository").Which.Should().Contain("rev-parse");
    }

    [Theory]
    [Additional]
    [InlineData(@"D:\rsd\other")]
    [InlineData(@"D:\rsd\_wt\..\other")]
    [InlineData(@"D:\rsd\_wtx\app")]
    [InlineData(@"C:\rsd\_wt\app")]
    [InlineData(@"\\server\share\app")]
    [InlineData(@"app")]
    public async Task A_folder_outside_the_configured_root_is_never_asked_about(string folder)
    {
        var runner = new FakeRepository().Runner();

        var answers = await Asker(runner).AskAsync(new GitQuestion(folder, ["bin"], Root, new GitFolder.Repository(folder)), CancellationToken.None);

        Of(answers, "bin").Should().Be(Retained(GitReasons.OutsideRoot));
        runner.Requests.Should().BeEmpty("no process starts in a folder this code has not placed beneath a root");
    }

    [Fact]
    [Critical]
    public async Task A_refused_ls_files_retains_the_whole_call_and_never_reaches_check_ignore_as_a_confirmation()
    {
        var repository = new FakeRepository { Ignored = { "bin" }, LsFiles = RecordingCommandRunner.Exited(128, stderr: "fatal: bad pathspec\n") };

        var answers = await Asker(repository.Runner()).AskAsync(Repo("bin"), CancellationToken.None);

        Of(answers, "bin").Should().Be(Retained("git refused: fatal: bad pathspec"));
    }

    [Fact]
    [Additional]
    public async Task A_timeout_a_failed_start_and_a_cut_output_each_retain_with_their_own_reason()
    {
        var timedOut = new FakeRepository { CheckIgnore = new CommandOutcome.TimedOut(CapturedText.Empty, CapturedText.Empty, TimeSpan.FromSeconds(30)) };
        var notStarted = new FakeRepository { RevParse = new CommandOutcome.FailedToStart("git.exe is not started: it is never looked up on PATH") };
        var cut = new FakeRepository { LsFiles = new CommandOutcome.Exited(0, new CapturedText("bin/a\0", Truncated: true), CapturedText.Empty, TimeSpan.Zero) };

        Of(await Asker(timedOut.Runner()).AskAsync(Repo("bin"), CancellationToken.None), "bin").Should().Be(Retained("git did not answer within 30 s (worktrees.gitTimeoutSeconds)"));
        Of(await Asker(notStarted.Runner()).AskAsync(Repo("bin"), CancellationToken.None), "bin").Should().Be(Retained("git could not be run: git.exe is not started: it is never looked up on PATH"));
        Of(await Asker(cut.Runner()).AskAsync(Repo("bin"), CancellationToken.None), "bin").Should().Be(Retained(GitReasons.Cut));
    }
}
