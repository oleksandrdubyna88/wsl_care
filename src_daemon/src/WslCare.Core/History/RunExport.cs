using System.Buffers.Text;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Json;
using WslCare.Core.Records;

namespace WslCare.Core.History;

/// <summary>
/// <c>runs export -</c> (#285): the runs of this machine for a collector, a page at a time, READ-ONLY. The cursor passes every run that was
/// looked at, so one that does not fit or does not read never holds back a newer one.
/// </summary>
/// <remarks>A run that the collector holds complete is left out while its file is the same. Once the file is gone it stays left out: what
/// the collector holds is better than what is here.</remarks>
public static class RunExport
{
    /// <summary>The most a page holds, counted as written: the extension reads an answer of a server up to a few megabytes.</summary>
    public const int MaxPageBytes = 3 * 1024 * 1024;

    /// <summary>The largest detail that is read at all. The largest of 322 real ones had 115 kB.</summary>
    public const int MaxDetailBytes = 16 * 1024 * 1024;

    public const string NoSource = "this machine has recorded no run yet, so its runs have no source id";

    public static RunExportPage Page(IHostPaths paths, IFileSystem files, string bootId, RunExportRequest request, int maxPageBytes = MaxPageBytes)
    {
        var source = new SourceReport(SourceIdentity.Read(paths, files), bootId.Length > 0 ? bootId : null);
        var history = RunHistory.Read(paths, files);
        var problem = history.Problem.Length > 0 ? history.Problem : source.Id is null ? NoSource : null;
        var all = problem is null ? Ordered(history) : [];
        var (runs, next) = problem is null ? Fill(new Maker(paths, files, maxPageBytes), Wanted(all, request), HeldById(request)) : ([], null);
        return new RunExportPage(Core.SchemaVersion.Current, source, paths.Side == HostSide.Wsl ? "wsl" : "windows", RecordRedaction.Version, runs, all.Count > 0 ? all[0].StartedAt : null, history.Unparseable, next, problem);
    }

    /// <summary>One line for each run, the last one written, in the cursor's order.</summary>
    private static List<RunRecord> Ordered(HistoryRead history) =>
        [.. history.Records.GroupBy(r => r.RunId.Text, StringComparer.Ordinal).Select(g => g.Last()).OrderBy(r => r.StartedAt).ThenBy(r => r.RunId.Text, StringComparer.Ordinal)];

    private static IEnumerable<RunRecord> Wanted(IEnumerable<RunRecord> all, RunExportRequest request) =>
        all.Where(r => (request.From is not { } from || r.StartedAt >= from) && (request.After is not { } after || IsPast(r, after)));

    private static bool IsPast(RunRecord run, RunCursor after) =>
        run.StartedAt > after.StartedAt || (run.StartedAt == after.StartedAt && string.CompareOrdinal(run.RunId.Text, after.RunId.Text) > 0);

    private static Dictionary<string, HeldRun> HeldById(RunExportRequest request) =>
        (request.Held ?? []).GroupBy(h => h.RunId.Text, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

    private static (IReadOnlyList<ExportedRun> Runs, RunCursor? Next) Fill(Maker maker, IEnumerable<RunRecord> wanted, Dictionary<string, HeldRun> held)
    {
        var page = new List<ExportedRun>();
        var used = 0L;
        RunRecord? passed = null;
        foreach (var run in wanted)
        {
            if (maker.Make(run, held.GetValueOrDefault(run.RunId.Text)) is { } made)
            {
                used += SizeOf(made);
                if (page.Count > 0 && used > maker.MaxPageBytes)
                {
                    return (page, new RunCursor(passed!.StartedAt, passed.RunId));
                }

                page.Add(made);
            }

            passed = run;
        }

        return (page, null);
    }

    private static long SizeOf(ExportedRun run) =>
        JsonSerializer.SerializeToUtf8Bytes(run.Line, WslCareJsonContext.Default.RunRecord).Length + (run.Detail.Gzip?.Length ?? 0) + (run.Detail.Reason?.Length ?? 0);

    /// <summary>Makes the entry of one run, or <c>null</c> when the collector needs none.</summary>
    private sealed record Maker(IHostPaths Paths, IFileSystem Files, int MaxPageBytes)
    {
        public ExportedRun? Make(RunRecord run, HeldRun? held)
        {
            var (bytes, state, reason) = Read(run);
            var source = bytes is null ? null : Digest(bytes);
            return Holds(held, state, source) ? null : Entry(run, bytes is null ? new(state, null, null, null, null, reason) : Packed(bytes, source!), held);
        }

        /// <summary>The entry; none when packing showed only now that the detail is in the state the collector knows.</summary>
        private static ExportedRun? Entry(RunRecord run, ExportedDetail detail, HeldRun? held) =>
            detail.State != ExportState.Complete && Holds(held, detail.State, detail.Source) ? null : new(RecordRedaction.Exported(run), detail);

        /// <summary>Whether the collector holds what it would get: the same file under the same rule, a complete run that has no readable file
        /// any more, or the same state without a file.</summary>
        private static bool Holds(HeldRun? held, string state, string? source) => held switch
        {
            null => false,
            { State: ExportState.Complete } when state != ExportState.Complete => true,
            _ => held.State == state && held.Source == source && held.Redaction >= RecordRedaction.Version,
        };

        private (byte[]? Bytes, string State, string? Reason) Read(RunRecord run) =>
            run.DetailPath.Length == 0
                ? (null, ExportState.None, null)
                : Files.ReadFile(RunDetailStore.Absolute(Paths, RunDetailStore.RelativePath(run.RunId)), MaxDetailBytes) switch
                {
                    FileReadResult.Content content => (content.Bytes, ExportState.Complete, null),
                    FileReadResult.Missing => (null, ExportState.Lost, null),
                    FileReadResult.Unreadable u when u.Reason == FileReadResult.TooLarge(MaxDetailBytes) => (null, ExportState.TooLarge, u.Reason),
                    FileReadResult.Unreadable u => (null, ExportState.Unreadable, u.Reason),
                    _ => throw new System.Diagnostics.UnreachableException("FileReadResult is a closed set"),
                };

        private ExportedDetail Packed(byte[] bytes, string source)
        {
            byte[] shown;
            try
            {
                shown = RecordRedaction.Exported(bytes);
            }
            catch (JsonException)
            {
                // The message could quote the file, so it is not passed on.
                return new ExportedDetail(ExportState.Unreadable, source, null, null, null, "the detail is not valid JSON");
            }

            var packed = Gzip(shown);
            return packed.Length > MaxPageBytes
                ? new ExportedDetail(ExportState.TooLarge, source, null, null, null, $"larger than a page of {MaxPageBytes} bytes")
                : new ExportedDetail(ExportState.Complete, source, Digest(shown), shown.Length, packed, null);
        }
    }

    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string Gzip(byte[] bytes)
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(bytes);
        }

        // The URL alphabet has no "+", which JSON would write as six characters.
        return Base64Url.EncodeToString(packed.GetBuffer().AsSpan(0, (int)packed.Length));
    }
}
