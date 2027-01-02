using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Worktrees;

namespace WslCare.Core.Processes;

/// <summary>git inside the distribution: its three read-only questions about a working tree, and the one program they are asked with. That is
/// <c>/usr/bin/git</c>, and only when nobody but root can change it: a <c>PATH</c> entry is anybody's to write.</summary>
public static class LinuxGitProgram
{
    /// <summary>The bare name that the command policy judges.</summary>
    public const string Executable = "git";

    private const string Program = "/usr/bin/git";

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
    public static ResolvedExecutable Resolve()
    {
        if (!OperatingSystem.IsLinux())
        {
            return new ResolvedExecutable.NotFound("git is started as a Linux program only inside the distribution");
        }

        var chain = RootOwnedPaths.ChainProblem(RootOwnedPaths.Above(Program), "above git", RegularFiles.StatNoFollow);
        var problem = chain.Length > 0 ? chain : RegularFiles.StatNoFollow(Program) switch
        {
            Reading<FileStatus>.Available { Value: var file } => file.IsRegular && file.OwnerUid == 0 && (file.Permissions & RootOwnedPaths.GroupOrOtherWrite) == 0 ? string.Empty : $"{Program} is not a file that only root can change",
            var reading => reading.ReasonOrEmpty,
        };
        return problem.Length == 0 ? new ResolvedExecutable.Found(Program) : new ResolvedExecutable.NotFound($"git is not started: {problem} (it is never looked up on PATH)");
    }
}
