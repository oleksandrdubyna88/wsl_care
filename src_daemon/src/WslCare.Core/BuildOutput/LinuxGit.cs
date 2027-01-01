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
/// system answers for the repository. The program is the one of <see cref="LinuxGitProgram"/>.
/// </summary>
public static class LinuxGit
{
    private const string IgnoreFile = ".gitignore";

    /// <summary>The answer about the working tree <paramref name="tree"/> for the folders <paramref name="names"/>, each relative to it.</summary>
    public static TreeAnswer Ask(ICommandRunner runner, GitLimits limits, string tree, IReadOnlyList<string> names, CancellationToken cancellationToken)
    {
        GitReply Run(CommandTemplate template, IReadOnlyList<string> values, params int[] exits) => template.Bind(values) is TemplateBinding.Bound { Arguments: var arguments }
            ? GitReply.Of(runner.RunAsync(Request(template, arguments, limits, tree), cancellationToken).GetAwaiter().GetResult(), limits.Timeout).Expect(exits)
            : new GitReply.Failed("a name cannot be asked about");

        if (Run(LinuxGitProgram.TopLevel, [], 0) is not GitReply.Done top || top.Stdout.TrimEnd('\n') != tree || Run(LinuxGitProgram.Tracked, [], 0) is not GitReply.Done files)
        {
            return TreeAnswer.None(KeepReasons.NoGit);
        }

        var ignored = names.Where(new SlotKind.RelativeName().Accepts).Chunk(limits.NamesPerCall).Select(call => Run(LinuxGitProgram.Ignored, call, 0, 1)).ToList();
        return new TreeAnswer(
            GitReplies.TrackedPaths(files.Stdout),
            ignored.OfType<GitReply.Done>().SelectMany(d => IgnoredNames(d.Stdout)).ToHashSet(StringComparer.Ordinal),
            ignored.Any(r => r is GitReply.Failed) ? KeepReasons.NoGit : string.Empty);
    }

    private static CommandRequest Request(CommandTemplate template, IReadOnlyList<string> arguments, GitLimits limits, string tree) =>
        new([LinuxGitProgram.Executable, .. arguments], limits.Timeout, tree)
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
    private static IEnumerable<string> IgnoredNames(string stdout)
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
