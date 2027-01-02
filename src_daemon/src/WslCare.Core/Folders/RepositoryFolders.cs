using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Records;

namespace WslCare.Core.Folders;

/// <summary>
/// The build output of the folders that <c>walk.repositoryFolders</c> names (#256), one row each: a server keeps its repositories
/// outside the homes. For the report only; nothing here is read, moved or deleted, and no cleanup knows these folders.
/// </summary>
/// <remarks>
/// <para>One instance is one measurement. Its clock starts when it is made, and the walk of <c>~/git</c> is on it too: together they
/// take at most the time of one folder (<see cref="FolderSizes.Limits"/>).</para>
/// <para>Each byte counts once. What lies in a folder is judged by real paths, as the distribution spells them, and only a folder that
/// WAS measured can hold another one: <c>~/git</c> may itself be a link, which no walk follows.</para>
/// </remarks>
public sealed class RepositoryFolders(LinuxHostPaths paths, IFileSystem files, TimeProvider clock)
{
    /// <summary>What the id of each named folder's row starts with; the folder follows.</summary>
    public const string RowPrefix = FolderSizes.BuildOutput + ":";

    /// <summary>Enough to learn whether a folder is there and opens.</summary>
    private const int FirstEntry = 1;

    private static readonly TextRule.LinuxFolder Rule = new();

    private readonly long _started = clock.GetTimestamp();
    private readonly List<Root> _measured = [];

    /// <summary>A folder that was walked, by its real path, without <paramref name="Except"/>, which that walk left out.</summary>
    private sealed record Root(string Real, FolderSize Row, string Except = "")
    {
        /// <summary>Whether the walk of this folder met <paramref name="real"/>: it enters no <c>.git</c> and no <c>node_modules</c>.</summary>
        public bool Covers(string real) =>
            PathRules.Linux.IsSameOrUnder(real, Real) && !(Except.Length > 0 && PathRules.Linux.IsSameOrUnder(real, Except)) && !real[Real.Length..].Split('/').Any(FolderSizes.NotBuilt.Contains);
    }

    /// <summary>A named folder: its real path, or the row that says why it is not walked.</summary>
    private sealed record Named(string Path, string Real, FolderSize Row);

    /// <summary>The row of <c>~/git</c>, and one row for each named folder.</summary>
    public IReadOnlyList<FolderSize> Measure(FolderSize git, FolderSize worktrees, IReadOnlyList<string> named, CancellationToken cancellationToken)
    {
        var folders = named.Select(TextRule.LinuxFolder.Named).Distinct(StringComparer.Ordinal).Select(folder => Look(folder, cancellationToken)).ToLookup(f => f.Row.Measured);
        var realGit = folders.Count > 0 ? RealPathOf(git.Path) : string.Empty;
        if (git.Measured && realGit.Length > 0)
        {
            var realWorktrees = realGit + "/" + Path.GetFileName(worktrees.Path);
            _measured.Add(new(realGit, git, realWorktrees));
            _measured.AddRange(worktrees.Measured ? [new Root(realWorktrees, worktrees)] : []);
        }

        // The outer folder first, so that one inside it is known to be counted.
        List<FolderSize> rows = [.. folders[false].Select(f => f.Row), .. folders[true].OrderBy(f => f.Real.Length).Select(f => Walk(f, git.Measured ? realGit : string.Empty, cancellationToken))];
        return [git.Measured || realGit.Length == 0 || Holding(realGit) is not { } holder ? git : In(git, holder), .. rows];
    }

    private FolderSize Walk(Named folder, string git, CancellationToken cancellationToken)
    {
        if (Holding(folder.Real) is { } holder)
        {
            return In(folder.Row, holder);
        }

        var left = FolderSizes.Limits.MaxDuration - clock.GetElapsedTime(_started);
        if (left <= TimeSpan.Zero)
        {
            return Unmeasured(folder.Row, "not measured: the repositories before it used the whole time limit");
        }

        var holdsGit = git.Length > 0 && PathRules.Linux.IsSameOrUnder(git, folder.Real);
        var rules = holdsGit ? FolderSizes.Without(Rules, Path.GetFullPath(folder.Path + git[folder.Real.Length..])) : Rules;
        var row = Sized(folder.Row, files.WalkTree(folder.Path, FolderSizes.Limits with { MaxDuration = left }, rules, cancellationToken));
        if (row.Measured)
        {
            _measured.Add(new(folder.Real, row));
        }

        return holdsGit ? row with { WithoutWorktrees = true } : row;
    }

    /// <summary>The rules of <c>~/git</c>'s row, and a folder that can not be opened is counted instead of passed over in silence.</summary>
    private static TreeRules Rules => new(FolderSizes.BuildFolders, FolderSizes.NotBuilt) { CountDenied = true };

    /// <summary>Opens the folder itself, whatever it lies in, and follows the links on the way to it: one may lead into a system folder.</summary>
    private Named Look(string folder, CancellationToken cancellationToken)
    {
        var path = paths.DistroPath(folder);
        var row = Sized(new FolderSize(RowPrefix + folder, path, 0, 0, true, string.Empty), files.WalkTree(path, FolderSizes.Limits with { MaxEntries = FirstEntry }, Rules, cancellationToken));
        if (!row.Measured)
        {
            return new(path, string.Empty, row);
        }

        var real = RealPathOf(path);
        return real.Length == 0 ? new(path, real, Unmeasured(row, $"{path}: its real place could not be found"))
            : Rule.Problem(real) is { Length: > 0 } problem ? new(path, real, Unmeasured(row, $"{path} is really {real}, which is not measured: {problem}"))
            : new(path, real, row);
    }

    /// <summary>The real path as the distribution spells it; empty when it can not be found.</summary>
    private string RealPathOf(string path) => files.ResolvePath(path) is RealPathResult.Resolved real ? paths.ToDistro(real.Path) : string.Empty;

    private Root? Holding(string real) => _measured.FirstOrDefault(root => root.Covers(real));

    private static FolderSize In(FolderSize row, Root holder) => row with
    {
        Bytes = 0,
        Files = 0,
        Complete = true,
        Denied = null,
        CountedIn = holder.Row.Path,
        Unavailable = holder.Row.Complete ? $"counted in {holder.Row.Path}" : $"a part of {holder.Row.Path}, which was not read to its end",
    };

    private static FolderSize Unmeasured(FolderSize row, string reason) => row with { Bytes = 0, Files = 0, Complete = false, Denied = null, Unavailable = reason };

    private static FolderSize Sized(FolderSize row, TreeMeasure measure) => measure switch
    {
        // Nothing was entered and something was refused: that is the folder itself.
        TreeMeasure.Measured { Denied: > 0, Folders: 0 } => Unmeasured(row, $"{row.Path} could not be read"),
        TreeMeasure.Measured m => row with { Bytes = m.Bytes, Files = m.Files, Complete = m.Complete && m.Denied == 0, Denied = m.Denied > 0 ? m.Denied : null },
        TreeMeasure.Missing => Unmeasured(row, $"{row.Path} does not exist") with { Complete = true },
        TreeMeasure.Unreadable u => Unmeasured(row, u.Reason),
        _ => throw new System.Diagnostics.UnreachableException("TreeMeasure is a closed set"),
    };
}
