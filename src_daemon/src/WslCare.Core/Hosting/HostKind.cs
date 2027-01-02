using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Files;
using WslCare.Core.Thresholds;

namespace WslCare.Core.Hosting;

/// <summary>What the Linux binary runs on: a WSL distribution, or a Linux machine of its own (#255).</summary>
public enum HostKind
{
    Wsl,
    Linux,
}

/// <summary>
/// Tells a WSL distribution from a plain Linux machine by the kernel's own release text, and says which checks have a subject
/// there. A machine without Windows has no Windows clock, no <c>.wslconfig</c> and no virtual disk of WSL: those checks are left
/// out of its answers, because "unknown" would ask the person to repair what does not exist.
/// </summary>
public static class HostKinds
{
    private const string ReleaseFile = "/proc/sys/kernel/osrelease";

    /// <summary>In the release text of every WSL kernel: <c>5.15.0-microsoft-standard-WSL2</c>, <c>4.4.0-19041-Microsoft</c>.</summary>
    private const string WslMark = "microsoft";

    /// <summary>The checks whose subject is Windows, WSL's virtual machine or its disk. The page cache is one: a server's is meant to fill the memory.</summary>
    private static readonly HashSet<string> WslOnly = new(StringComparer.Ordinal)
    {
        "wslconfig.memory",
        "memory.pageCache",
        "clock.drift",
        "clock.timeService",
        "clock.reference",
        "systemd.wslPro",
        "disk.discard",
        "disk.vhdxGap",
        "disk.vhdxGrowth",
        "disk.hostFree",
        "disk.wslc",
        "disk.wslcInside",
        "disk.volumeFree",
        "disk.physical",
        "disk.events",
        "gpu.adapters",
        "host.commit",
        "host.compression",
    };

    /// <summary>A release text that can not be read is WSL: then every check stays, and none is lost without a word.</summary>
    public static HostKind Of(IHostPaths paths, IFileSystem files) =>
        paths is LinuxHostPaths && ProcText.Read(files, paths.DistroPath(ReleaseFile)) is Reading<string>.Available { Value: var release } && release.Trim().Length > 0
            && !release.Contains(WslMark, StringComparison.OrdinalIgnoreCase)
            ? HostKind.Linux
            : HostKind.Wsl;

    /// <summary>The verdicts that have a subject on <paramref name="kind"/>, in their order.</summary>
    public static IReadOnlyList<Verdict> Applying(this IReadOnlyList<Verdict> verdicts, HostKind kind) =>
        kind == HostKind.Linux ? [.. verdicts.Where(v => !WslOnly.Contains(v.Id))] : verdicts;

    /// <summary>The word on the wire (<c>status.hostKind</c>); none for the Windows binary, whose <c>side</c> says it.</summary>
    public static string? Word(IHostPaths paths, HostKind kind) =>
        paths is not LinuxHostPaths ? null : kind == HostKind.Linux ? "linux" : "wsl";
}
