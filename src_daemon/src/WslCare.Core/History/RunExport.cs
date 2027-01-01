using System.Buffers.Text;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

using WslCare.Core.Actions.Engine;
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

    /// <summary>What a page needs beside its runs: the members around them and the cursor.</summary>
    private const int Envelope = 16 * 1024;

    /// <summary>Not an error: a new installation, or one whose runs are all older than the id.</summary>
    public const string NoSourceYet = "this machine's runs have no source id yet: the next recorded run writes it";

    public static RunExportPage Page(IHostPaths paths, IFileSystem files, BootClock boot, RunExportRequest request)
    {
        var (id, unreadable) = SourceIdentity.Read(paths, files);
        var history = RunHistory.Read(paths, files);
        var problem = history.Problem.Length > 0 ? history.Problem : unreadable.Length > 0 ? unreadable : id is null ? NoSourceYet : null;
        var all = problem is null ? LastLines(history) : [];
        var (runs, next) = Fill(new Maker(paths, files), Wanted(all, request), HeldById(request));
        return new RunExportPage(
            Core.SchemaVersion.Current,
            SourceIdentity.Report(id, boot),
            paths.Side == HostSide.Wsl ? "wsl" : "windows",
            RecordRedaction.Version,
            runs,
            all.Count > 0 ? all.Min(r => r.StartedAt) : null,
            history.Unparseable,
            next,
            problem);
    }

    /// <summary>One line for each run, the last one written.</summary>
    private static List<RunRecord> LastLines(HistoryRead history) =>
        [.. history.Records.GroupBy(r => r.RunId.Text, StringComparer.Ordinal).Select(g => g.Last())];

    /// <summary>The runs asked for, in the cursor's order.</summary>
    private static IEnumerable<RunRecord> Wanted(IEnumerable<RunRecord> all, RunExportRequest request) =>
        all.Where(r => (request.From is not { } from || r.StartedAt >= from) && (request.After is not { } after || IsPast(r, after)))
            .OrderBy(r => r.StartedAt).ThenBy(r => r.RunId.Text, StringComparer.Ordinal);

    private static bool IsPast(RunRecord run, RunCursor after) =>
        run.StartedAt > after.StartedAt || (run.StartedAt == after.StartedAt && string.CompareOrdinal(run.RunId.Text, after.RunId.Text) > 0);

    private static Dictionary<string, HeldRun> HeldById(RunExportRequest request) =>
        (request.Held ?? []).GroupBy(h => h.RunId.Text, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

    private static (IReadOnlyList<ExportedRun> Runs, RunCursor? Next) Fill(Maker maker, IEnumerable<RunRecord> wanted, Dictionary<string, HeldRun> held)
    {
        var page = new List<ExportedRun>();
        var used = Envelope;
        RunRecord? passed = null;
        foreach (var run in wanted)
        {
            // Past the half a large run would be packed here only to be thrown away, and packed again for the next page.
            if (used > MaxPageBytes / 2)
            {
                return (page, After(passed!));
            }

            if (maker.Make(run, held.GetValueOrDefault(run.RunId.Text)) is { } made)
            {
                used += SizeOf(made);
                if (used > MaxPageBytes)
                {
                    return (page, After(passed!));
                }

                page.Add(made);
            }

            passed = run;
        }

        return (page, null);
    }

    private static RunCursor After(RunRecord run) => new(run.StartedAt, run.RunId);

    /// <summary>The run's bytes in the page, which is written without indentation, with the comma after it.</summary>
    private static int SizeOf(ExportedRun run) => JsonSerializer.SerializeToUtf8Bytes(run, WslCareJsonContext.Compact.ExportedRun).Length + 1;

    /// <summary>Makes the entry of one run, or <c>null</c> when the collector needs none.</summary>
    private sealed record Maker(IHostPaths Paths, IFileSystem Files)
    {
        public ExportedRun? Make(RunRecord run, HeldRun? held)
        {
            var (bytes, state, reason) = Read(run);
            if (bytes is null)
            {
                // A run that is held complete is better than the nothing that is here now.
                return held is { State: ExportState.Complete } || held?.State == state ? null : Entry(run, new(state, null, null, null, null, reason));
            }

            // The same file under the same rule gives the same answer, also when that answer was "too large".
            var source = Digest(bytes);
            return held?.Source == source && held.Redaction >= RecordRedaction.Version ? null : Fitting(run, Packed(bytes, source));
        }

        private static ExportedRun Entry(RunRecord run, ExportedDetail detail) => new(RecordRedaction.Exported(run), detail);

        /// <summary>The entry, without its detail when it would not fit even in a page of its own.</summary>
        private static ExportedRun Fitting(RunRecord run, ExportedDetail detail)
        {
            var whole = Entry(run, detail);
            return SizeOf(whole) <= MaxPageBytes - Envelope
                ? whole
                : whole with { Detail = new(ExportState.TooLarge, detail.Source, null, null, null, $"larger than a page of {MaxPageBytes} bytes") };
        }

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

        private static ExportedDetail Packed(byte[] bytes, string source)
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

            return new ExportedDetail(ExportState.Complete, source, Digest(shown), shown.Length, Gzip(shown), null);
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
