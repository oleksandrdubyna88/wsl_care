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
        new(unit.Place, unit.Bytes, unit.Files.Count(), unit.Newest, kept.Length == 0 ? unit.Fingerprint() : string.Empty, kept);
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
public sealed class BuildOutputScan(LinuxHostPaths paths, IFileSystem files, IBuildFolderFiles folders, ICommandRunner git, BuildOutputSettings settings, DateTimeOffset now)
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
        () => _stoppedBy = _watch.Elapsed >= settings.ScanTime ? ConfigKeys.BuildOutput.ScanMaxSeconds.Name : ConfigKeys.BuildOutput.ScanMaxEntries.Name);

    /// <summary>Looks for the projects, for at most half of the time, and then judges those it found: what a limit ends still has an answer.</summary>
    public BuildOutputFindings Run(CancellationToken cancellationToken)
    {
        using var time = new CancellationTokenSource(settings.ScanTime);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(time.Token, cancellationToken);

        // Until the projects are found no process is looked at, and that lets nothing go.
        var (units, around) = (new List<JudgedUnit>(), new Surroundings(StartReferences.Read(paths, files, settings.ReferenceFileMaxBytes), new FolderUse([], false, 0)));
        try
        {
            var projects = paths.GitRoots.Where(files.DirectoryExists).SelectMany(root => Projects(root, string.Empty, stop.Token)).ToList();
            around = LookAround(stop.Token);
            units.AddRange(projects.GroupBy(p => p.Tree, StringComparer.Ordinal).SelectMany(tree => Judged(tree.Key, [.. tree], around, stop.Token)));
        }
        catch (OperationCanceledException) when (time.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            _stoppedBy = ConfigKeys.BuildOutput.ScanMaxSeconds.Name;
        }

        return new BuildOutputFindings(units, around, _stoppedBy);
    }

    /// <summary>The project as it is now, when the same judgement, with git asked again, still lets it go and nothing in it changed; otherwise null.</summary>
    public BuildUnit? Again(JudgedUnit judged, Surroundings around, CancellationToken cancellationToken)
    {
        var (place, unit) = (judged.Project, Read(judged.Project, cancellationToken));
        return Kept(unit, around, () => new TrackedFiles(Ask(place.Tree, [place], cancellationToken)), cancellationToken).Length == 0 && unit.Fingerprint() == judged.Fingerprint ? unit : null;
    }

    public Surroundings LookAround(CancellationToken cancellationToken) =>
        new(StartReferences.Read(paths, files, settings.ReferenceFileMaxBytes), FolderUse.Scan(paths, files, settings.ProcessScan, cancellationToken));

    /// <summary>The projects of one working tree, one after the other, so that the files of only one are held. git is asked once, when the first of them needs it.</summary>
    private IEnumerable<JudgedUnit> Judged(string tree, IReadOnlyList<BuildProject> projects, Surroundings around, CancellationToken cancellationToken)
    {
        var answer = new Lazy<TrackedFiles>(() => new TrackedFiles(Ask(tree, projects, cancellationToken)));
        foreach (var project in projects.TakeWhile(_ => !IsOver(_judged, settings.ScanTime, cancellationToken)))
        {
            var unit = Read(project, cancellationToken);
            yield return JudgedUnit.Of(unit, Kept(unit, around, () => answer.Value, cancellationToken));
        }
    }

    private TreeAnswer Ask(string tree, IReadOnlyList<BuildProject> projects, CancellationToken cancellationToken) =>
        LinuxGit.Ask(git, settings.Git, tree, [.. projects.SelectMany(p => Output.Select(name => NameIn(p, name)))], cancellationToken);

    /// <summary>A project's <c>bin/</c> or <c>obj/</c> as git names it.</summary>
    private static string NameIn(BuildProject project, string folder) => (project.Folder + "/" + folder + "/")[(project.Tree.Length + 1)..];

    private BuildUnit Read(BuildProject project, CancellationToken cancellationToken)
    {
        var entries = files.ListEntries(project.Folder);
        BuildInventory? Inventory(string name) => entries.Any(e => e.Name == name) ? folders.Inventory(project.Folder + "/" + name, settings.ScanMaxEntries, cancellationToken) : null;
        var unit = new BuildUnit(project, [.. entries.Where(IsProjectFile).Select(e => e.Name)], Inventory("bin"), Inventory("obj"));
        _judged += unit.Folders.Sum(f => f.Inventory.Entries.Count);
        return unit;
    }

    /// <summary>The projects below <paramref name="folder"/>. Folders whose name begins with a dot, packages and build output are not entered.</summary>
    private IEnumerable<BuildProject> Projects(string folder, string tree, CancellationToken cancellationToken)
    {
        if (IsOver(_searched, settings.ScanTime / 2, cancellationToken))
        {
            return [];
        }

        var entries = files.ListEntries(folder);
        _searched += entries.Count;
        var here = entries.Any(e => e.Name == ".git" && e.Kind != EntryKind.Link) ? folder : tree;
        var own = here.Length > 0 && entries.Any(IsProjectFile) && entries.Any(e => e.Kind == EntryKind.Directory && Output.Contains(e.Name)) ? new[] { new BuildProject(folder, here) } : [];
        return own.Concat(entries.Where(IsEntered).SelectMany(e => Projects(folder + "/" + e.Name, here, cancellationToken)).ToList());
    }

    private bool IsProjectFile(FileEntry entry) => entry.Kind == EntryKind.File && settings.ProjectExtensions.Contains(Path.GetExtension(entry.Name), StringComparer.OrdinalIgnoreCase);

    private static bool IsEntered(FileEntry entry) => entry.Kind == EntryKind.Directory && !entry.Name.StartsWith('.') && entry.Name != "node_modules" && !Output.Contains(entry.Name);

    /// <summary>Whether a pass has used up its entries or its time; the limit is then named in the answer.</summary>
    private bool IsOver(int entries, TimeSpan time, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var limit = _watch.Elapsed > time ? ConfigKeys.BuildOutput.ScanMaxSeconds.Name : entries > settings.ScanMaxEntries ? ConfigKeys.BuildOutput.ScanMaxEntries.Name : string.Empty;
        _stoppedBy = limit.Length > 0 ? limit : _stoppedBy;
        return limit.Length > 0;
    }

    /// <summary>Why a project stays, the cheap questions first; empty when it may go.</summary>
    private string Kept(BuildUnit unit, Surroundings around, Func<TrackedFiles> tracked, CancellationToken cancellationToken) =>
        unit.Folders.Any(f => f.Inventory.Problem.Length > 0) ? KeepReasons.Unreadable
        : now - unit.Newest < settings.OlderThan ? KeepReasons.Young
        : ReasonAround(unit, around) is { Length: > 0 } reason ? reason
        : Proven(unit, tracked(), cancellationToken);

    /// <summary>Why what runs now, or starts later, keeps a project; empty when it does not.</summary>
    public string ReasonAround(BuildUnit unit, Surroundings around) =>
        around.References.Unread.Length > 0 ? KeepReasons.ReferencesUnknown
        : around.References.Name(paths.ToDistro(unit.Project)) ? KeepReasons.Named
        : !around.Use.Complete ? KeepReasons.ProcessesUnknown
        : Output.Any(name => around.Use.Holds(paths.ToDistro(unit.Project) + "/" + name)) ? KeepReasons.InUse
        : string.Empty;

    private string Proven(BuildUnit unit, TrackedFiles tracked, CancellationToken cancellationToken)
    {
        var names = unit.Folders.Select(f => NameIn(unit.Place, f.Name)).ToList();
        return tracked.Answer.Problem.Length > 0 ? tracked.Answer.Problem
            : names.Any(tracked.Above.Contains) ? KeepReasons.Tracked
            : !names.All(tracked.Answer.Ignored.Contains) ? KeepReasons.NotIgnored
            : BuildProof.Problem(unit, Recorded(unit, cancellationToken), settings.Skew, new ProofQuestions(folders.IsElf, (path, entry, withSources) => HasCopy(unit.Place.Tree, tracked, path, entry, withSources, cancellationToken)));
    }

    /// <summary>git's answer about a working tree, ordered for the two questions about it.</summary>
    private sealed class TrackedFiles(TreeAnswer answer)
    {
        public TreeAnswer Answer => answer;

        public ILookup<string, string> ByName { get; } = answer.Tracked.ToLookup(p => p[(p.LastIndexOf('/') + 1)..], StringComparer.Ordinal);

        /// <summary>Each <c>bin/</c> or <c>obj/</c> on the way to a tracked path, itself included: git may track a whole repository under that name.</summary>
        public HashSet<string> Above { get; } = answer.Tracked.SelectMany(OutputFoldersAbove).ToHashSet(StringComparer.Ordinal);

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
    }

    private bool HasCopy(string tree, TrackedFiles tracked, string path, BuildEntry entry, bool withSources, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(path);
        var sources = withSources ? tracked.ByName[name].Select(t => tree + "/" + t) : [];
        return sources.Concat(Copies.Of(name, entry.Length, cancellationToken)).Any(copy => folders.SameBytes(path, copy, cancellationToken));
    }

    /// <summary>The paths that the SDK's records in <c>obj</c> name, as this process sees them, with the last write of the configuration that the record is of.</summary>
    private Dictionary<string, BuildTime> Recorded(BuildUnit unit, CancellationToken cancellationToken)
    {
        var (obj, recorded) = ((unit.Obj?.Entries ?? []).Where(e => !e.IsFolder).ToList(), new Dictionary<string, BuildTime>(StringComparer.Ordinal));
        foreach (var record in unit.Records)
        {
            cancellationToken.ThrowIfCancellationRequested();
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
