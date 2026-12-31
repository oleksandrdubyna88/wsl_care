using System.Globalization;

using WslCare.Core.Health;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Systemd;

namespace WslCare.Core.Updates;

/// <summary>
/// Every command an update runs (#257). File names are fixed words relative to the working folder of the update, addresses are only those of
/// <see cref="SlotKind.UpdateAddress"/>, and the three programs of its own have names that nothing on <c>PATH</c> answers to
/// (<see cref="UpdateLayout.Resolve"/>).
/// </summary>
public static class UpdateCommands
{
    public const string GhName = "wsl-care-update-gh";
    public const string StagedName = "wsl-care-update-new";
    public const string InstalledName = "wsl-care-update-installed";

    public const string ArchiveFile = "release.tar.gz";
    public const string DigestFile = "release.sha256";
    public const string GhArchiveFile = "gh.tar.gz";
    public const string AttestationsFile = "attestations.json";
    public const string CompressedBundleFile = "bundle.json.sn";
    public const string BundleFile = "bundle.json";

    /// <summary>The largest file an update downloads.</summary>
    public const int MaxDownloadBytes = 128 * 1024 * 1024;

    private const int DownloadSeconds = 300;
    private const int OutputCap = 1024 * 1024;

    private static readonly TimeSpan DownloadCeiling = TimeSpan.FromSeconds(DownloadSeconds + 30);
    private static readonly TimeSpan ProgramCeiling = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan SystemctlCeiling = TimeSpan.FromMinutes(5);

    private static readonly string[] CurlWords =
    [
        "--disable", "--silent", "--show-error", "--fail", "--location", "--max-redirs", "3", "--proto", "=https", "--proto-redir", "=https", "--tlsv1.2",
        "--retry", "2", "--connect-timeout", "15", "--max-time", DownloadSeconds.ToString(CultureInfo.InvariantCulture),
        "--max-filesize", MaxDownloadBytes.ToString(CultureInfo.InvariantCulture), "--user-agent", DaemonUpdates.UserAgent, "--output",
    ];

    private static readonly string[] VerifyWords = ["attestation", "verify", ArchiveFile, "--bundle", BundleFile, "--repo", UpdateSource.Repository, "--deny-self-hosted-runners", "--cert-identity"];

    private static readonly SlotKind.OwnUnit Unit = new();

    private static readonly CommandTemplate DownloadTemplate = Template(
        "update-download",
        HealthCommands.Curl,
        [.. Words(CurlWords), new ArgPart.Slot("file", new SlotKind.OneOf([ArchiveFile, DigestFile, GhArchiveFile, AttestationsFile, CompressedBundleFile])), .. Words("--url"), new ArgPart.Slot("url", new SlotKind.UpdateAddress())],
        DownloadCeiling);

    private static readonly CommandTemplate VerifyTemplate = Template(
        "update-verify", GhName, [.. Words(VerifyWords), new ArgPart.Slot("identity", new SlotKind.ReleaseIdentity())], ProgramCeiling);

    private static readonly CommandTemplate EnableTemplate = Template("update-enable", SystemdCommands.Systemctl, [.. Words("enable"), Units], SystemctlCeiling);
    private static readonly CommandTemplate EnableNowTemplate = Template("update-enable-now", SystemdCommands.Systemctl, [.. Words("enable", "--now"), Units], SystemctlCeiling);
    private static readonly CommandTemplate DisableTemplate = Template("update-disable", SystemdCommands.Systemctl, [.. Words("disable", "--now"), Units], SystemctlCeiling);
    private static readonly CommandTemplate DropInTemplate = Template("update-dropin", InstalledName, [.. Words("units", "dropin"), new ArgPart.Slot("unit", Unit)], ProgramCeiling);

    /// <summary><c>--version</c> of the new program before it is installed.</summary>
    public static ToolCommand StagedVersion { get; } = Tool("update-new-version", StagedName, ["--version"], ProgramCeiling);

    /// <summary><c>doctor --json</c> of the new program before it is installed: it reads the present configuration.</summary>
    public static ToolCommand StagedDoctor { get; } = Tool("update-new-doctor", StagedName, ["doctor", "--json"], ProgramCeiling);

    public static ToolCommand InstalledDoctor { get; } = Tool("update-installed-doctor", InstalledName, ["doctor", "--json"], ProgramCeiling);

    public static ToolCommand ReloadUnits { get; } = Tool("update-daemon-reload", SystemdCommands.Systemctl, ["daemon-reload"], SystemctlCeiling);

    /// <summary>The follower keeps running the replaced program until it restarts.</summary>
    public static ToolCommand RestartFollower { get; } = Tool("update-restart-follower", SystemdCommands.Systemctl, ["try-restart", UnitDropIns.Events], SystemctlCeiling);

    /// <summary>Part of the product's catalogue; not of a timer run, whose time limit does not count them.</summary>
    public static IReadOnlyList<CommandTemplate> All { get; } =
    [
        DownloadTemplate, VerifyTemplate, EnableTemplate, EnableNowTemplate, DisableTemplate, DropInTemplate,
        .. new[] { StagedVersion, StagedDoctor, InstalledDoctor, ReloadUnits, RestartFollower }.Select(t => Template(t.Name, t.Executable, [.. Words([.. t.Arguments])], t.Ceiling)),
    ];

    private static ArgPart.Repeat Units => new("unit", Unit, 1, 32);

    public static ToolCommand Download(string file, string url, UpdateLayout layout) =>
        Tool(DownloadTemplate.Name, HealthCommands.Curl, [.. CurlWords, file, "--url", url], DownloadCeiling) with
        {
            WorkingDirectory = layout.Work,
            Summary = $"curl ({file})",
        };

    /// <summary>With an empty home and no variable of this process: no login and no configuration of an account takes part.</summary>
    public static ToolCommand Verify(string version, UpdateLayout layout) =>
        Tool(VerifyTemplate.Name, GhName, [.. VerifyWords, UpdateSource.Identity(version)], ProgramCeiling) with
        {
            WorkingDirectory = layout.Work,
            Environment = new CommandEnvironment.Clean(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["HOME"] = layout.GhHome,
                ["GH_CONFIG_DIR"] = layout.GhHome,
                ["GH_NO_UPDATE_NOTIFIER"] = "1",
                ["GH_PROMPT_DISABLED"] = "1",
            }),
            Summary = "gh attestation verify",
        };

    public static ToolCommand Enable(IReadOnlyList<string> units) => Tool(EnableTemplate.Name, SystemdCommands.Systemctl, ["enable", .. units], SystemctlCeiling);

    public static ToolCommand EnableNow(IReadOnlyList<string> units) => Tool(EnableNowTemplate.Name, SystemdCommands.Systemctl, ["enable", "--now", .. units], SystemctlCeiling);

    public static ToolCommand Disable(IReadOnlyList<string> units) => Tool(DisableTemplate.Name, SystemdCommands.Systemctl, ["disable", "--now", .. units], SystemctlCeiling);

    public static ToolCommand DropIn(string unit) => Tool(DropInTemplate.Name, InstalledName, ["units", "dropin", unit], ProgramCeiling);

    private static ToolCommand Tool(string name, string executable, IReadOnlyList<string> arguments, TimeSpan ceiling) => new(executable, name, arguments, ceiling, OutputCap);

    private static CommandTemplate Template(string name, string executable, IReadOnlyList<ArgPart> parts, TimeSpan ceiling) => new(name, CommandScope.Machine, executable, parts, new CommandLimits.OfAnUpdate(ceiling, OutputCap));

    private static IEnumerable<ArgPart> Words(params string[] words) => words.Select(w => new ArgPart.Literal(w));
}
