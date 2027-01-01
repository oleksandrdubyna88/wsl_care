using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Worktrees;

namespace WslCare.Core.BuildOutput;

/// <summary>What git said about one working tree: the files it tracks, and the asked folders that a <c>.gitignore</c> of it covers.</summary>
/// <param name="Problem">Why there is no answer; empty when there is one.</param>
public sealed record TreeAnswer(IReadOnlyList<string> Tracked, IReadOnlySet<string> Ignored, string Problem)
{
    public static TreeAnswer None(string problem) => new([], new HashSet<string>(StringComparer.Ordinal), problem);
}

/// <summary>
/// git's three read-only questions about a working tree inside the distribution (A24, #241). The tree is the working directory and no
/// path of it travels on the command line but relative names; the environment is clean, without a home, so no rule of the user or the
/// system answers for the repository. The program is <c>/usr/bin/git</c> only, and only when nobody but root can change it: a
/// <c>PATH</c> entry is anybody's to write.
/// </summary>
public static class LinuxGit
{
    /// <summary>The bare name that the command policy judges.</summary>
    public const string Executable = "git";

    private const string Program = "/usr/bin/git";
    private const string IgnoreFile = ".gitignore";

    public static readonly CommandTemplate TopLevel = Template("git-tree-top", ConfigKeys.Commands.OutputCapBytes, Words("rev-parse", "--show-toplevel"));

    public static readonly CommandTemplate Tracked = Template("git-tree-files", ConfigKeys.Docker.LargeOutputCapBytes, Words("ls-files", "-z", "--cached"));

    public static readonly CommandTemplate Ignored = Template(
        "git-tree-ignored",
        ConfigKeys.Commands.OutputCapBytes,
        [.. Words("check-ignore", "-v", "-n", "--"), new ArgPart.Repeat("name", new SlotKind.RelativeName(), 1, ConfigKeys.Worktrees.GitNamesPerCall.Max)]);

    public static IReadOnlyList<CommandTemplate> All { get; } = [TopLevel, Tracked, Ignored];

    private static IEnumerable<ArgPart> Words(params string[] words) => words.Select(w => new ArgPart.Literal(w));

    private static CommandTemplate Template(string name, ConfigKey.IntKey cap, IEnumerable<ArgPart> parts) =>
        new(name, CommandScope.Machine, Executable, [.. Words([.. GitCommands.Options]), .. parts], ConfigKeys.Worktrees.GitTimeoutSeconds, cap);

    /// <summary>The program to start, or why it is not started.</summary>
    public static ResolvedExecutable Resolve() =>
        OperatingSystem.IsLinux() ? Resolve(Program, RegularFiles.StatNoFollow) : new ResolvedExecutable.NotFound("git is started as a Linux program only inside the distribution");

    internal static ResolvedExecutable Resolve(string program, Func<string, Reading<FileStatus>> stat)
    {
        var chain = RootOwnedPaths.ChainProblem(RootOwnedPaths.Above(program), "above git", stat);
        var problem = chain.Length > 0 ? chain : stat(program) switch
        {
            Reading<FileStatus>.Available { Value: var file } => file.IsRegular && file.OwnerUid == 0 && (file.Permissions & RootOwnedPaths.GroupOrOtherWrite) == 0 ? string.Empty : $"{program} is not a file that only root can change",
            var reading => reading.ReasonOrEmpty,
        };
        return problem.Length == 0 ? new ResolvedExecutable.Found(program) : new ResolvedExecutable.NotFound($"git is not started: {problem} (it is never looked up on PATH)");
    }

    /// <summary>The answer about the working tree <paramref name="tree"/> for the folders <paramref name="names"/>, each relative to it.</summary>
    public static TreeAnswer Ask(ICommandRunner runner, GitLimits limits, string tree, IReadOnlyList<string> names, CancellationToken cancellationToken)
    {
        GitReply Run(CommandTemplate template, IReadOnlyList<string> values, params int[] exits) => template.Bind(values) is TemplateBinding.Bound { Arguments: var arguments }
            ? GitReply.Of(runner.RunAsync(Request(template, arguments, limits, tree), cancellationToken).GetAwaiter().GetResult(), limits.Timeout).Expect(exits)
            : new GitReply.Failed("a name cannot be asked about");

        if (Run(TopLevel, [], 0) is not GitReply.Done top || top.Stdout.TrimEnd('\n') != tree || Run(Tracked, [], 0) is not GitReply.Done files)
        {
            return TreeAnswer.None(KeepReasons.NoGit);
        }

        var ignored = names.Where(new SlotKind.RelativeName().Accepts).Chunk(limits.NamesPerCall).Select(call => Run(Ignored, call, 0, 1)).ToList();
        return new TreeAnswer(
            GitReplies.TrackedPaths(files.Stdout),
            ignored.OfType<GitReply.Done>().SelectMany(d => IgnoredNames(d.Stdout)).ToHashSet(StringComparer.Ordinal),
            ignored.Any(r => r is GitReply.Failed) ? KeepReasons.NoGit : string.Empty);
    }

    private static CommandRequest Request(CommandTemplate template, IReadOnlyList<string> arguments, GitLimits limits, string tree) =>
        new([Executable, .. arguments], limits.Timeout, tree)
        {
            OutputCapChars = template.OutputCapChars,
            StdinClosed = true,
            Utf8Output = true,
            Environment = new CommandEnvironment.Clean(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["GIT_OPTIONAL_LOCKS"] = "0",
                ["GIT_TERMINAL_PROMPT"] = "0",
                ["GIT_CONFIG_NOSYSTEM"] = "1",
                ["GIT_CONFIG_GLOBAL"] = "/dev/null",
                ["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(tree) ?? "/",
            }),
        };

    /// <summary>The names whose deciding rule is in a <c>.gitignore</c> of the tree. <c>.git/info/exclude</c> is a person's own list on this
    /// machine and may hide the only copy of something, so it does not count; neither does a file outside the tree.</summary>
    internal static IEnumerable<string> IgnoredNames(string stdout)
    {
        foreach (var line in stdout.Split('\n'))
        {
            var (tab, colon) = (line.LastIndexOf('\t'), line.IndexOf(':', StringComparison.Ordinal));
            var source = colon > 0 ? line[..colon] : string.Empty;
            if (tab > colon && IsOfTheTree(source) && GitReplies.IgnoreLines(line).Values.All(v => v == IgnoreLine.Ignored))
            {
                yield return line[(tab + 1)..];
            }
        }
    }

    private static bool IsOfTheTree(string source) =>
        !source.StartsWith('/') && source.Split('/') is var parts && parts[^1] == IgnoreFile && !parts.Contains("..") && !parts.Contains(".git");
}
