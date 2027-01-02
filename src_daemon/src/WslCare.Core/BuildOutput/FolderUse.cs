using System.Diagnostics;
using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Files;
using WslCare.Core.Hosting;

namespace WslCare.Core.BuildOutput;

/// <summary>The paths below the repositories that processes use now: their program, working directory, open files, mapped files and the words of their command line.</summary>
/// <param name="Complete">Every process was reached in time and this one could be read; otherwise nothing may be removed.</param>
/// <param name="Unreadable">Processes of this account that hide a part of this. They are counted and shown and keep nothing: some always run.
/// Their command line can still be read.</param>
public sealed record FolderUse(IReadOnlyList<string> Paths, bool Complete, int Unreadable)
{
    public bool Holds(string folder) => Paths.Any(p => p.StartsWith(folder, StringComparison.Ordinal) && (p.Length == folder.Length || p[folder.Length] == '/'));

    public static FolderUse Scan(LinuxHostPaths paths, IFileSystem files, TimeSpan ceiling, CancellationToken cancellationToken)
    {
        var roots = paths.GitRoots.Select(r => paths.ToDistro(r) + "/").ToList();
        var (found, unreadable, watch) = (new HashSet<string>(StringComparer.Ordinal), 0, Stopwatch.StartNew());
        foreach (var process in files.ListDirectories(paths.ProcRoot).Where(d => Path.GetFileName(d).All(char.IsAsciiDigit)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (watch.Elapsed > ceiling)
            {
                return new FolderUse([.. found], false, unreadable);
            }

            var (used, hidden) = Used(files, process);
            unreadable += hidden && IsMine(files, process) ? 1 : 0;
            found.UnionWith(used.Where(u => roots.Any(r => u.StartsWith(r, StringComparison.Ordinal))));
        }

        return new FolderUse([.. found], files.ReadLink(Path.Combine(paths.ProcRoot, "self", "cwd")) is LinkReadResult.Target, unreadable);
    }

    private static (List<string> Paths, bool Hidden) Used(IFileSystem files, string process)
    {
        var fixedLinks = new[] { "exe", "cwd", "root" }.Select(name => files.ReadLink(Path.Combine(process, name))).ToList();
        var open = files.ListEntries(Path.Combine(process, "fd")).Where(e => e.Kind == EntryKind.Link).Select(e => files.ReadLink(Path.Combine(process, "fd", e.Name)));
        var maps = ProcText.Read(files, Path.Combine(process, "maps")).Map(Mapped);
        var words = ProcText.Read(files, Path.Combine(process, "cmdline")).Map(c => c.Split('\0')).ValueOr([]);
        return (
            [.. fixedLinks.Concat(open).OfType<LinkReadResult.Target>().Select(t => t.Path), .. maps.ValueOr([]), .. words],
            fixedLinks.Any(l => l is not LinkReadResult.Target) || maps is not Reading<IReadOnlyList<string>>.Available);
    }

    /// <summary>The files of a <c>maps</c> text: the path is what follows the fifth column.</summary>
    private static IReadOnlyList<string> Mapped(string maps) =>
        [.. maps.Split('\n').Select(line => line.IndexOf('/') is var at and >= 0 ? line[at..] : string.Empty).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal)];

    private static bool IsMine(IFileSystem files, string process) =>
        ProcText.Read(files, Path.Combine(process, "status")).Map(s => OwnerOf(s) == RegularFiles.EffectiveUid().ToString(CultureInfo.InvariantCulture)).ValueOr(false);

    /// <summary>The EFFECTIVE owner: a program that runs as root for the account is not its own.</summary>
    private static string OwnerOf(string status) =>
        status.Split('\n').FirstOrDefault(l => l.StartsWith("Uid:", StringComparison.Ordinal))?.Split('\t', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(2) ?? string.Empty;
}
