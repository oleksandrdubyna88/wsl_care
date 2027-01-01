using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Records;

namespace WslCare.Core.History;

/// <summary>The recorded runs of one machine with their details, wherever they are: on the machine itself, or in the database that
/// collected them (#285). <c>logs</c>, <c>runs</c> and <c>runs show</c> answer in the same form from both.</summary>
public interface IRunRecords
{
    /// <summary>At least the runs of <paramref name="period"/>.</summary>
    HistoryRead Read(LogPeriod period);

    bool HasDetail(RunRecord run);

    /// <summary>The detail that the line of <paramref name="run"/> names.</summary>
    FileReadResult Detail(RunRecord run);
}

/// <summary>The records of this machine.</summary>
public sealed class LocalRunRecords(IHostPaths paths, IFileSystem files) : IRunRecords
{
    public HistoryRead Read(LogPeriod period) => RunHistory.Read(paths, files);

    public bool HasDetail(RunRecord run) => files.FileExists(RunDetailStore.Absolute(paths, run.DetailPath));

    public FileReadResult Detail(RunRecord run) => files.ReadFile(RunDetailStore.Absolute(paths, run.DetailPath), RootFileCaps.History);
}
