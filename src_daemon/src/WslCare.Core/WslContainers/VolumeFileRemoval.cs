using System.Globalization;

using WslCare.Core.Config;
using WslCare.Core.Processes.Policy;

namespace WslCare.Core.WslContainers;

/// <summary>One file that a removal names: the inode and the path that were judged.</summary>
public sealed record FileToRemove(long Inode, string Path);

/// <summary>
/// The ONE command that deletes files and passes the <see cref="NeverList"/> (A27). It runs inside a session of WSL containers, where
/// <c>IFileSystem</c> cannot reach, and is built and checked here:
/// <code>find &lt;volume&gt;/_data -xdev -type f -links 1 -size +&lt;bytes&gt;c -atime +&lt;days&gt; -mtime +&lt;days&gt; -ctime +&lt;days&gt;
/// ( -inum &lt;i&gt; -path &lt;p&gt; -o … ) -delete -printf %i|%s|%P\0</code>
/// </summary>
/// <remarks>
/// <para><c>find</c> walks from the volume's folder and follows no link. It asks every condition again for each file, and removes only one that
/// still has the inode AND the path that were judged, so a file whose folder was moved or swapped for a link stays. It prints only what it
/// removed.</para>
/// <para><c>-atime +30</c> is true from 31 whole days on (GNU find drops the part of a day): the day more covers <c>relatime</c>, which
/// writes the time of a read at most once in a day.</para>
/// </remarks>
public static class VolumeFileRemoval
{
    public const string Find = "find";

    /// <summary>The most files of one command.</summary>
    public const int MaxFiles = 200;

    /// <summary>The longest command, in characters. Windows takes 32 767 in one line and a character may need an escape.</summary>
    public const int MaxCommandLength = 16_000;

    /// <summary>What <c>find</c> prints for each file that it removed: inode, size, path, each file ended by a NUL.</summary>
    public const string Printed = "%i|%s|%P\\0";

    private static readonly SlotKind Days = new SlotKind.Prefixed("+", new SlotKind.Number(ConfigKeys.WslContainers.FewestDays, ConfigKeys.WslContainers.MostDays));
    private static readonly SlotKind Size = new SlotKind.Prefixed("+", new SlotKind.Number(ConfigKeys.WslContainers.SmallestFileBytes - 1, long.MaxValue, "c"));
    private static readonly SlotKind Inode = new SlotKind.Number(1, long.MaxValue);

    /// <summary>The command's arguments after <c>find</c>, as a template declares them.</summary>
    public static IReadOnlyList<ArgPart> Parts { get; } =
    [
        new ArgPart.Slot("folder", new SlotKind.VolumeFolder()),
        L("-xdev"), L("-type"), L("f"), L("-links"), L("1"), L("-size"), new ArgPart.Slot("size", Size),
        L("-atime"), new ArgPart.Slot("unreadDays", Days), L("-mtime"), new ArgPart.Slot("unreadDays", Days), L("-ctime"), new ArgPart.Slot("unreadDays", Days),
        L("("),
        new ArgPart.Group("file", [L("-inum"), new ArgPart.Slot("inode", Inode), L("-path"), new ArgPart.Slot("path", new SlotKind.VolumeFile())], "-o", 1, MaxFiles),
        L(")"), L("-delete"), L("-printf"), L(Printed),
    ];

    private static readonly CommandTemplate Shape = new("volume-file-removal", CommandScope.Machine, Find, Parts, TimeSpan.FromSeconds(1), 1);

    /// <summary>The slot values for <paramref name="files"/> of volume <paramref name="volume"/>, in the order of <see cref="Parts"/>.</summary>
    public static IReadOnlyList<string> Values(string volume, long minBytes, int unreadDays, IReadOnlyList<FileToRemove> files)
    {
        var days = string.Create(CultureInfo.InvariantCulture, $"+{unreadDays}");
        return
        [
            WslcPlaces.FolderOf(volume), string.Create(CultureInfo.InvariantCulture, $"+{minBytes - 1}c"), days, days, days,
            .. files.SelectMany(f => new[] { f.Inode.ToString(CultureInfo.InvariantCulture), WslcPlaces.PatternOf(volume, f.Path) }),
        ];
    }

    /// <summary>Whether <paramref name="argv"/> (<c>find</c> first) is exactly this command, with every path in the folder that it walks, and no
    /// path in a protected place.</summary>
    public static bool HasTheOneShape(IReadOnlyList<string> argv) =>
        Checks.All(
            argv,
            a => a.Count > 2 && string.Equals(a[0], Find, StringComparison.Ordinal),
            a => Shape.Matches([.. a.Skip(1)]),
            a => a.Sum(word => word.Length + 1) <= MaxCommandLength,
            a => a[FirstDays] == a[FirstDays + 2] && a[FirstDays] == a[FirstDays + 4],
            a => Paths(a).All(p => WslcPlaces.VolumeOfPattern(p) == WslcPlaces.VolumeOf(a[1])),
            a => !a.Any(NeverList.IsProtectedPath));

    /// <summary>Whether a file can be named in a command of its own, whatever its name holds: what every rule of the never-list says to it.</summary>
    public static bool CanName(string volume, FileToRemove file) =>
        WslcPlaces.IsPlainFile(file.Path)
        && Shape.Bind(Values(volume, ConfigKeys.WslContainers.SmallestFileBytes, ConfigKeys.WslContainers.FewestDays, [file])) is TemplateBinding.Bound bound
        && (IReadOnlyList<string>)[Find, .. bound.Arguments] is var argv
        && HasTheOneShape(argv) && NeverList.FirstBroken(WslcArgv.Around(argv)) is null;

    /// <summary><paramref name="files"/> in the order given, in batches that each fit one command.</summary>
    public static IReadOnlyList<IReadOnlyList<FileToRemove>> Batches(string volume, IEnumerable<FileToRemove> files)
    {
        var batches = new List<IReadOnlyList<FileToRemove>>();
        var (batch, length) = (new List<FileToRemove>(), 0);
        foreach (var file in files)
        {
            // "-o -inum <i> -path <p>", a space after each word.
            var own = 40 + WslcPlaces.PatternOf(volume, file.Path).Length;
            if (batch.Count == MaxFiles || (batch.Count > 0 && length + own > MaxCommandLength - 1_000))
            {
                batches.Add(batch);
                (batch, length) = ([], 0);
            }

            batch.Add(file);
            length += own;
        }

        return batch.Count == 0 ? batches : [.. batches, batch];
    }

    /// <summary>Where the first of the three ages stands.</summary>
    private const int FirstDays = 10;

    private static IEnumerable<string> Paths(IReadOnlyList<string> argv) => Enumerable.Range(0, argv.Count - 1).Where(i => argv[i] == "-path").Select(i => argv[i + 1]);

    private static ArgPart.Literal L(string text) => new(text);
}
