using System.Text;

using WslCare.Core.Files;
using WslCare.Core.Hosting;

namespace WslCare.Core.BuildOutput;

/// <summary>
/// What starts programs of this account later, and may start one from a build folder: its and the system's service files, its shell
/// start-up files, the MCP servers of its agents, and the links in its own program folders (A24, #241). A service that is stopped now has no
/// process to be seen, so its file is asked.
/// </summary>
/// <remarks>The list is closed. A program started by a crontab, by a container or by a script elsewhere is not seen; its build folder
/// is only removed when it is old, and a build writes it again.</remarks>
public sealed class StartReferences
{
    private const int UnitDepth = 3;
    private static readonly string[] UnitFolders = ["/etc/systemd/system", "~/.config/systemd/user", "~/.local/share/systemd/user"];

    private static readonly string[] StartFiles =
    [
        "~/.bashrc", "~/.bash_profile", "~/.bash_login", "~/.bash_aliases", "~/.profile", "~/.zshrc", "~/.zprofile", "~/.zshenv", "~/.config/fish/config.fish",
        "~/.claude.json", "~/.claude/settings.json", "~/.codex/config.toml", "~/.gemini/settings.json", "~/.cursor/mcp.json", "~/.copilot/mcp-config.json",
        "~/.config/Code/User/mcp.json", "~/.config/Code/User/settings.json", "~/.vscode-server/data/Machine/settings.json", "~/.vscode-server/data/User/mcp.json",
    ];

    private static readonly string[] LinkFolders = ["~/.local/bin", "~/bin"];

    private readonly LinuxHostPaths _paths;
    private readonly IReadOnlyList<string> _roots;
    private readonly List<ReadOnlyMemory<char>> _units = [];
    private readonly List<ReadOnlyMemory<char>> _others = [];
    private readonly List<string> _linked = [];

    private StartReferences(LinuxHostPaths paths) => (_paths, _roots) = (paths, [.. paths.GitRoots.Select(paths.ToDistro)]);

    /// <summary>The first file of the list that exists and could not be read whole; empty when every one was read.</summary>
    public string Unread { get; private set; } = string.Empty;

    public static StartReferences Read(LinuxHostPaths paths, IFileSystem files, int maxBytes)
    {
        var references = new StartReferences(paths);
        foreach (var file in UnitFolders.SelectMany(f => UnitsIn(files, references.OnDisk(f), UnitDepth)))
        {
            references.Take(files, file, maxBytes, references._units);
        }

        foreach (var file in StartFiles.Select(references.OnDisk).Where(files.FileExists))
        {
            references.Take(files, files.ResolvePath(file) is RealPathResult.Resolved { Path: var real } ? real : file, maxBytes, references._others);
        }

        references._linked.AddRange(LinkFolders.Select(references.OnDisk).SelectMany(folder => references.Links(files, folder)));
        return references;
    }

    /// <summary>Whether one of them names the project's <c>bin</c> or <c>obj</c>, or links into it. A service file counts too when it names
    /// the project or a folder above it in the repositories: the rest of its command may be relative to that folder.</summary>
    public bool Name(string project)
    {
        var folders = new[] { project + "/bin", project + "/obj" };
        return folders.Any(f => _units.Concat(_others).Any(text => Names(text.Span, f, orBelow: true)) || _linked.Any(l => l.StartsWith(f + "/", StringComparison.Ordinal)))
            || Upwards(project).Any(f => _units.Any(text => Names(text.Span, f, orBelow: false)));
    }

    private IEnumerable<string> Upwards(string project)
    {
        var root = _roots.FirstOrDefault(r => project.StartsWith(r + "/", StringComparison.Ordinal)) ?? project;
        for (var folder = project; folder.Length > root.Length; folder = folder[..folder.LastIndexOf('/')])
        {
            yield return folder;
        }
    }

    private string OnDisk(string path) => path.StartsWith("~/", StringComparison.Ordinal) ? _paths.Rules.Join(_paths.Home, path[2..].Split('/')) : _paths.DistroPath(path);

    private void Take(IFileSystem files, string file, int maxBytes, List<ReadOnlyMemory<char>> into)
    {
        switch (files.ReadRegularFile(file, maxBytes))
        {
            case FileReadResult.Content content:
                into.AddRange(Mentions(Spelled(Encoding.UTF8.GetString(content.Bytes))));
                break;
            case FileReadResult.Missing:
                break;
            default:
                Unread = Unread.Length > 0 ? Unread : _paths.ToDistro(file);
                break;
        }
    }

    /// <summary>The text from each place on where it names something below the repositories: a project is compared with these only.</summary>
    private IEnumerable<ReadOnlyMemory<char>> Mentions(string text)
    {
        foreach (var root in _roots)
        {
            for (var at = text.IndexOf(root + "/", StringComparison.Ordinal); at >= 0; at = text.IndexOf(root + "/", at + 1, StringComparison.Ordinal))
            {
                yield return text.AsMemory(at);
            }
        }
    }

    /// <summary>The text with every spelling of the home folder written in full.</summary>
    private string Spelled(string text)
    {
        var home = _paths.ToDistro(_paths.Home);
        return new[] { "${HOME}", "$HOME", "%h", "~" }.Aggregate(text, (t, spelling) => t.Replace(spelling + "/", home + "/", StringComparison.Ordinal));
    }

    private static bool Names(ReadOnlySpan<char> mention, string folder, bool orBelow) =>
        mention.StartsWith(folder, StringComparison.Ordinal) && mention[folder.Length..] is var rest && (Ends(rest) || (rest[0] == '/' && (orBelow || Ends(rest[1..]))));

    private static bool Ends(ReadOnlySpan<char> rest) => rest.Length == 0 || !(char.IsLetterOrDigit(rest[0]) || rest[0] is '/' or '-' or '_' or '.' or '+');

    private static IEnumerable<string> UnitsIn(IFileSystem files, string folder, int depth) => depth == 0 ? [] :
        files.ListEntries(folder).SelectMany(e => e.Kind == EntryKind.Directory ? UnitsIn(files, Path.Combine(folder, e.Name), depth - 1) : UnitFile(files, folder, e));

    /// <summary>The file itself, or what a link in place of it names (an enabled unit is a link to its file, a masked one to the null device).</summary>
    private static IEnumerable<string> UnitFile(IFileSystem files, string folder, FileEntry entry)
    {
        var path = Path.Combine(folder, entry.Name);
        return entry.Kind == EntryKind.File ? [path]
            : files.ResolvePath(path) is RealPathResult.Resolved { Path: var real } && real != "/dev/null" && files.FileExists(real) ? [real]
            : [];
    }

    private IEnumerable<string> Links(IFileSystem files, string folder) =>
        files.ListEntries(folder).Where(e => e.Kind == EntryKind.Link)
            .SelectMany(e => files.ReadLink(Path.Combine(folder, e.Name)) is LinkReadResult.Target t ? new[] { Path.GetFullPath(t.Path, _paths.ToDistro(folder)) } : [])
            .Concat(files.ListEntries(folder).Where(e => e.Kind == EntryKind.Link).Select(e => files.ResolvePath(Path.Combine(folder, e.Name))).OfType<RealPathResult.Resolved>().Select(r => _paths.ToDistro(r.Path)));
}
