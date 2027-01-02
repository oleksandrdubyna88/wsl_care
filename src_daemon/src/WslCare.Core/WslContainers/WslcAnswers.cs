using System.Globalization;
using System.Text.Json;

using WslCare.Core.Collectors;
using WslCare.Core.Docker;

namespace WslCare.Core.WslContainers;

/// <summary>
/// The answers of <see cref="WslcCommands"/>, read strictly: one line that is not what it should be makes the whole answer unavailable, and
/// then nothing is removed. Pure, so each shape is a unit test over invented output.
/// </summary>
public static class WslcAnswers
{
    /// <summary>How Docker writes "no such time" in an inspection.</summary>
    private const string Never = "0001-01-01T00:00:00";

    /// <summary>The names of the sessions that exist. wslc ends its lines with CR and LF and may put NULs between the characters.</summary>
    public static Reading<IReadOnlyList<string>> Sessions(string stdout) => Parsed<IReadOnlyList<string>>("the list of sessions", () =>
    {
        var lines = Lines(stdout.Replace("\0", string.Empty, StringComparison.Ordinal).Replace("\r", string.Empty, StringComparison.Ordinal));
        return lines.Count > 0 && lines[0].StartsWith("ID", StringComparison.Ordinal)
            ? [.. lines.Skip(1).Select(l => Columns(l, 3)[2].Trim())]
            : throw new FormatException();
    });

    public static Reading<DateTimeOffset> Clock(string stdout) =>
        Parsed("the clock of the session", () => DateTimeOffset.FromUnixTimeSeconds(Number(stdout.Trim())));

    /// <summary>The id that Docker made for itself in this session: another one is another disk.</summary>
    public static Reading<string> Engine(string stdout) =>
        Parsed("the id of Docker", () => Lines(stdout) is [var id] && id.Trim() is { Length: > 0 and <= 100 } text ? text : throw new FormatException());

    /// <summary>When the folder of the containers last got or lost one.</summary>
    public static Reading<DateTimeOffset> ContainersChanged(string stdout) => Parsed("the folder of the containers", () => UnixTime(stdout.Trim()));

    public static Reading<WslcSpace> Space(string stdout) => Parsed("the free space of the session", () =>
    {
        var row = Columns(Lines(stdout) is [_, var only] ? only : throw new FormatException(), 3);
        return new WslcSpace(Number(row[0]), Number(row[1]), Number(row[2]));
    });

    /// <summary>Ids, one on a line, each after <paramref name="prefix"/>.</summary>
    public static Reading<IReadOnlyList<string>> Ids(string stdout, string prefix) => Parsed<IReadOnlyList<string>>("a list of ids", () =>
        [.. Lines(stdout).Select(l => l.StartsWith(prefix, StringComparison.Ordinal) && DockerJson.IsFullId(l[prefix.Length..]) ? l : throw new FormatException()).Distinct(StringComparer.Ordinal)]);

    public static Reading<IReadOnlyList<string>> VolumeNames(string stdout) => Parsed<IReadOnlyList<string>>("the names of the volumes", () => Lines(stdout));

    public static Reading<IReadOnlyList<WslcContainer>> Containers(string stdout) => Rows("the containers", stdout, 7, row =>
    {
        var state = row[4];
        var created = Instant(row[3]) ?? throw new FormatException();
        var times = new[] { created, Instant(state.GetProperty("StartedAt")), Instant(state.GetProperty("FinishedAt")) };
        return new WslcContainer(
            FullId(row[0], string.Empty), Text(row[1]).TrimStart('/'), FullId(row[2], "sha256:"), Text(state.GetProperty("Status")), created, times.Max()!.Value, times[1], Mounts(row[5]), Labels(row[6]));
    });

    public static Reading<IReadOnlyList<WslcImage>> Images(string stdout) => Rows("the images", stdout, 7, row =>
        new WslcImage(FullId(row[0], "sha256:"), Texts(row[1]), Texts(row[2]), Instant(row[3]), row[4].GetInt64(), TopLayer(row[5]), Labels(row[6])));

    /// <summary>The layers by their folder.</summary>
    public static Reading<IReadOnlyDictionary<string, LayerUse>> LayerUses(string stdout) => Parsed<IReadOnlyDictionary<string, LayerUse>>("the uses of the layers", () =>
        Records(stdout).Select(r => r.Split('|', 3)).ToDictionary(r => FolderOfLink(r[2]), r => new LayerUse(UnixTime(r[0]), UnixTime(r[1])), StringComparer.Ordinal));

    public static Reading<IReadOnlyList<WslcVolume>> Volumes(string stdout) => Rows("the volumes", stdout, 5, row =>
        new WslcVolume(Text(row[0]), Text(row[1]), Text(row[2]), row[4].ValueKind == JsonValueKind.Object && row[4].EnumerateObject().Any(), Labels(row[3])));

    /// <summary>What the events say, by container.</summary>
    public static Reading<IReadOnlyList<WslcEventContainer>> Events(string stdout) => Parsed<IReadOnlyList<WslcEventContainer>>("the events of Docker", () =>
    {
        var seen = new Dictionary<string, WslcEventContainer>(StringComparer.Ordinal);
        foreach (var line in Lines(stdout))
        {
            using var document = JsonDocument.Parse(line);
            if (Event(document.RootElement) is { } e)
            {
                seen[e.Id] = seen.TryGetValue(e.Id, out var before) ? Joined(before, e) : e;
            }
        }

        return [.. seen.Values];
    });

    public static Reading<WslcUse> Use(string stdout) => Parsed("the disk use of Docker", () =>
    {
        using var document = JsonDocument.Parse(stdout);
        var volumes = document.RootElement.GetProperty("Volumes").EnumerateArray().Select(v => new WslcVolumeSize(Text(v.GetProperty("Name")), Size(v, "Size")));
        var images = document.RootElement.GetProperty("Images").EnumerateArray().Sum(i => Size(i, "UniqueSize"));
        return new WslcUse(images, [.. volumes.OrderByDescending(v => v.Bytes).ThenBy(v => v.Name, StringComparer.Ordinal).Take(LargestVolumes)]);
    });

    /// <summary>How many volumes a verdict and a record name.</summary>
    public const int LargestVolumes = 3;

    /// <summary>A listing: a file is <c>f|inode|links|bytes|read|written|changed|path</c>, a link <c>l|path</c> and then its target, a
    /// folder <c>d|path</c>, each ended by a NUL. The path is last, so a <c>|</c> or a new line in it changes nothing.</summary>
    public static Reading<WslcListing> Listing(string stdout) => Parsed("the files of a volume", () =>
    {
        var (files, links, folders) = (new List<WslcFile>(), new List<WslcLink>(), new List<string>());
        using var records = Records(stdout).GetEnumerator();
        while (records.MoveNext())
        {
            if (records.Current.StartsWith("l|", StringComparison.Ordinal))
            {
                var path = records.Current[2..];
                links.Add(new WslcLink(path, records.MoveNext() ? records.Current : throw new FormatException()));
                continue;
            }

            if (records.Current.StartsWith("d|", StringComparison.Ordinal))
            {
                folders.Add(records.Current[2..]);
                continue;
            }

            var r = records.Current.Split('|', 8);
            files.Add(r[0] == "f" ? new WslcFile(Number(r[1]), Number(r[2]), Number(r[3]), UnixTime(r[4]), UnixTime(r[5]), UnixTime(r[6]), r[7]) : throw new FormatException());
        }

        return new WslcListing(files, links, folders);
    });

    /// <summary>What a removal printed: the files that are gone, with their sizes. A last record without its NUL was cut and is left out.</summary>
    public static IReadOnlyList<(FileToRemove File, long Bytes)> Removed(string stdout)
    {
        var whole = stdout.LastIndexOf('\0') is >= 0 and var end ? stdout[..(end + 1)] : string.Empty;
        return Parsed<IReadOnlyList<(FileToRemove, long)>>("the removed files", () =>
            [.. Records(whole).Select(r => r.Split('|', 3)).Select(r => (new FileToRemove(Number(r[0]), r[2]), Number(r[1])))]).ValueOr([]);
    }

    private static Reading<T> Parsed<T>(string what, Func<T> read)
    {
        try
        {
            return Reading.Of(read());
        }
        catch (Exception e) when (e is FormatException or JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            return Reading.Missing<T>($"{what} could not be read: the answer has another form ({e.GetType().Name})");
        }
    }

    /// <summary>One JSON array of <paramref name="fields"/> on each line.</summary>
    private static Reading<IReadOnlyList<T>> Rows<T>(string what, string stdout, int fields, Func<JsonElement, T> map) => Parsed<IReadOnlyList<T>>(what, () =>
    {
        var rows = new List<T>();
        foreach (var line in Lines(stdout))
        {
            using var document = JsonDocument.Parse(line);
            rows.Add(document.RootElement.GetArrayLength() == fields ? map(document.RootElement) : throw new FormatException());
        }

        return rows;
    });

    private static List<string> Lines(string text) => [.. text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0)];

    private static IEnumerable<string> Records(string text) =>
        text.Length == 0 ? [] : text[^1] == '\0' ? text[..^1].Split('\0') : throw new FormatException();

    private static string[] Columns(string line, int count) =>
        line.Split(' ', count, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is var columns && columns.Length == count ? columns : throw new FormatException();

    private static long Number(string text) => long.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);

    /// <summary><c>1798898032.1234567890</c>, as <c>find -printf %A@</c> prints it; negative before 1970.</summary>
    private static DateTimeOffset UnixTime(string text) =>
        DateTimeOffset.UnixEpoch.AddSeconds((double)decimal.Parse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));

    /// <summary>An instant as Docker prints it; <c>null</c> for its "never": a container that runs has no end yet.</summary>
    private static DateTimeOffset? Instant(JsonElement element) => Text(element) switch
    {
        var text when text.StartsWith(Never, StringComparison.Ordinal) => null,
        var text => DockerText.Instant(text) is Reading<DateTimeOffset>.Available { Value: var at } ? at : throw new FormatException(),
    };

    private static string Text(JsonElement element) => element.GetString() ?? throw new FormatException();

    private static IReadOnlyList<string> Texts(JsonElement element) =>
        element.ValueKind == JsonValueKind.Null ? [] : [.. element.EnumerateArray().Select(Text)];

    private static Dictionary<string, string> Labels(JsonElement element) =>
        element.ValueKind == JsonValueKind.Null ? [] : element.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? string.Empty, StringComparer.Ordinal);

    private static string FullId(JsonElement element, string prefix) =>
        Text(element) is var id && id.StartsWith(prefix, StringComparison.Ordinal) && DockerJson.IsFullId(id[prefix.Length..]) ? id : throw new FormatException();

    private static IReadOnlyList<WslcMount> Mounts(JsonElement element) =>
        element.ValueKind == JsonValueKind.Null ? [] :
        [
            .. element.EnumerateArray().Select(m => (Type: Text(m.GetProperty("Type")), Mount: m)).Select(m => m.Type switch
            {
                "volume" => new WslcMount(Text(m.Mount.GetProperty("Name")), Text(m.Mount.GetProperty("Destination")), ReadOnly(m.Mount)),
                "bind" => WslcPlaces.VolumeBehind(Text(m.Mount.GetProperty("Source"))) is { } volume ? new WslcMount(volume, string.Empty, ReadOnly(m.Mount)) : null,
                _ => null,
            }).OfType<WslcMount>(),
        ];

    private static bool ReadOnly(JsonElement mount) => !mount.GetProperty("RW").GetBoolean();

    /// <summary>The folder name of the top layer; empty for another storage driver.</summary>
    private static string TopLayer(JsonElement storage)
    {
        if (Text(storage.GetProperty("Name")) != "overlay2")
        {
            return string.Empty;
        }

        var folder = Text(storage.GetProperty("Data").GetProperty("UpperDir"));
        const string End = "/diff";
        const string Start = WslcCommands.LayersFolder + "/";
        return folder.StartsWith(Start, StringComparison.Ordinal) && folder.EndsWith(End, StringComparison.Ordinal) && folder.Length > Start.Length + End.Length
            ? folder[Start.Length..^End.Length]
            : throw new FormatException();
    }

    private static string FolderOfLink(string path) => path.EndsWith("/link", StringComparison.Ordinal) ? path[..^"/link".Length] : throw new FormatException();

    private static long Size(JsonElement element, string name) =>
        DockerText.Bytes(Text(element.GetProperty(name))) is Reading<long>.Available { Value: var bytes } ? bytes : throw new FormatException();

    /// <summary>One event as a container's: its own, or the mount of a volume in it; <c>null</c> for any other.</summary>
    private static WslcEventContainer? Event(JsonElement e)
    {
        var (type, action) = (Text(e.GetProperty("Type")), Text(e.GetProperty("Action")));
        var actor = e.GetProperty("Actor");
        var attributes = actor.GetProperty("Attributes");
        var at = DateTimeOffset.UnixEpoch.AddTicks(e.GetProperty("timeNano").GetInt64() / 100);
        return (type, action) switch
        {
            ("container", _) => new WslcEventContainer(Text(actor.GetProperty("ID")), Attribute(attributes, "image"), action == "create" ? at : null, at, []) { Removed = action == "destroy" },
            ("volume", "mount") => new WslcEventContainer(
                Text(attributes.GetProperty("container")), string.Empty, null, at,
                [new WslcMount(Text(actor.GetProperty("ID")), Attribute(attributes, "destination"), Attribute(attributes, "read/write") != "true")]),
            _ => null,
        };
    }

    private static string Attribute(JsonElement attributes, string name) => attributes.TryGetProperty(name, out var value) ? value.GetString() ?? string.Empty : string.Empty;

    private static WslcEventContainer Joined(WslcEventContainer a, WslcEventContainer b) => new(
        a.Id,
        a.ImageName.Length > 0 ? a.ImageName : b.ImageName,
        a.Created ?? b.Created,
        a.LastSeen > b.LastSeen ? a.LastSeen : b.LastSeen,
        [.. a.Mounts.Concat(b.Mounts).Distinct()])
    { Removed = a.Removed || b.Removed };
}
