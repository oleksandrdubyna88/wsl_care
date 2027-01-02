using WslCare.Core.Config;
using WslCare.Core.Worktrees;

namespace WslCare.Core.BuildOutput;

/// <summary>The numbers A24 judges by, from the configuration in force.</summary>
public sealed record BuildOutputSettings(
    TimeSpan OlderThan, TimeSpan Skew, TimeSpan ScanTime, int ScanMaxEntries, int ReferenceFileMaxBytes, TimeSpan ProcessScan, IReadOnlyList<string> ProjectExtensions, GitLimits Git)
{
    public static BuildOutputSettings From(EffectiveConfig config) => new(
        TimeSpan.FromDays(config.Int(ConfigKeys.BuildOutput.OlderThanDays)),
        TimeSpan.FromMinutes(config.Int(ConfigKeys.Worktrees.ArtifactSkewMinutes)),
        TimeSpan.FromSeconds(config.Int(ConfigKeys.BuildOutput.ScanMaxSeconds)),
        config.Int(ConfigKeys.BuildOutput.ScanMaxEntries),
        config.Int(ConfigKeys.BuildOutput.ReferenceFileMaxBytes),
        TimeSpan.FromMilliseconds(config.Int(ConfigKeys.Processes.FdScanMilliseconds)),
        config.TextList(ConfigKeys.Worktrees.ProjectFileExtensions),
        GitLimits.From(config));
}

/// <summary>Why a project's build output stays: a CLOSED set, so that root can check a child's answer and a person can count them.</summary>
public static class KeepReasons
{
    public const string Young = "younger than the age limit";
    public const string Tracked = "git tracks a file in it";
    public const string NotIgnored = "no .gitignore of the repository covers it";
    public const string NoGit = "git gave no answer about it";
    public const string NeverFile = "holds a database, a key or an .env file";
    public const string Publish = "holds a publish folder, which a build does not write again";
    public const string DirectFile = "holds a file directly in bin";
    public const string NestedGit = "holds a git repository";
    public const string Unproven = "holds a file that nothing proves a build writes again";
    public const string NoRecord = "the SDK's record of the build is missing";
    public const string Unreadable = "holds a link or something that could not be read";
    public const string InUse = "a process uses it";
    public const string Named = "a start-up file or a link names it";
    public const string ProcessesUnknown = "the processes could not be looked through";
    public const string ReferencesUnknown = "a start-up file could not be read";

    public static IReadOnlyList<string> All { get; } =
        [Young, Tracked, NotIgnored, NoGit, NeverFile, Publish, DirectFile, NestedGit, Unproven, NoRecord, Unreadable, InUse, Named, ProcessesUnknown, ReferencesUnknown];
}
