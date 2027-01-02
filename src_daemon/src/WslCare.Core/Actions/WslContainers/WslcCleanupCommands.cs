using WslCare.Core.Config;
using WslCare.Core.Processes.Policy;
using WslCare.Core.WslContainers;

namespace WslCare.Core.Actions.WslContainers;

/// <summary>What A25, A26 and A27 run besides the shared questions (<see cref="WslcCommands.Look"/>). One removal names one container or one
/// image by its id, unforced and without what hangs on it; files go by <see cref="VolumeFileRemoval"/> alone.</summary>
public static class WslcCleanupCommands
{
    private static readonly SlotKind Id = new SlotKind.Hex(64);

    /// <summary>A question without the name of a session: wslc makes the default session for it when there is none. Asked only when a start of
    /// the virtual machine is allowed.</summary>
    public static CommandTemplate OpenDefault { get; } =
        new("wslc-open-default", CommandScope.Machine, WslcArgv.Program, [L("container"), L("list")], ConfigKeys.WslContainers.QuestionTimeoutSeconds, ConfigKeys.WslContainers.OutputCapBytes);

    public static CommandTemplate ContainerRemove { get; } = Removal("wslc-container-remove", L("container"), L("remove"), new ArgPart.Slot("id", Id));

    public static CommandTemplate ImageRemove { get; } = Removal("wslc-image-remove", L("image"), L("remove"), L("--no-prune"), new ArgPart.Slot("id", new SlotKind.Prefixed("sha256:", Id)));

    /// <summary>The large files of one volume, every file and folder with a name that tells of a database, a repository or a store, and every
    /// symbolic link with its target, in one walk.</summary>
    public static CommandTemplate FileList { get; } = new(
        "wslc-volume-files",
        CommandScope.Machine,
        WslcArgv.Program,
        WslcArgv.Inside(
        [
            L(VolumeFileRemoval.Find), new ArgPart.Slot("folder", new SlotKind.VolumeFolder()), L("-xdev"), L("-type"), L("f"), L("("),
            L("-size"), new ArgPart.Slot("size", new SlotKind.Prefixed("+", new SlotKind.Number(ConfigKeys.WslContainers.SmallestFileBytes - 1, long.MaxValue, "c"))),
            .. WslcDatabases.Names.SelectMany(n => new[] { L("-o"), L("-iname"), L(n) }),
            L("-o"), L("-name"), L(WslcDatabases.Head),
            L(")"), L("-printf"), L("f|%i|%n|%s|%A@|%T@|%C@|%P\\0"),
            L("-o"), L("-type"), L("l"), L("-printf"), L("l|%P\\0%l\\0"),
            L("-o"), L("-type"), L("d"), L("("), .. WslcDatabases.Folders.SelectMany((n, i) => i == 0 ? new[] { L("-name"), L(n) } : [L("-o"), L("-name"), L(n)]), L(")"), L("-printf"), L("d|%P\\0"),
        ]),
        new CommandLimits.InsideASession(ConfigKeys.WslContainers.ListTimeoutSeconds, ConfigKeys.WslContainers.OutputCapBytes));

    public static CommandTemplate FileRemove { get; } = new(
        "wslc-volume-file-remove",
        CommandScope.Machine,
        WslcArgv.Program,
        WslcArgv.Inside([L(VolumeFileRemoval.Find), .. VolumeFileRemoval.Parts]),
        new CommandLimits.InsideASession(ConfigKeys.WslContainers.RemoveTimeoutSeconds, ConfigKeys.WslContainers.OutputCapBytes));

    private static CommandTemplate Removal(string name, params ArgPart[] parts) => new(
        name, CommandScope.Machine, WslcArgv.Program, [L("--session"), new ArgPart.Slot("session", new SlotKind.WslcSession()), .. parts], ConfigKeys.WslContainers.RemoveTimeoutSeconds, ConfigKeys.WslContainers.OutputCapBytes);

    private static ArgPart L(string text) => new ArgPart.Literal(text);
}
