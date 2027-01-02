using System.Diagnostics;
using System.Globalization;

using WslCare.Core.Health;

namespace WslCare.Core.Collectors;

/// <summary>One drive as <c>DriveInfo</c> names it, so that a test scripts a network drive, an empty card reader or a drive that hangs.</summary>
public interface IDrive
{
    /// <summary>The root as Windows spells it (<c>C:\</c>).</summary>
    string Name { get; }

    DriveType DriveType { get; }

    bool IsReady { get; }

    long TotalSize { get; }

    /// <summary>All the free bytes of the volume, as the distro's reading takes them (<c>Get-Volume</c>'s <c>SizeRemaining</c>): not the part
    /// that a quota leaves to this user.</summary>
    long TotalFreeSpace { get; }
}

/// <summary>A real <see cref="DriveInfo"/> (one of <c>DriveInfo.GetDrives()</c>) as an <see cref="IDrive"/>.</summary>
public sealed class SystemDrive(DriveInfo drive) : IDrive
{
    public string Name => drive.Name;

    public DriveType DriveType => drive.DriveType;

    public bool IsReady => drive.IsReady;

    public long TotalSize => drive.TotalSize;

    public long TotalFreeSpace => drive.TotalFreeSpace;
}

/// <summary>
/// The real <see cref="IWindowsVolumes"/> (#239): <c>DriveInfo.GetDrives()</c>, no process. Only <c>Fixed</c> and <c>Removable</c> drives are
/// volumes. Any other drive is dropped by its type and asked nothing more: a mapped network drive that is down blocks a read for the whole
/// network timeout. A listed drive that is not ready, fails, or does not answer in time (its type included) stays in the table, its figures
/// unread with the reason. Only a list of the letters that can not be had makes the whole table unread.
/// </summary>
/// <remarks>Windows gives no way to cancel such a read, so each drive is read on a thread of its own and a late one is left behind: its
/// answer is dropped, and the thread ends with the process, which a <c>watch</c> or a <c>status</c> does at once.</remarks>
public sealed class WindowsVolumes(Func<IEnumerable<IDrive>> drives) : IWindowsVolumes
{
    private const string NotReadNatively = "not read natively";

    public WindowsVolumes()
        : this(static () => DriveInfo.GetDrives().Select(static d => new SystemDrive(d)))
    {
    }

    public Reading<IReadOnlyList<WindowsVolume>> Read(TimeSpan ceiling, CancellationToken cancellationToken)
    {
        var spent = Stopwatch.StartNew();
        try
        {
            var listing = Beside(() => drives().Select(d => (Letter: LetterOf(d.Name), Drive: d)).Where(d => d.Letter.Length == 1).OrderBy(d => d.Letter, StringComparer.Ordinal).ToList());
            if (!listing.Wait(ceiling, cancellationToken))
            {
                return Reading.Missing<IReadOnlyList<WindowsVolume>>($"the drives could not be listed: {Late(ceiling)}");
            }

            var asked = listing.Result.Select(d => (d.Letter, Volume: Beside(() => Measure(d.Drive, d.Letter)))).ToList();
            return Reading.Of<IReadOnlyList<WindowsVolume>>([.. asked.SelectMany(a => a.Volume.Wait(Left(ceiling, spent), cancellationToken) ? a.Volume.Result : [Unread(a.Letter, $"{a.Letter}: {Late(ceiling)}")])]);
        }
        catch (AggregateException e) when (e.InnerException is IOException or UnauthorizedAccessException)
        {
            return Reading.Missing<IReadOnlyList<WindowsVolume>>($"the drives could not be listed: {e.InnerException.Message}");
        }
    }

    private static Task<T> Beside<T>(Func<T> read) =>
        Task.Factory.StartNew(read, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static TimeSpan Left(TimeSpan ceiling, Stopwatch spent) => spent.Elapsed < ceiling ? ceiling - spent.Elapsed : TimeSpan.Zero;

    private static string Late(TimeSpan ceiling) =>
        string.Create(CultureInfo.InvariantCulture, $"no answer within {ceiling.TotalSeconds:0} s (disk.volumeReadTimeoutSeconds)");

    /// <summary><c>C:\</c> is drive C; anything else is no lettered volume.</summary>
    private static string LetterOf(string name) =>
        name.Length is 2 or 3 && char.IsAsciiLetter(name[0]) && name[1] == ':' ? char.ToUpperInvariant(name[0]).ToString() : string.Empty;

    /// <summary>The drive's reading, or nothing for a drive whose type is no volume's: it is asked its type only.</summary>
    private static IReadOnlyList<WindowsVolume> Measure(IDrive drive, string letter)
    {
        try
        {
            return drive.DriveType is not (DriveType.Fixed or DriveType.Removable) ? []
                : drive.IsReady ? [Of(letter, Reading.Of(drive.TotalSize), Reading.Of(drive.TotalFreeSpace))]
                : [Unread(letter, $"{letter}: is not ready (no disk in the drive, or the volume is not mounted)")];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [Unread(letter, $"{letter}: could not be read: {e.Message}")];
        }
    }

    private static WindowsVolume Unread(string letter, string why) => Of(letter, Reading.Missing<long>(why), Reading.Missing<long>(why));

    /// <summary>A volume of this reading: its letter and its two figures. The disk number, the file system and the label are not read, for
    /// nothing is judged by them.</summary>
    public static WindowsVolume Of(string letter, Reading<long> size, Reading<long> free) =>
        new(letter, Reading.Missing<int>(NotReadNatively), string.Empty, size, free, string.Empty);
}
