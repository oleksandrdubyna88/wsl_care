using System.Diagnostics;
using System.Text;

using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Processes;

namespace WslCare.Core.BuildOutput;

/// <summary>A project whose <c>bin</c> and <c>obj</c> may be judged, and the working tree it is in.</summary>
public sealed record BuildProject(string Folder, string Tree);

/// <summary>What the judgement of one project came to; <paramref name="Kept"/> is empty for one that may go.</summary>
public sealed record JudgedUnit(BuildUnit Unit, string Kept);

/// <summary>Everything one run looked at.</summary>
/// <param name="Cut">A limit ended it: what was not reached is not in <paramref name="Units"/> and is not touched.</param>
public sealed record BuildOutputFindings(IReadOnlyList<JudgedUnit> Units, FolderUse Use, bool Cut)
{
    /// <summary>What may go, the largest first.</summary>
    public IReadOnlyList<BuildUnit> Old { get; } = [.. Units.Where(u => u.Kept.Length == 0).Select(u => u.Unit).OrderByDescending(u => u.Bytes)];
}

/// <summary>
/// Looks for old build output below the repositories of this account and judges it (A24, #241). Read-only. It runs as the account
/// itself, never as root, so it reads nothing that the person could not read.
/// </summary>
/// <remarks>The cheap questions come first: the age, then the process, start-up and git checks, and the contents of files last.</remarks>
public sealed class BuildOutputScan(LinuxHostPaths paths, IFileSystem files, IBuildFolderFiles folders, ICommandRunner git, BuildOutputSettings settings, DateTimeOffset now, CancellationToken cancellationToken)
{
    private static readonly string[] Output = ["bin", "obj"];
    private static readonly string[] PackageFolders = [".nuget/packages", ".dotnet"];
    private static readonly string[] SdkFolders = ["/usr/share/dotnet", "/usr/lib/dotnet"];

    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly SpareCopies _copies = new(
        [.. PackageFolders.Select(f => paths.Rules.Join(paths.Home, f.Split('/'))), .. SdkFolders.Select(paths.DistroPath)], files, new TreeLimits(settings.ScanMaxEntries, settings.ScanTime), cancellationToken);

    private int _entries;
    private bool _cut;

    public BuildOutputFindings Run()
    {
        var projects = paths.GitRoots.Where(files.DirectoryExists).SelectMany(root => Projects(root, string.Empty)).ToList();
        var references = StartReferences.Read(paths, files, settings.ReferenceFileMaxBytes);
        var use = UseNow();
        var units = projects.GroupBy(p => p.Tree, StringComparer.Ordinal).SelectMany(tree => Judge(tree.Key, [.. tree], references, use)).ToList();
        return new BuildOutputFindings(units, use, _cut);
    }

    public FolderUse UseNow() => FolderUse.Scan(paths, files, settings.ProcessScan, cancellationToken);

    /// <summary>The project as it is on disk now.</summary>
    public BuildUnit Read(string project) => new(project, Inventory(project, "bin"), Inventory(project, "obj"));

    private BuildInventory? Inventory(string project, string name)
    {
        var folder = project + "/" + name;
        return files.ListEntries(project).Any(e => e.Name == name) ? folders.Inventory(folder, settings.ScanMaxEntries, cancellationToken) : null;
    }

    /// <summary>The projects below <paramref name="folder"/>. Folders whose name begins with a dot, packages and build output are not entered.</summary>
    private IEnumerable<BuildProject> Projects(string folder, string tree)
    {
        if (OutOfBounds())
        {
            return [];
        }

        var entries = files.ListEntries(folder);
        _entries += entries.Count;
        var here = entries.Any(e => e.Name == ".git" && e.Kind != EntryKind.Link) ? folder : tree;
        var own = here.Length > 0 && entries.Any(IsProjectFile) && entries.Any(e => e.Kind == EntryKind.Directory && Output.Contains(e.Name)) ? new[] { new BuildProject(folder, here) } : [];
        return own.Concat(entries.Where(IsEntered).SelectMany(e => Projects(folder + "/" + e.Name, here)).ToList());
    }

    private bool IsProjectFile(FileEntry entry) => entry.Kind == EntryKind.File && settings.ProjectExtensions.Contains(Path.GetExtension(entry.Name), StringComparer.OrdinalIgnoreCase);

    private static bool IsEntered(FileEntry entry) => entry.Kind == EntryKind.Directory && !entry.Name.StartsWith('.') && entry.Name != "node_modules" && !Output.Contains(entry.Name);

    private bool OutOfBounds()
    {
        cancellationToken.ThrowIfCancellationRequested();
        _cut |= _watch.Elapsed > settings.ScanTime || _entries > settings.ScanMaxEntries;
        return _cut;
    }

    private IEnumerable<JudgedUnit> Judge(string tree, IReadOnlyList<BuildProject> projects, StartReferences references, FolderUse use)
    {
        var units = projects.TakeWhile(_ => !OutOfBounds()).Select(p => Counted(Read(p.Folder))).ToList();
        var early = units.Select(u => new JudgedUnit(u, EarlyReason(u, references, use))).ToList();
        var open = early.Where(u => u.Kept.Length == 0).Select(u => u.Unit).ToList();
        return early.Where(u => u.Kept.Length > 0).Concat(open.Count == 0 ? [] : Prove(tree, open));
    }

    private BuildUnit Counted(BuildUnit unit)
    {
        _entries += unit.Folders.Sum(f => f.Inventory.Entries.Count);
        return unit;
    }

    private string EarlyReason(BuildUnit unit, StartReferences references, FolderUse use) =>
        unit.Folders.Any(f => f.Inventory.Problem.Length > 0) ? KeepReasons.Unreadable
        : now - unit.Newest < settings.OlderThan ? KeepReasons.Young
        : !references.Complete ? KeepReasons.ReferencesUnknown
        : references.Name(paths.ToDistro(unit.Project)) ? KeepReasons.Named
        : UseReason(unit.Project, use);

    /// <summary>Why the processes keep a project's folders; empty when they do not.</summary>
    public string UseReason(string project, FolderUse use) =>
        !use.Complete ? KeepReasons.ProcessesUnknown
        : Output.Any(name => use.Holds(paths.ToDistro(project) + "/" + name)) ? KeepReasons.InUse
        : string.Empty;

    private IEnumerable<JudgedUnit> Prove(string tree, IReadOnlyList<BuildUnit> units)
    {
        string NameOf(BuildUnit unit, string folder) => (unit.Project + "/" + folder + "/")[(tree.Length + 1)..];
        var answer = LinuxGit.Ask(git, settings.Git, tree, [.. units.SelectMany(u => u.Folders.Select(f => NameOf(u, f.Name)))], cancellationToken);
        var tracked = answer.Tracked.ToLookup(p => p[(p.LastIndexOf('/') + 1)..], StringComparer.Ordinal);
        foreach (var unit in units.TakeWhile(_ => !OutOfBounds()))
        {
            var names = unit.Folders.Select(f => NameOf(unit, f.Name)).ToList();
            var kept = answer.Problem.Length > 0 ? answer.Problem
                : answer.Tracked.Any(t => names.Any(n => t.StartsWith(n, StringComparison.Ordinal) || t + "/" == n)) ? KeepReasons.Tracked
                : !names.All(answer.Ignored.Contains) ? KeepReasons.NotIgnored
                : BuildProof.Problem(unit, Recorded(unit), settings.Skew, new ProofQuestions(folders.IsElf, (path, entry, withSources) => HasCopy(tree, tracked, path, entry, withSources)));
            yield return new JudgedUnit(unit, kept);
        }
    }

    private bool HasCopy(string tree, ILookup<string, string> tracked, string path, BuildEntry entry, bool withSources)
    {
        var name = Path.GetFileName(path);
        var sources = withSources ? tracked[name].Select(t => tree + "/" + t) : [];
        return sources.Concat(_copies.Of(name, entry.Length)).Any(copy => folders.SameBytes(path, copy));
    }

    /// <summary>The paths that the SDK's records in <c>obj</c> name, as this process sees them.</summary>
    private HashSet<string> Recorded(BuildUnit unit) =>
    [
        .. (unit.Obj?.Entries ?? []).Where(e => e.Path.EndsWith(BuildProof.RecordSuffix, StringComparison.Ordinal))
            .Select(e => files.ReadRegularFile(unit.Project + "/obj/" + e.Path, settings.ReferenceFileMaxBytes))
            .OfType<FileReadResult.Content>()
            .SelectMany(c => Encoding.UTF8.GetString(c.Bytes).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Where(line => line.StartsWith('/'))
            .Select(paths.DistroPath),
    ];
}
