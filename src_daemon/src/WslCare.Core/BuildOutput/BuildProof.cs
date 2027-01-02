using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using WslCare.Core.Files;

namespace WslCare.Core.BuildOutput;

/// <summary>What the proof asks about a file on disk.</summary>
/// <param name="HasCopy">Whether the package cache or an installed SDK holds the same bytes under the same name; for a file that is not compiled also the files git tracks.</param>
public sealed record ProofQuestions(Func<string, bool> IsElf, Func<string, BuildEntry, bool, bool> HasCopy);

/// <summary>One project folder with its <c>bin</c> and <c>obj</c> as they are now; a missing one has no entries.</summary>
/// <param name="ProjectFiles">The names of the project files in it, such as <c>App.csproj</c>: the SDK names its own files after them.</param>
public sealed record BuildUnit(BuildProject Place, IReadOnlyList<string> ProjectFiles, BuildInventory? Bin, BuildInventory? Obj)
{
    public string Project => Place.Folder;

    public IEnumerable<(string Name, BuildInventory Inventory)> Folders =>
        new (string, BuildInventory?)[] { ("bin", Bin), ("obj", Obj) }.Where(f => f.Item2 is not null).Select(f => (f.Item1, f.Item2!));

    public IEnumerable<BuildEntry> Files => Folders.SelectMany(f => f.Inventory.Entries).Where(e => !e.IsFolder);

    /// <summary>The SDK's records of this project's builds in <c>obj</c>: named after the project file.</summary>
    public IEnumerable<BuildEntry> Records => (Obj?.Entries ?? []).Where(e => !e.IsFolder && ProjectFiles.Any(file => Path.GetFileName(e.Path) == file + BuildProof.RecordSuffix));

    /// <summary>The files that show an <c>obj</c> folder to be the SDK's: the records of builds, and the result of a package restore.</summary>
    public IEnumerable<BuildEntry> SdkMarks => Records.Concat((Obj?.Entries ?? []).Where(e => !e.IsFolder && e.Path == BuildProof.RestoreResult));

    public long Bytes => Files.Sum(e => e.Length);

    /// <summary>The newest file of both folders; the distant past when there is none.</summary>
    public DateTimeOffset Newest => Files.Select(e => e.NewestUtc).DefaultIfEmpty(DateTimeOffset.MinValue).Max();

    /// <summary>One text for both folders and everything in them: two are equal when every entry has the same name, size, times and identity.</summary>
    public string Fingerprint()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (name, inventory) in Folders)
        {
            hash.AppendData(Encoding.UTF8.GetBytes($"{name}\0{inventory.Folder}\0"));
            foreach (var entry in inventory.Entries.OrderBy(e => e.Path, StringComparer.Ordinal))
            {
                hash.AppendData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{entry.Path}\0{entry.IsFolder}\0{entry.Length}\0{entry.LastWriteUtc.Ticks}\0{entry.NewestUtc.Ticks}\0{entry.Identity}\0")));
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }
}

/// <summary>When the build of one configuration last wrote something: the newest write, and the newest write or creation, of its folder in <c>obj</c>.</summary>
/// <remarks>Not the time of the record itself: the SDK leaves the record alone when a later build writes the same list of files.</remarks>
public readonly record struct BuildTime(DateTimeOffset Write, DateTimeOffset Newest)
{
    public BuildTime Later(BuildTime other) => new(Write > other.Write ? Write : other.Write, Newest > other.Newest ? Newest : other.Newest);

    public bool Covers(BuildEntry entry, TimeSpan skew) => entry.LastWriteUtc <= Write + skew && entry.NewestUtc <= Newest + skew;
}

/// <summary>
/// A24's proof (#241): every file in a project's <c>bin</c> and <c>obj</c> is one that a build writes again. It is one of these:
/// <list type="bullet">
/// <item>the SDK's own record of a build names it (<c>*.FileListAbsolute.txt</c>) and it is not later than that configuration's build. In <c>bin</c>
/// this is enough only for a compiled file and for the SDK's manifests of a library beside it: another text there may have been edited;</item>
/// <item>in <c>obj</c>, a name that only the SDK gives and does not record: a closed list, most of it after the name of the project;</item>
/// <item>the same bytes as a file of that name in the package cache or an SDK, or — when it is not compiled — as a file git tracks.</item>
/// </list>
/// </summary>
/// <remarks>What this does not see: an edit of a file that only a build writes, when it was made in <c>obj</c> or before the last write of the same
/// configuration. The next build writes over such a file anyway.</remarks>
public static partial class BuildProof
{
    public const string RecordSuffix = ".FileListAbsolute.txt";
    public const string RestoreResult = "project.assets.json";

    private static readonly string[] Compiled = [".dll", ".exe", ".pdb", ".dbg", ".so", ".dylib", ".a", ".o", ".lib"];
    private static readonly string[] NeverExtensions = [".db", ".sqlite", ".sqlite3", ".db-wal", ".db-shm", ".mdf", ".ldf", ".pfx", ".p12", ".snk", ".key", ".pem"];

    /// <summary>What the SDK writes beside a library <c>App.dll</c> as <c>App</c> and one of these. The SDK copies the dependencies of a referenced project without a line in the record.</summary>
    private const string Dependencies = ".deps.json";
    private static readonly string[] Manifests = [Dependencies, ".runtimeconfig.json", ".runtimeconfig.dev.json", ".staticwebassets.runtime.json", ".staticwebassets.endpoints.json"];
    private const string TestManifest = "MvcTestingAppManifest.json";

    private static readonly string[] Texts = [".json", ".js", ".ts", ".css", ".html", ".xml", ".txt", ".md", ".config", ".cs", ".yml", ".yaml", ".sh", ".py", ".sql", ".log", ".ini", ".props", ".targets"];

    /// <summary>What a package restore writes directly in <c>obj</c>: whole names, and endings after the name of the project file.</summary>
    private static readonly string[] Restored = [RestoreResult, "project.packagespec.json", "project.nuget.cache"];
    private static readonly string[] RestoredAfterFile = [".nuget.dgspec.json", ".nuget.g.props", ".nuget.g.targets"];

    /// <summary>What a build, or an editor that only asks the project, writes in a folder of <c>obj</c> without a line in the record: whole names, endings after the
    /// name of the project, and endings after the name of its file.</summary>
    private static readonly string[] Unrecorded = ["rbcswa.dswa.cache.json", "rjimswa.dswa.cache.json", "rjsmcshtml.dswa.cache.json", "rjsmrazor.dswa.cache.json", "rpswa.dswa.cache.json"];
    private static readonly string[] UnrecordedAfterProject =
    [
        ".assets.cache", ".GlobalUsings.g.cs", ".AssemblyInfo.cs", ".AssemblyInfo.vb", ".AssemblyInfo.fs", ".AssemblyInfoInputs.cache", ".GeneratedMSBuildEditorConfig.editorconfig", ".genruntimeconfig.cache",
        ".ilc.rsp", ".exports",
    ];
    private static readonly string[] UnrecordedAfterFile = [RecordSuffix, ".AssemblyReference.cache", ".CoreCompileInputs.cache", ".Up2Date", ".CopyComplete"];

    /// <summary>Why <paramref name="unit"/> is not wholly what a build writes again — one of <see cref="KeepReasons"/>, or empty.</summary>
    /// <param name="recorded">The full paths that the SDK's records of this project name, each with the time of its build.</param>
    /// <param name="skew">How much later than the newest write in <c>obj</c> the last copy of a build may have been made.</param>
    public static string Problem(BuildUnit unit, IReadOnlyDictionary<string, BuildTime> recorded, TimeSpan skew, ProofQuestions ask)
    {
        if (unit.Folders.Any(f => f.Inventory.Problem.Length > 0))
        {
            return KeepReasons.Unreadable;
        }

        if (ShapeProblem(unit) is { Length: > 0 } shape)
        {
            return shape;
        }

        var proof = new Proof(unit, recorded, skew, ask);
        return !unit.SdkMarks.Any() ? KeepReasons.NoRecord
            : unit.Folders.All(f => f.Inventory.Entries.Where(e => !e.IsFolder).All(e => proof.Holds(f.Name, e))) ? string.Empty
            : KeepReasons.Unproven;
    }

    private static string ShapeProblem(BuildUnit unit)
    {
        var all = unit.Folders.SelectMany(f => f.Inventory.Entries.Select(e => (f.Name, Entry: e, File: NameOf(e.Path)))).ToList();
        return all.Any(e => e.File == ".git") ? KeepReasons.NestedGit
            : all.Any(e => e.Entry.IsFolder && e.File.Equals("publish", StringComparison.OrdinalIgnoreCase)) ? KeepReasons.Publish
            : all.Any(e => !e.Entry.IsFolder && IsNever(e.File)) ? KeepReasons.NeverFile
            : all.Any(e => !e.Entry.IsFolder && e.Name == "bin" && !e.Entry.Path.Contains('/')) ? KeepReasons.DirectFile
            : string.Empty;
    }

    private static bool IsNever(string name) =>
        NeverExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase)
        || name.Equals(".env", StringComparison.OrdinalIgnoreCase) || name.StartsWith(".env.", StringComparison.OrdinalIgnoreCase);

    private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    [GeneratedRegex(@"^\.NET(CoreApp|Standard|Framework),Version=v[0-9.]+\.AssemblyAttributes\.(cs|vb|fs)$", RegexOptions.CultureInvariant)]
    private static partial Regex TargetFramework();

    /// <summary>The folder a path of an inventory is in, with its closing slash; empty for the top.</summary>
    public static string FolderOf(string path) => path[..(path.LastIndexOf('/') + 1)];

    private sealed class Proof(BuildUnit unit, IReadOnlyDictionary<string, BuildTime> recorded, TimeSpan skew, ProofQuestions ask)
    {
        private readonly HashSet<string> _builds = [.. unit.Records.Select(e => FolderOf(e.Path))];

        public bool Holds(string folder, BuildEntry entry)
        {
            var path = $"{unit.Project}/{folder}/{entry.Path}";
            if (folder == "obj")
            {
                return WrittenByTheBuild(path, entry) || IsUnrecorded(entry.Path) || ask.HasCopy(path, entry, !IsCompiled(path, entry.Path));
            }

            var compiled = IsCompiled(path, entry.Path);
            return ((compiled || NameOf(path) == TestManifest) && WrittenByTheBuild(path, entry)) || IsManifest(path, entry) || ask.HasCopy(path, entry, !compiled);
        }

        /// <summary>The manifest of a library that the record names.</summary>
        private bool IsManifest(string path, BuildEntry entry) =>
            Manifests.Where(m => path.EndsWith(m, StringComparison.OrdinalIgnoreCase)).Any(m => recorded.TryGetValue(path[..^m.Length] + ".dll", out var built) && built.Covers(entry, skew) && (m == Dependencies || recorded.ContainsKey(path)));

        /// <summary>By its extension, or — a Linux program is named as its project, <c>App.Tests</c> — by its first bytes.</summary>
        private bool IsCompiled(string path, string name) => Is(Compiled, name) || (!Is(Texts, name) && ask.IsElf(path));

        private static bool Is(string[] extensions, string name) => extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

        /// <summary>A name of the closed lists, or the SDK's own start program, which it copies beside the record under this name.</summary>
        private bool IsUnrecorded(string path)
        {
            var (folder, name) = (FolderOf(path), NameOf(path));
            bool After(string[] endings, Func<string, string> stem) => unit.ProjectFiles.Any(file => endings.Any(e => name == stem(file) + e));
            return folder.Length == 0 ? Restored.Contains(name) || After([.. RestoredAfterFile, RecordSuffix], file => file)
                : Unrecorded.Contains(name) || After(UnrecordedAfterProject, file => Path.GetFileNameWithoutExtension(file)) || After(UnrecordedAfterFile, file => file)
                    || TargetFramework().IsMatch(name)
                    || (name is "apphost" or "apphost.exe" or "singlefilehost" or "singlefilehost.exe" && _builds.Contains(folder));
        }

        private bool WrittenByTheBuild(string path, BuildEntry entry) => recorded.TryGetValue(path, out var built) && built.Covers(entry, skew);
    }
}
