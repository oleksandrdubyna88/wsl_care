using WslCare.Core.Files;
using WslCare.Core.History;
using WslCare.Core.Records;

namespace WslCare.Core.Store;

/// <summary>The records of one machine as the database collected them (#285).</summary>
public sealed class StoredRunRecords(HistoryStore store, string source) : IRunRecords
{
    public HistoryRead Read(LogPeriod period)
    {
        var lines = store.Lines(source, period);
        List<RunRecord> records = [.. lines.SelectMany(RunHistory.ParseLine)];
        return new HistoryRead(records, lines.Count - records.Count, string.Empty);
    }

    public RunRecord? Find(RunId runId) => store.Line(source, runId) is { } line ? RunHistory.ParseLine(line).FirstOrDefault() : null;

    public bool HasDetail(RunRecord run) => store.HasDetail(source, run.RunId);

    public FileReadResult Detail(RunRecord run) => store.Detail(source, run.RunId) is { } bytes ? new FileReadResult.Content(bytes) : new FileReadResult.Missing();
}
