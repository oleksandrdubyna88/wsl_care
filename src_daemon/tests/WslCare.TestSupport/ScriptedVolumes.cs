using WslCare.Core.Collectors;
using WslCare.Core.Health;

namespace WslCare.TestSupport;

/// <summary>
/// The lettered Windows volumes as a test scripts them (#239), and how many times they were asked. Nothing of this machine is read.
/// </summary>
public sealed class ScriptedVolumes(Reading<IReadOnlyList<WindowsVolume>> table) : IWindowsVolumes
{
    private int _calls;

    public const long Gib = 1L << 30;

    /// <summary>How many times <see cref="Read"/> was called.</summary>
    public int Calls => Volatile.Read(ref _calls);

    public static ScriptedVolumes Of(params WindowsVolume[] volumes) => new(Reading.Of<IReadOnlyList<WindowsVolume>>(volumes));

    public static ScriptedVolumes Unread(string why) => new(Reading.Missing<IReadOnlyList<WindowsVolume>>(why));

    public static WindowsVolume Volume(string letter, long sizeGib, long freeGib) =>
        WindowsVolumes.Of(letter, Reading.Of(sizeGib * Gib), Reading.Of(freeGib * Gib));

    public Reading<IReadOnlyList<WindowsVolume>> Read(TimeSpan ceiling, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        return table;
    }
}
