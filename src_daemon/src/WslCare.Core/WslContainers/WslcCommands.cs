using WslCare.Core.Config;
using WslCare.Core.Processes.Policy;

namespace WslCare.Core.WslContainers;

/// <summary>
/// The questions asked of a session of WSL containers, as templates. All of them read only; each but <see cref="Sessions"/> starts the
/// session's virtual machine when it does not run, so <see cref="Host"/> is asked first.
/// </summary>
public static class WslcCommands
{
    private const string Docker = "docker";

    /// <summary>One JSON array per container: id, name, image id, created, state, mounts, labels.</summary>
    public const string ContainerFormat =
        "[{{json .Id}},{{json .Name}},{{json .Image}},{{json .Created}},{{json .State}},{{json .Mounts}},{{json .Config.Labels}}]";

    /// <summary>One JSON array per image: id, names, digests, last tag time, size, storage, labels.</summary>
    public const string ImageFormat =
        "[{{json .Id}},{{json .RepoTags}},{{json .RepoDigests}},{{json .Metadata.LastTagTime}},{{json .Size}},{{json .GraphDriver}},{{if .Config}}{{json .Config.Labels}}{{else}}null{{end}}]";

    /// <summary>One JSON array per volume: name, driver, folder, labels, options.</summary>
    public const string VolumeFormat = "[{{json .Name}},{{json .Driver}},{{json .Mountpoint}},{{json .Labels}},{{json .Options}}]";

    public const string LayersFolder = WslcPlaces.DockerFolder + "/overlay2";

    private const string ContainersFolder = WslcPlaces.DockerFolder + "/containers";

    private static readonly SlotKind Id = new SlotKind.Hex(64);

    /// <summary>The most objects that one <c>inspect</c> names.</summary>
    public const int BatchSize = 100;

    /// <summary>The sessions that exist. Starts no virtual machine (measured 2027-01-02).</summary>
    public static CommandTemplate Sessions { get; } = Own("wslc-sessions", [L("system"), L("session"), L("list")]);

    public static CommandTemplate Clock { get; } = Inside("wslc-clock", L("date"), L("+%s"));

    /// <summary>Docker's own id, made once for the disk of the session.</summary>
    public static CommandTemplate Engine { get; } = Inside("wslc-engine", L(Docker), L("info"), L("--format"), L("{{.ID}}"));

    public static CommandTemplate Mounts { get; } = Inside("wslc-mounts", L("cat"), L("/proc/self/mountinfo"));

    public static CommandTemplate FreeSpace { get; } = Inside("wslc-free-space", L("df"), L("-B1"), L("--output=size,used,avail"), L(WslcPlaces.DockerFolder));

    public static CommandTemplate Containers { get; } = Inside("wslc-containers", L(Docker), L("container"), L("ls"), L("--all"), L("--quiet"), L("--no-trunc"));

    public static CommandTemplate ContainerDetails { get; } =
        Inside("wslc-container-inspect", L(Docker), L("container"), L("inspect"), L("--format"), L(ContainerFormat), new ArgPart.Repeat("id", Id, 1, BatchSize));

    public static CommandTemplate Images { get; } = Inside("wslc-images", L(Docker), L("image"), L("ls"), L("--quiet"), L("--no-trunc"));

    public static CommandTemplate ImageDetails { get; } =
        Inside("wslc-image-inspect", L(Docker), L("image"), L("inspect"), L("--format"), L(ImageFormat), new ArgPart.Repeat("id", new SlotKind.Prefixed("sha256:", Id), 1, BatchSize));

    /// <summary>The read and write times of the file <c>link</c> of every layer: Docker reads it when it makes a container or a build step
    /// from the layer.</summary>
    public static CommandTemplate LayerUses { get; } =
        Inside("wslc-layer-uses", L("find"), L(LayersFolder), L("-mindepth"), L("2"), L("-maxdepth"), L("2"), L("-name"), L("link"), L("-printf"), L("%A@|%T@|%P\\0"));

    /// <summary>When a container was last made or removed, also one that nobody saw and whose image is gone.</summary>
    public static CommandTemplate ContainersChanged { get; } =
        Inside("wslc-containers-changed", L("find"), L(ContainersFolder), L("-maxdepth"), L("0"), L("-printf"), L("%T@"));

    public static CommandTemplate Volumes { get; } = Inside("wslc-volumes", L(Docker), L("volume"), L("ls"), L("--quiet"));

    public static CommandTemplate VolumeDetails { get; } = Inside(
        "wslc-volume-inspect", L(Docker), L("volume"), L("inspect"), L("--format"), L(VolumeFormat), new ArgPart.Repeat("volume", new SlotKind.VolumeName(), 1, ConfigKeys.WslContainers.MaxVolumes));

    /// <summary>The containers' events that Docker still has in memory (its last 256), until its own now: a date of ours would cut off the end of
    /// a container when our clock is behind.</summary>
    public static CommandTemplate Events { get; } = Inside(
        "wslc-events",
        L(Docker), L("events"), L("--since"), L("1"), L("--until"), L("0s"), L("--filter"), L("type=container"), L("--filter"), L("type=volume"), L("--format"), L("{{json .}}"));

    /// <summary>What images and volumes take. 3.3 s for 179 volumes (measured 2027-01-02).</summary>
    public static CommandTemplate DiskUse { get; } = Inside("wslc-disk-use", L(Docker), L("system"), L("df"), L("--verbose"), L("--format"), L("{{json .}}"));

    /// <summary>The look at the caller, asked before every other question (<see cref="WslcHostCommands"/>).</summary>
    public static CommandTemplate Host { get; } = CommandTemplate.Fixed(() => WslcHostCommands.Host);

    /// <summary>One whole look (<see cref="WslcLook"/>) and what has to be asked before it.</summary>
    public static IReadOnlyList<CommandTemplate> Look { get; } = [Host, Sessions, Clock, Engine, Mounts, FreeSpace, Containers, ContainerDetails, ContainersChanged, Images, ImageDetails, LayerUses, Events];

    /// <summary>Every question there is.</summary>
    public static IReadOnlyList<CommandTemplate> Reads { get; } = [.. Look, Volumes, VolumeDetails, DiskUse];

    private static CommandTemplate Own(string name, IReadOnlyList<ArgPart> parts) => new(name, CommandScope.Machine, WslcArgv.Program, parts, Limits);

    private static CommandTemplate Inside(string name, params IReadOnlyList<ArgPart> command) => Own(name, WslcArgv.Inside(command));

    private static CommandLimits Limits => new CommandLimits.InsideASession(ConfigKeys.WslContainers.QuestionTimeoutSeconds, ConfigKeys.WslContainers.OutputCapBytes);

    private static ArgPart.Literal L(string text) => new(text);
}
