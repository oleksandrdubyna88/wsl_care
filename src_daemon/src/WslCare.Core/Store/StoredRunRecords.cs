using WslCare.Core.Files;
using WslCare.Core.History;
using WslCare.Core.Records;

namespace WslCare.Core.Store;

/// <summary>The records of one machine as the database collected them (#285).</summary>
public sealed class StoredRunRecords(HistoryStore store, string source) : IRunRecords
{
    private readonly Lazy<IReadOnlySet<string>> _detailed = new(() => store.RunsWithDetail(source));

    public HistoryRead Read()
    {
        var lines = store.Lines(source);
        List<RunRecord> records = [.. lines.SelectMany(RunHistory.ParseLine)];
        return new HistoryRead(records, lines.Count - records.Count, string.Empty);
    }

    public bool HasDetail(RunRecord run) => _detailed.Value.Contains(run.RunId.Text);

    public FileReadResult Detail(RunRecord run) => store.Detail(source, run.RunId) is { } bytes ? new FileReadResult.Content(bytes) : new FileReadResult.Missing();
}
