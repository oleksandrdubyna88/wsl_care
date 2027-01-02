using WslCare.Core.Config;
using WslCare.Core.Collectors;
using WslCare.Core.Files;
using WslCare.Core.Health;

namespace WslCare.Core.Processes;

/// <summary>Where the Windows system drive is mounted inside the distro, and the device that mount is.</summary>
public sealed record SystemDriveMount(string MountPoint, uint DeviceMajor, uint DeviceMinor);

/// <summary>
/// Where the distro sees the Windows system drive and whether WSL interop can run a Windows program at all — the inputs of
/// the fallback <see cref="ExecutableResolver"/> takes for the closed list <see cref="Programs"/> (the clock probe's
/// <c>powershell.exe</c> and, since E15.S1b, the MSI <c>pwsh.exe</c> for the disk script; nothing else) when <c>PATH</c> does not name the program. The files themselves are checked by
/// <see cref="SystemDriveFiles"/>.
/// </summary>
/// <remarks>
/// <para>Why it exists (live, 2026-10-04, the first install): systemd gives <c>wsl-care.service</c> the PATH
/// <c>/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/snap/bin</c>, and WSL appends the Windows folders to PATH only
/// for interactive and login sessions. So under the timer <c>powershell.exe</c> was "not found on PATH", <c>clock.drift</c>
/// was unknown and A16 refused — on every machine. Started by its ABSOLUTE path from a transient unit
/// (<c>systemd-run --wait --pipe -p NoNewPrivileges=yes</c>) the same program ran (exit 0).</para>
/// <para><b>The matching rule</b> (<see cref="Mount"/>), over <see cref="MountInfo"/> — mountinfo, not the mounts table,
/// because it carries each mount's ROOT inside its filesystem and its device. A line is the system drive when its root is
/// <c>/</c> (the whole drive, not a bind of a folder of it), its mount point is absolute, and:</para>
/// <list type="bullet">
/// <item><c>9p</c> (WSL 2, observed 2026-10-04 on WSL 2.7.10): <c>aname=drvfs</c> and a <c>path=</c> option naming
/// <c>C:\</c> or <c>C:</c> (a manual <c>mount -t drvfs C: /mnt/c</c> writes the second) — the SOURCE label is not read;</item>
/// <item><c>drvfs</c> (WSL 1, not observed here): the source <c>C:\</c> or <c>C:</c>;</item>
/// <item><c>virtiofs</c> (WSL's <c>virtiofs=true</c> mode, not observed here): the source or a <c>path=</c> option naming
/// the drive. WSL mounts the share by a TAG and bind-mounts a child of it onto the drive's folder, so such a line names
/// neither and is NOT taken — the refusal then names the filesystem found at the automount folder.</item>
/// </list>
/// <para>The root, the mount point and the source are decoded from the kernel's octal escapes (<c>\040</c> space, <c>\011</c>
/// tab, <c>\012</c> newline, <c>\134</c> backslash); the super options are NOT — the kernel prints them raw (observed: Docker's
/// <c>path=C:\Program Files\…</c>), and decoding them would read a folder named <c>C:\134</c> as <c>C:\</c> (PR #10 retro
/// round). Options split at both <c>,</c> and <c>;</c>. One mount point is the answer (several lines
/// for it — mounts stacked on one folder — agree, and the last, the one a path reaches, gives the device); several
/// DIFFERENT mount points are refused, naming them: which one is the drive is not guessed. Derived this way,
/// <c>[automount] root=</c> is honoured as WSL applied it, and a folder nobody mounted is never searched (only root and
/// WSL's init can mount; a FUSE mount by a user has a type this rule never takes).</para>
/// <para><b>Which drive Windows is installed on is NOT derived — a documented assumption: <c>C:</c>.</b> Nothing a systemd
/// service can read inside the distro names <c>%SystemDrive%</c>; a machine with Windows elsewhere gets the old answer,
/// with a reason naming the path checked. Searching every mounted drive instead would let a folder a Windows user may
/// create on a DATA drive (<c>D:\Windows\System32\…</c>) be started by the root daemon.</para>
/// <para><b>Interop</b> (<see cref="InteropRefusal"/>): a Windows program runs only through WSL's binfmt_misc handler, so
/// the handler must be registered and <c>enabled</c> (observed 2026-10-04: <c>WSLInterop</c>, interpreter <c>/init</c>,
/// magic <c>4d5a</c> = <c>MZ</c>) — under ANY of its names: one enabled entry is enough (PR #10 retro round, gate C1).</para>
/// </remarks>
public static class WindowsSystemDrive
{
    /// <summary>The drive Windows is installed on — assumed, not derived (see the remarks).</summary>
    public const string Drive = @"C:\";

    /// <summary>This process's mounts with each mount's root and device, written by the kernel.</summary>
    public const string MountInfo = "/proc/self/mountinfo";

    /// <summary>WSL's per-distro settings; read only to NAME the automount folder in a refusal.</summary>
    public const string WslConf = "/etc/wsl.conf";

    /// <summary>WSL's interop handler in binfmt_misc: <c>WSLInterop</c> (observed 2026-10-04, WSL 2.7.10) or the
    /// <c>WSLInterop-late</c> newer WSL registers late, after systemd's binfmt service — either answers.</summary>
    public static IReadOnlyList<string> InteropEntries { get; } =
        ["/proc/sys/fs/binfmt_misc/WSLInterop", "/proc/sys/fs/binfmt_misc/WSLInterop-late"];

    /// <summary>How long the whole system-drive lookup may take before it is refused (it reads a 9p share the host serves).</summary>
    public static TimeSpan Ceiling => Tuning.Current.Seconds(ConfigKeys.Commands.SystemDriveLookupSeconds);

    /// <summary>
    /// The CLOSED list of Windows programs looked up on the system drive when PATH does not name them, each with its folder
    /// relative to the drive's root. A name not here is looked up on PATH alone, exactly as before. Compared without case, as
    /// <see cref="FixedFolderOnly"/> is (security review, Fable extra b): the drive is case-insensitive, so <c>Pwsh.exe</c> is the
    /// same program, found in the same one folder.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Programs { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        // Where Windows installs Windows PowerShell 5.1 (%SystemRoot%\System32\WindowsPowerShell\v1.0) — the folder WSL's
        // own interop PATH names for it.
        [HealthCommands.PowerShell] = "Windows/System32/WindowsPowerShell/v1.0",
        // E15.S1b: where the MSI installs PowerShell 7 (%ProgramFiles%\PowerShell\7) — administrator-only, like System32; the
        // clock probe verifies the file's signature there before the daemon asks for it (PwshEngine). Never the Store package's
        // folder, never the alias under a user's profile.
        [HealthCommands.Pwsh] = PwshEngine.MsiFolderOnTheDrive,
        // Where WSL installs the program of WSL containers (%ProgramFiles%\WSL), administrator-only.
        [WslContainers.WslcArgv.Program] = "Program Files/WSL",
    };

    /// <summary>
    /// The programs that come ONLY from their fixed folder in <see cref="Programs"/> — never from PATH (E15.S1b): the MSI
    /// <c>pwsh.exe</c>, which the clock probe verified at that folder, and <c>wslc.exe</c>. On PATH a <c>pwsh.exe</c> is the Store package's alias
    /// in the user's <c>WindowsApps</c> as often as not; the daemon never starts it. <c>powershell.exe</c> keeps PATH first. Compared
    /// without case (code round): the drive's 9p share is case-insensitive, so <c>Pwsh.exe</c> is the same Windows file.
    /// </summary>
    public static IReadOnlyList<string> FixedFolderOnly { get; } = [HealthCommands.Pwsh, WslContainers.WslcArgv.Program];

    /// <summary>The system drive's letter — <see cref="Drive"/>'s first character.</summary>
    private static readonly char DriveLetter = Drive[0];

    /// <summary>The system drive's mount per <paramref name="mountInfo"/> (the text of <see cref="MountInfo"/>), or why
    /// not — none (naming what IS at <paramref name="automountRoot"/><c>c</c>), or several different mount points (named).</summary>
    public static Reading<SystemDriveMount> Mount(string mountInfo, string automountRoot)
    {
        var lines = MountTable.Parse(mountInfo);
        var drive = lines.Where(l => MountTable.IsWholeDrive(l, DriveLetter)).ToList();
        var points = drive.Select(l => l.MountPoint).Distinct(StringComparer.Ordinal).ToList();
        return points.Count switch
        {
            1 => Reading.Of(new SystemDriveMount(drive.Last().MountPoint, drive.Last().Major, drive.Last().Minor)),
            0 => Reading.Missing<SystemDriveMount>(NoDrive(lines, automountRoot)),
            _ => Reading.Missing<SystemDriveMount>($"{MountInfo} mounts {Drive} at {points.Count} different places ({string.Join(", ", points)}); which one is the drive is not guessed"),
        };
    }

    /// <summary><see cref="Mount"/> over this process's mountinfo, naming the automount folder <see cref="WslConf"/> sets.</summary>
    public static Reading<SystemDriveMount> MountHere()
    {
        var automount = ReadText(WslConf).Map(HealthParsers.AutomountRoot).ValueOr("/mnt/");
        return ReadText(MountInfo).Bind(text => Mount(text, automount));
    }

    /// <summary>Empty when WSL interop is registered and enabled per <paramref name="read"/> — ANY of <see cref="InteropEntries"/>
    /// whose first line is <c>enabled</c> (a disabled <c>WSLInterop</c> beside an enabled <c>WSLInterop-late</c> runs Windows
    /// programs); otherwise why a Windows program cannot run from here, naming every registered entry and its state.</summary>
    public static string InteropRefusal(Func<string, Reading<string>> read)
    {
        var readings = InteropEntries.Select(e => (Entry: e, Text: read(e))).ToList();
        var registered = readings.Where(r => r.Text.IsAvailable).Select(r => (r.Entry, State: FirstLine(r.Text.ValueOr(string.Empty)))).ToList();
        return registered.Count == 0
            ? $"WSL interop is not registered ({string.Join("; ", readings.Select(r => r.Text.ReasonOrEmpty))}), so no Windows program can run from this distro"
            : EnabledOrWhy(registered);
    }

    /// <summary><see cref="InteropRefusal"/> over this machine's binfmt_misc.</summary>
    public static string InteropRefusalHere() => InteropRefusal(ReadText);

    private static string EnabledOrWhy(IReadOnlyList<(string Entry, string State)> registered) =>
        registered.Any(r => r.State == "enabled")
            ? string.Empty
            : $"WSL interop is registered but not enabled ({string.Join("; ", registered.Select(r => $"{r.Entry} says \"{r.State}\""))}), so no Windows program can run from this distro";

    private static string FirstLine(string text) => text.Split('\n')[0].Trim();

    /// <summary>Why no line is the drive — and what is at the automount folder instead, when something is.</summary>
    private static string NoDrive(IReadOnlyList<MountEntry> lines, string automountRoot)
    {
        var folder = automountRoot.TrimEnd('/') + "/c";
        var there = lines.LastOrDefault(l => l.MountPoint == folder);
        var found = there is null
            ? $"nothing is mounted at {folder}"
            : $"{folder} is a {there.Type} mount of {there.Source} (root {there.Root}), which this rule does not identify as {Drive}";
        return $"{MountInfo} has no drvfs mount of {Drive} as a whole drive at an absolute path; {found}";
    }

    private static Reading<string> ReadText(string path)
    {
        try
        {
            return Reading.Of(File.ReadAllText(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Reading.Missing<string>(e is FileNotFoundException or DirectoryNotFoundException ? $"{path} does not exist" : $"{path} could not be read: {e.Message}");
        }
    }
}
