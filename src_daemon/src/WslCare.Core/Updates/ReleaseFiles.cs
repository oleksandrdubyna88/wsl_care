using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

using WslCare.Core.Collectors;
using WslCare.Core.Processes;

namespace WslCare.Core.Updates;

/// <summary>What a release archive installs: the program and the units.</summary>
public sealed partial record ReleaseFiles(byte[] Program, IReadOnlyDictionary<string, byte[]> Units)
{
    /// <summary>A program or a unit of this product is far smaller.</summary>
    private const long MaxMemberBytes = 192L * 1024 * 1024;

    [GeneratedRegex(@"^wsl-care(-[a-z]{1,20}){0,3}@?\.(service|timer)\z", RegexOptions.CultureInvariant)]
    private static partial Regex UnitShape();

    public static bool IsUnitName(string name) => UnitShape().IsMatch(name);

    /// <summary>The files of the archive whose one folder is <paramref name="folder"/>. Nothing is written: a link, a special file or anything
    /// outside that folder refuses the whole archive.</summary>
    public static Reading<ReleaseFiles> Read(byte[] archive, string folder)
    {
        try
        {
            var members = Members(archive, folder);
            var units = members.Where(m => IsUnitName(Name(m.Key, $"{folder}/systemd/"))).ToDictionary(m => Name(m.Key, $"{folder}/systemd/"), m => m.Value, StringComparer.Ordinal);
            return members.TryGetValue($"{folder}/{SelfBinary.Name}", out var program) && units.ContainsKey(Systemd.UnitDropIns.Service)
                ? Reading.Of(new ReleaseFiles(program, units))
                : Reading.Missing<ReleaseFiles>("the archive holds no program or no units");
        }
        catch (Exception e) when (e is InvalidDataException or IOException or FormatException)
        {
            return Reading.Missing<ReleaseFiles>($"the archive could not be read: {e.Message}");
        }
    }

    /// <summary>One plain file of a <c>.tar.gz</c>, or null.</summary>
    public static byte[]? Member(byte[] archive, string name)
    {
        using var reader = Open(archive);
        while (reader.GetNextEntry() is { } entry)
        {
            if (entry.Name == name && IsFile(entry))
            {
                return Content(entry);
            }
        }

        return null;
    }

    private static Dictionary<string, byte[]> Members(byte[] archive, string folder)
    {
        var members = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var reader = Open(archive);
        while (reader.GetNextEntry() is { } entry)
        {
            var name = entry.Name.TrimEnd('/');
            if ((name != folder && !name.StartsWith(folder + "/", StringComparison.Ordinal)) || name.Split('/').Contains("..") || !(IsFile(entry) || entry.EntryType == TarEntryType.Directory))
            {
                throw new InvalidDataException($"it holds a link, a special file or a file outside {folder}");
            }

            if (IsFile(entry) && (name == $"{folder}/{SelfBinary.Name}" || IsUnitName(Name(name, $"{folder}/systemd/"))))
            {
                members[name] = Content(entry);
            }
        }

        return members;
    }

    private static TarReader Open(byte[] archive) => new(new GZipStream(new MemoryStream(archive), CompressionMode.Decompress));

    private static bool IsFile(TarEntry entry) => entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile;

    private static byte[] Content(TarEntry entry)
    {
        if (entry.Length > MaxMemberBytes)
        {
            throw new InvalidDataException("a file in it is too large");
        }

        var content = new byte[entry.Length];
        entry.DataStream?.ReadExactly(content);
        return content;
    }

    private static string Name(string member, string prefix) => member.StartsWith(prefix, StringComparison.Ordinal) ? member[prefix.Length..] : string.Empty;

    /// <summary>The units that start by themselves (they have an <c>[Install]</c> section), and among them those started at once: a one-shot
    /// unit runs when its time comes.</summary>
    /// <param name="except">Units that were installed before.</param>
    public (IReadOnlyList<string> Later, IReadOnlyList<string> Now) Enabled(IReadOnlySet<string> except)
    {
        var enabled = Units.Where(u => !except.Contains(u.Key) && Lines(u.Value).Contains("[Install]")).OrderBy(u => u.Key, StringComparer.Ordinal).ToList();
        return ([.. enabled.Where(u => Lines(u.Value).Contains("Type=oneshot")).Select(u => u.Key)], [.. enabled.Where(u => !Lines(u.Value).Contains("Type=oneshot")).Select(u => u.Key)]);
    }

    private static IEnumerable<string> Lines(byte[] unit) => Encoding.UTF8.GetString(unit).Split('\n').Select(l => l.Trim());
}
