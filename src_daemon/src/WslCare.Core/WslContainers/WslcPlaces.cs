using System.Text;
using System.Text.RegularExpressions;

using WslCare.Core.Config;

namespace WslCare.Core.WslContainers;

/// <summary>The fixed places inside a session of WSL containers (<c>wslc</c>), and how a file in a volume is written in a command.</summary>
public static partial class WslcPlaces
{
    /// <summary>Docker's own folder inside the session, on the session's disk.</summary>
    public const string DockerFolder = "/var/lib/docker";

    public const string VolumesFolder = DockerFolder + "/volumes/";

    private const string DataFolder = "/_data";

    /// <summary>The longest path of one file in a command, escapes included; a longer one is kept. ext4 allows 4 096 bytes, and a batch has
    /// <see cref="VolumeFileRemoval.MaxCommandLength"/> characters.</summary>
    public const int MaxPathLength = 4096;

    [GeneratedRegex(ConfigKeys.WslContainers.VolumePattern, RegexOptions.CultureInvariant)]
    private static partial Regex Volume();

    /// <summary>Whether <paramref name="name"/> is a volume that a person can name: Docker's characters, not one that Docker made up.</summary>
    public static bool IsVolumeName(string name) => Volume().IsMatch(name) && !name.EndsWith('\n');

    /// <summary>The folder of volume <paramref name="name"/>'s files.</summary>
    public static string FolderOf(string name) => VolumesFolder + name + DataFolder;

    /// <summary>The volume whose files are in <paramref name="folder"/>; <c>null</c> when it is no such folder.</summary>
    public static string? VolumeOf(string folder) =>
        folder.StartsWith(VolumesFolder, StringComparison.Ordinal) && folder.EndsWith(DataFolder, StringComparison.Ordinal) && folder.Length > VolumesFolder.Length + DataFolder.Length
            && folder[VolumesFolder.Length..^DataFolder.Length] is var name && IsVolumeName(name)
            ? name
            : null;

    /// <summary>The volume whose files a mount of the folder <paramref name="source"/> shows: one, <see cref="WslcMount.Every"/>, or <c>null</c>
    /// for none.</summary>
    public static string? VolumeBehind(string source)
    {
        var folder = source.TrimEnd('/') + "/";
        return folder.StartsWith(VolumesFolder, StringComparison.Ordinal) && folder.Length > VolumesFolder.Length ? folder[VolumesFolder.Length..].Split('/')[0]
            : VolumesFolder.StartsWith(folder, StringComparison.Ordinal) ? WslcMount.Every
            : null;
    }

    /// <summary>The file <paramref name="relative"/> of volume <paramref name="volume"/> as a pattern of <c>find -path</c> that only its own name
    /// matches: each of <c>* ? [ ] \</c> has a backslash in front.</summary>
    public static string PatternOf(string volume, string relative)
    {
        var text = new StringBuilder(FolderOf(volume)).Append('/');
        foreach (var c in relative)
        {
            if (IsWildcard(c))
            {
                text.Append('\\');
            }

            text.Append(c);
        }

        return text.ToString();
    }

    /// <summary>The volume of a <see cref="PatternOf"/>; <c>null</c> when <paramref name="pattern"/> is not one: a wildcard without its
    /// backslash, a <c>.</c> or <c>..</c> part, a double quote, a control character, a name that is not valid text.</summary>
    public static string? VolumeOfPattern(string pattern)
    {
        var at = pattern.IndexOf(DataFolder + "/", StringComparison.Ordinal);
        return at > 0 && pattern.Length <= MaxPathLength && VolumeOf(pattern[..(at + DataFolder.Length)]) is { } volume
            && Unescaped(pattern[(at + DataFolder.Length + 1)..]) is { } relative && IsPlainFile(relative)
            ? volume
            : null;
    }

    /// <summary>A path below a volume's folder that a command may carry. No double quote and no backslash at the end: both change how
    /// Windows splits a command line.</summary>
    public static bool IsPlainFile(string relative) =>
        relative.Length > 0
        && relative.Split('/').All(part => part.Length > 0 && part is not ("." or ".."))
        && !relative.EndsWith('\\')
        && relative.All(c => !char.IsControl(c) && !char.IsSurrogate(c) && c is not ('"' or '\uFFFD'));

    private static string? Unescaped(string text)
    {
        var plain = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && IsWildcard(text[i + 1]))
            {
                i++;
            }
            else if (IsWildcard(text[i]))
            {
                return null;
            }

            plain.Append(text[i]);
        }

        return plain.ToString();
    }

    private static bool IsWildcard(char c) => c is '*' or '?' or '[' or ']' or '\\';
}
