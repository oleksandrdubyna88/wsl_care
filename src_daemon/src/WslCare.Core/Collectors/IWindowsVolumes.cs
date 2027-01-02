using WslCare.Core.Health;

namespace WslCare.Core.Collectors;

/// <summary>
/// The lettered Windows volumes, read natively (#239): a seam, so that a test scripts its own. The real one is <see cref="WindowsVolumes"/>
/// (<c>DriveInfo</c>, no process). Read-only. The Windows watch samples it into <c>volumes.json</c>; the Windows <c>status</c> reads it live
/// when that sample is missing, unreadable or too old.
/// </summary>
public interface IWindowsVolumes
{
    /// <summary>Every kept volume, in letter order, or why the table could not be listed. A volume whose size or free space could not be read
    /// within <paramref name="ceiling"/> is in the list, that figure unavailable with its reason, never 0.</summary>
    Reading<IReadOnlyList<WindowsVolume>> Read(TimeSpan ceiling, CancellationToken cancellationToken);
}

/// <summary>A table that reads nothing: what the distro's binary and a host built by a test hold.</summary>
public sealed class UnreadWindowsVolumes(string why) : IWindowsVolumes
{
    public Reading<IReadOnlyList<WindowsVolume>> Read(TimeSpan ceiling, CancellationToken cancellationToken) => Reading.Missing<IReadOnlyList<WindowsVolume>>(why);
}
