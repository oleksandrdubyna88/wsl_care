using System.Diagnostics;
using System.Text;

using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Processes;

namespace WslCare.Core.BuildOutput;

/// <summary>A project whose <c>bin</c> and <c>obj</c> may be judged, and the working tree it is in.</summary>
public sealed record BuildProject(string Folder, string Tree);

/// <summary>What the judgement of one project came to. Its list of files is not held: a run may judge a million of them.</summary>
/// <param name="Fingerprint">Of every file and folder as it was judged (<see cref="BuildUnit.Fingerprint"/>).</param>
/// <param name="Kept">Why it stays; empty for one that may go.</param>
public sealed record JudgedUnit(BuildProject Project, long Bytes, int Files, DateTimeOffset Newest, string Fingerprint, string Kept)
{
    public static JudgedUnit Of(BuildUnit unit, string kept) =>
        new(new BuildProject(unit.Project, unit.Tree), unit.Bytes, unit.Files.Count(), unit.Newest, kept.Length == 0 ? unit.Fingerprint() : string.Empty, kept);
}

/// <summary>What may use a build folder now, or start something from it later.</summary>
public sealed record Surroundings(StartReferences References, FolderUse Use);

/// <summary>Everything one run looked at.</summary>
/// <param name="StoppedBy">The configuration key of the limit that ended it; empty when it came to its end. What was not reached is not in
/// <paramref name="Units"/> and is not touched.</param>
public sealed record BuildOutputFindings(IReadOnlyList<JudgedUnit> Units, Surroundings Around, string StoppedBy)
{
    /// <summary>What may go, the largest first.</summary>
    public IReadOnlyList<JudgedUnit> Old { get; } = [.. Units.Where(u => u.Kept.Length == 0).OrderByDescending(u => u.Bytes)];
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
    private SpareCopies? _copies;
    private int _searched;
    private int _judged;
    private string _stoppedBy = string.Empty;

    private SpareCopies Copies => _copies ??= new SpareCopies(
        [.. PackageFolders.Select(f => paths.Rules.Join(paths.Home, f.Split('/'))), .. SdkFolders.Select(paths.DistroPath)],
        files,
        () => new TreeLimits(settings.ScanMaxEntries, settings.ScanTime > _watch.Elapsed ? settings.ScanTime - _watch.Elapsed : TimeSpan.Zero),
        () => _stoppedBy = ConfigKeys.BuildOutput.ScanMaxSeconds.Name,
        cancellationToken);

    /// <summary>Looks for the projects, for at most half of the time, and then judges those it found: a search that a limit ends still has an answer.</summary>
    public BuildOutputFindings Run()
    {
        var projects = paths.GitRoots.Where(files.DirectoryExists).SelectMany(root => Projects(root, string.Empty)).ToList();
        var around = LookAround();
        var units = projects.GroupBy(p => p.Tree, StringComparer.Ordinal).SelectMany(tree => Judge(tree.Key, [.. tree.TakeWhile(_ => !IsJudgingOver()).Select(Read)], around, IsJudgingOver)).ToList();
        return new BuildOutputFindings(units, around, _stoppedBy);
    }

    /// <summary>The project as it is now, when the same judgement, with git asked again, still lets it go and nothing in it changed; otherwise null.</summary>
    public BuildUnit? Again(JudgedUnit judged, Surroundings around)
    {
        var unit = Read(judged.Project);
        return Judge(unit.Tree, [unit], around, () => false).Single() is { Kept.Length: 0 } now && now.Fingerprint == judged.Fingerprint ? unit : null;
    }

    public Surroundings LookAround() => new(StartReferences.Read(paths, files, settings.ReferenceFileMaxBytes), FolderUse.Scan(paths, files, settings.ProcessScan, cancellationToken));

    private BuildUnit Read(BuildProject project)
    {
        var unit = new BuildUnit(project.Folder, project.Tree, Inventory(project.Folder, "bin"), Inventory(project.Folder, "obj"));
        _judged += unit.Folders.Sum(f => f.Inventory.Entries.Count);
        return unit;
    }

    private BuildInventory? Inventory(string project, string name)
    {
        var folder = project + "/" + name;
        return files.ListEntries(project).Any(e => e.Name == name) ? folders.Inventory(folder, settings.ScanMaxEntries, cancellationToken) : null;
    }

    /// <summary>The projects below <paramref name="folder"/>. Folders whose name begins with a dot, packages and build output are not entered.</summary>
    private IEnumerable<BuildProject> Projects(string folder, string tree)
    {
        if (IsOver(_searched, settings.ScanTime / 2))
        {
            return [];
        }

        var entries = files.ListEntries(folder);
        _searched += entries.Count;
        var here = entries.Any(e => e.Name == ".git" && e.Kind != EntryKind.Link) ? folder : tree;
        var own = here.Length > 0 && entries.Any(IsProjectFile) && entries.Any(e => e.Kind == EntryKind.Directory && Output.Contains(e.Name)) ? new[] { new BuildProject(folder, here) } : [];
        return own.Concat(entries.Where(IsEntered).SelectMany(e => Projects(folder + "/" + e.Name, here)).ToList());
    }

    private bool IsProjectFile(FileEntry entry) => entry.Kind == EntryKind.File && settings.ProjectExtensions.Contains(Path.GetExtension(entry.Name), StringComparer.OrdinalIgnoreCase);

    private static bool IsEntered(FileEntry entry) => entry.Kind == EntryKind.Directory && !entry.Name.StartsWith('.') && entry.Name != "node_modules" && !Output.Contains(entry.Name);

    private bool IsJudgingOver() => IsOver(_judged, settings.ScanTime);

    /// <summary>Whether a pass has used up its entries or its time; the limit is then named in the answer.</summary>
    private bool IsOver(int entries, TimeSpan time)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var limit = _watch.Elapsed > time ? ConfigKeys.BuildOutput.ScanMaxSeconds.Name : entries > settings.ScanMaxEntries ? ConfigKeys.BuildOutput.ScanMaxEntries.Name : string.Empty;
        _stoppedBy = limit.Length > 0 ? limit : _stoppedBy;
        return limit.Length > 0;
    }

    private IEnumerable<JudgedUnit> Judge(string tree, IReadOnlyList<BuildUnit> units, Surroundings around, Func<bool> isOver)
    {
        var early = units.Select(u => (Unit: u, Kept: EarlyReason(u, around))).ToList();
        var open = early.Where(u => u.Kept.Length == 0).Select(u => u.Unit).ToList();
        return early.Where(u => u.Kept.Length > 0).Select(u => JudgedUnit.Of(u.Unit, u.Kept)).Concat(open.Count == 0 ? [] : Prove(tree, open, isOver));
    }

    private string EarlyReason(BuildUnit unit, Surroundings around) =>
        unit.Folders.Any(f => f.Inventory.Problem.Length > 0) ? KeepReasons.Unreadable
        : now - unit.Newest < settings.OlderThan ? KeepReasons.Young
        : around.References.Unread.Length > 0 ? KeepReasons.ReferencesUnknown
        : around.References.Name(paths.ToDistro(unit.Project)) ? KeepReasons.Named
        : !around.Use.Complete ? KeepReasons.ProcessesUnknown
        : Output.Any(name => around.Use.Holds(paths.ToDistro(unit.Project) + "/" + name)) ? KeepReasons.InUse
        : string.Empty;

    private IEnumerable<JudgedUnit> Prove(string tree, IReadOnlyList<BuildUnit> units, Func<bool> isOver)
    {
        string NameOf(BuildUnit unit, string folder) => (unit.Project + "/" + folder + "/")[(tree.Length + 1)..];
        var answer = LinuxGit.Ask(git, settings.Git, tree, [.. units.SelectMany(u => u.Folders.Select(f => NameOf(u, f.Name)))], cancellationToken);
        var tracked = answer.Tracked.ToLookup(p => p[(p.LastIndexOf('/') + 1)..], StringComparer.Ordinal);
        var withTracked = answer.Tracked.SelectMany(OutputFoldersAbove).ToHashSet(StringComparer.Ordinal);
        foreach (var unit in units.TakeWhile(_ => !isOver()))
        {
            var names = unit.Folders.Select(f => NameOf(unit, f.Name)).ToList();
            var kept = answer.Problem.Length > 0 ? answer.Problem
                : names.Any(withTracked.Contains) ? KeepReasons.Tracked
                : !names.All(answer.Ignored.Contains) ? KeepReasons.NotIgnored
                : BuildProof.Problem(unit, Recorded(unit), settings.Skew, new ProofQuestions(folders.IsElf, (path, entry, withSources) => HasCopy(tree, tracked, path, entry, withSources)));
            yield return JudgedUnit.Of(unit, kept);
        }
    }

    /// <summary>Each <c>bin/</c> or <c>obj/</c> on the way to a tracked path, itself included: git may track a whole repository under that name.</summary>
    private static IEnumerable<string> OutputFoldersAbove(string tracked)
    {
        var path = tracked + "/";
        for (var (start, end) = (0, path.IndexOf('/', StringComparison.Ordinal)); end >= 0; (start, end) = (end + 1, path.IndexOf('/', end + 1)))
        {
            if (Output.Contains(path[start..end]))
            {
                yield return path[..(end + 1)];
            }
        }
    }

    private bool HasCopy(string tree, ILookup<string, string> tracked, string path, BuildEntry entry, bool withSources)
    {
        var name = Path.GetFileName(path);
        var sources = withSources ? tracked[name].Select(t => tree + "/" + t) : [];
        return sources.Concat(Copies.Of(name, entry.Length)).Any(copy => folders.SameBytes(path, copy));
    }

    /// <summary>The paths that the SDK's records in <c>obj</c> name, as this process sees them, with the last write of the configuration that the record is of.</summary>
    private Dictionary<string, BuildTime> Recorded(BuildUnit unit)
    {
        var (obj, recorded) = ((unit.Obj?.Entries ?? []).Where(e => !e.IsFolder).ToList(), new Dictionary<string, BuildTime>(StringComparer.Ordinal));
        foreach (var record in obj.Where(e => e.Path.EndsWith(BuildProof.RecordSuffix, StringComparison.Ordinal)))
        {
            var built = obj.Where(e => e.Path.StartsWith(BuildProof.FolderOf(record.Path), StringComparison.Ordinal)).Select(e => new BuildTime(e.LastWriteUtc, e.NewestUtc)).Aggregate((a, b) => a.Later(b));
            foreach (var path in Lines(unit.Project + "/obj/" + record.Path))
            {
                recorded[path] = recorded.TryGetValue(path, out var other) ? other.Later(built) : built;
            }
        }

        return recorded;
    }

    private IEnumerable<string> Lines(string record) =>
        files.ReadRegularFile(record, settings.ReferenceFileMaxBytes) is FileReadResult.Content content
            ? Encoding.UTF8.GetString(content.Bytes).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(line => line.StartsWith('/')).Select(paths.DistroPath)
            : [];
}
