using WslCare.Core.Files;

namespace WslCare.Core.BuildOutput;

/// <summary>Where a build takes files from besides the sources: the package cache and the installed SDKs, by file name. Read once per run, and
/// only when a file needs it.</summary>
/// <param name="allowance">What the run has left for the next walk.</param>
/// <param name="cut">Called when a walk ended at that limit: a copy may then be missing here.</param>
public sealed class SpareCopies(IReadOnlyList<string> folders, IFileSystem files, Func<TreeLimits> allowance, Action cut, CancellationToken cancellationToken)
{
    private readonly Lazy<ILookup<string, TreeFile>> _byName = new(() => folders
        .Select(folder => Walk(folder, files, allowance(), cut, cancellationToken))
        .SelectMany(listed => listed)
        .ToLookup(f => Path.GetFileName(f.Path), StringComparer.Ordinal));

    private static IReadOnlyList<TreeFile> Walk(string folder, IFileSystem files, TreeLimits limits, Action cut, CancellationToken cancellationToken)
    {
        if (files.WalkTree(folder, limits, TreeRules.All with { ListFiles = true }, cancellationToken) is not TreeMeasure.Measured measured)
        {
            return [];
        }

        if (!measured.Complete)
        {
            cut();
        }

        return measured.Listed;
    }

    public IEnumerable<string> Of(string name, long length) => _byName.Value[name].Where(f => f.Length == length).Select(f => f.Path);
}
