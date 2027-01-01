using WslCare.Core.Files;

namespace WslCare.Core.BuildOutput;

/// <summary>What the proof asks about a file on disk.</summary>
/// <param name="HasCopy">Whether the package cache or an installed SDK holds the same bytes under the same name; for a file that is not compiled also the files git tracks.</param>
public sealed record ProofQuestions(Func<string, bool> IsElf, Func<string, BuildEntry, bool, bool> HasCopy);

/// <summary>One project folder with its <c>bin</c> and <c>obj</c> as they are now; a missing one has no entries.</summary>
public sealed record BuildUnit(string Project, BuildInventory? Bin, BuildInventory? Obj)
{
    public IEnumerable<(string Name, BuildInventory Inventory)> Folders =>
        new (string, BuildInventory?)[] { ("bin", Bin), ("obj", Obj) }.Where(f => f.Item2 is not null).Select(f => (f.Item1, f.Item2!));

    public IEnumerable<BuildEntry> Files => Folders.SelectMany(f => f.Inventory.Entries).Where(e => !e.IsFolder);

    public long Bytes => Files.Sum(e => e.Length);

    /// <summary>The newest file of both folders; the distant past when there is none.</summary>
    public DateTimeOffset Newest => Files.Select(e => e.NewestUtc).DefaultIfEmpty(DateTimeOffset.MinValue).Max();
}

/// <summary>
/// A24's proof (#241): every file in a project's <c>bin</c> and <c>obj</c> is one that a build writes again. A name proves nothing for a
/// compiled file, since a person may have put the only copy of a library there: the SDK's own record of the build must name it
/// (<c>*.FileListAbsolute.txt</c>) and it must not be newer than that build, or the package cache or an SDK holds the same bytes. A text
/// that the record names may have been edited, so it needs the same bytes in a tracked file or a package.
/// </summary>
/// <remarks>Measured on a machine with 1,807 old <c>bin</c> folders (257 GB): the extensions alone would have taken 242 GB, this proves
/// about 220 GB, and what it keeps are libraries, logs and test results that no record names.</remarks>
public static class BuildProof
{
    public const string RecordSuffix = ".FileListAbsolute.txt";

    private static readonly string[] Compiled = [".dll", ".exe", ".pdb", ".dbg", ".so", ".dylib", ".a", ".o", ".lib"];
    private static readonly string[] NeverExtensions = [".db", ".sqlite", ".sqlite3", ".db-wal", ".db-shm", ".mdf", ".ldf", ".pfx", ".p12", ".snk", ".key", ".pem"];
    private static readonly string[] Generated = [".runtimeconfig.json", ".runtimeconfig.dev.json", ".staticwebassets.runtime.json", ".staticwebassets.endpoints.json", ".sourcelink.json", "MvcTestingAppManifest.json"];
    private static readonly string[] Texts = [".json", ".js", ".ts", ".css", ".html", ".xml", ".txt", ".md", ".config", ".cs", ".yml", ".yaml", ".sh", ".py", ".sql", ".log", ".ini", ".props", ".targets"];

    /// <summary>What the SDK writes below <c>obj</c> besides compiled files.</summary>
    private static readonly string[] Intermediate =
    [
        "", ".cs", ".vb", ".fs", ".json", ".txt", ".xml", ".cache", ".props", ".targets", ".editorconfig", ".resources", ".rsp", ".lref", ".up2date", ".html", ".js", ".css", ".map", ".gz", ".br",
        ".razor", ".cshtml", ".nuspec", ".nupkg", ".config", ".exports", ".def", ".ilk", ".tlog", ".stamp", ".manifest", ".res", ".baml", ".ico", ".dgml", ".xaml", ".binlog", ".rc", ".complete",
    ];

    /// <summary>Why <paramref name="unit"/> is not wholly what a build writes again — one of <see cref="KeepReasons"/>, or empty.</summary>
    /// <param name="recorded">The full paths that the SDK's records of this project name.</param>
    /// <param name="skew">How much later than the newest file in <c>obj</c> the last copy of a build may have been written.</param>
    public static string Problem(BuildUnit unit, IReadOnlySet<string> recorded, TimeSpan skew, ProofQuestions ask)
    {
        if (unit.Folders.Any(f => f.Inventory.Problem.Length > 0))
        {
            return KeepReasons.Unreadable;
        }

        if (ShapeProblem(unit) is { Length: > 0 } shape)
        {
            return shape;
        }

        var built = (unit.Obj?.Entries ?? []).Where(e => !e.IsFolder).Select(e => e.LastWriteUtc).DefaultIfEmpty(DateTimeOffset.MinValue).Max() + skew;
        var proof = new Proof(unit, recorded, built, ask);
        return unit.Obj is null || !unit.Obj.Entries.Any(e => IsSdkMark(e.Path)) ? KeepReasons.NoRecord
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

    /// <summary>A file that shows an <c>obj</c> folder to be the SDK's: its record of a build, or the result of a package restore.</summary>
    private static bool IsSdkMark(string path) => path.EndsWith(RecordSuffix, StringComparison.Ordinal) || path == "project.assets.json";

    private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    private sealed class Proof(BuildUnit unit, IReadOnlySet<string> recorded, DateTimeOffset built, ProofQuestions ask)
    {
        public bool Holds(string folder, BuildEntry entry)
        {
            var path = $"{unit.Project}/{folder}/{entry.Path}";
            var compiled = IsCompiled(path, entry.Path);
            return (compiled || IsGenerated(path, entry.Path) ? WrittenByTheBuild(path, entry) : folder == "obj" && Is(Intermediate, entry.Path))
                || ask.HasCopy(path, entry, !compiled);
        }

        /// <summary>By its extension, or — a Linux program is named as its project, <c>App.Tests</c> — by its first bytes.</summary>
        private bool IsCompiled(string path, string name) => Is(Compiled, name) || (!Is(Texts, name) && ask.IsElf(path));

        private static bool Is(string[] extensions, string name) => extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

        /// <summary>A name only the SDK gives: the record names it, or — the <c>.deps.json</c> of a referenced project is copied without a
        /// line of its own — names the library it belongs to.</summary>
        private bool IsGenerated(string path, string name) =>
            Generated.Any(g => name.EndsWith(g, StringComparison.OrdinalIgnoreCase)) || IsDependencies(path);

        /// <summary>The SDK's own start program, which it copies into <c>obj</c> under this name and does not record.</summary>
        private bool IsProgramStart(string path) =>
            path.StartsWith(unit.Project + "/obj/", StringComparison.Ordinal) && Path.GetFileName(path) is ("apphost" or "apphost.exe" or "singlefilehost" or "singlefilehost.exe");

        private static bool IsDependencies(string path) => path.EndsWith(Dependencies, StringComparison.OrdinalIgnoreCase);

        private const string Dependencies = ".deps.json";

        private bool WrittenByTheBuild(string path, BuildEntry entry) =>
            entry.NewestUtc <= built && (recorded.Contains(path) || IsProgramStart(path) || (IsDependencies(path) && recorded.Contains(path[..^Dependencies.Length] + ".dll")));
    }
}
