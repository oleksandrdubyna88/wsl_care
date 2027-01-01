using WslCare.Core.Files;

namespace WslCare.Core.BuildOutput;

/// <summary>Where a build takes files from besides the sources: the package cache and the installed SDKs, by file name. Read once per run, and
/// only when a file needs it.</summary>
public sealed class SpareCopies(IReadOnlyList<string> folders, IFileSystem files, TreeLimits limits, CancellationToken cancellationToken)
{
    private readonly Lazy<ILookup<string, TreeFile>> _byName = new(() => folders
        .Select(folder => files.WalkTree(folder, limits, TreeRules.All with { ListFiles = true }, cancellationToken))
        .OfType<TreeMeasure.Measured>()
        .SelectMany(m => m.Listed)
        .ToLookup(f => Path.GetFileName(f.Path), StringComparer.Ordinal));

    public IEnumerable<string> Of(string name, long length) => _byName.Value[name].Where(f => f.Length == length).Select(f => f.Path);
}
