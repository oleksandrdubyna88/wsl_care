using System.Buffers.Text;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

using WslCare.Core.History;
using WslCare.Core.Json;

namespace WslCare.Core.Store;

/// <summary>The page is damaged, tells of a problem or has no source id: the database is well, and the machine must be asked again.</summary>
public sealed class PageException(string message) : StoreInputException($"the page on stdin: {message}");

/// <summary>A page of <c>runs export -</c> that was checked whole, before any database is opened for it.</summary>
public sealed class StorePage
{
    private StorePage(RunExportPage page, string source, IReadOnlyList<StoreRun> runs) => (Page, Source, Runs) = (page, source, runs);

    internal RunExportPage Page { get; }

    internal string Source { get; }

    internal IReadOnlyList<StoreRun> Runs { get; }

    /// <exception cref="PageException">The page cannot be stored.</exception>
    public static StorePage Of(RunExportPage? page)
    {
        if (page is not { Source: not null, Side.Length: > 0, Runs: { } runs } || page.SchemaVersion != Core.SchemaVersion.Current || runs.Any(r => r is not { Line.RunId: not null, Detail.State: not null }))
        {
            throw new PageException("it is not a page of \"runs export\" that this version reads");
        }

        if (page.Problem is { } problem)
        {
            throw new PageException($"the machine gave no runs: {problem}");
        }

        return Guid.TryParseExact(page.Source.Id, "D", out var id)
            ? new StorePage(page, id.ToString("D"), [.. runs.Select(Checked)])
            : throw new PageException($"the machine gave no runs: {RunExport.NoSourceYet}");
    }

    /// <summary>A complete detail must be what its digest says; anything else was damaged on the way. Of an incomplete one only the state counts.</summary>
    private static StoreRun Checked(ExportedRun run)
    {
        if (run.Detail.State != ExportState.Complete)
        {
            return Run(run, null);
        }

        try
        {
            var packed = Base64Url.DecodeFromChars(run.Detail.Gzip);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            if (packed.Length > 0 && Unpack(packed, hash.AppendData) == run.Detail.Bytes && Convert.ToHexStringLower(hash.GetHashAndReset()) == run.Detail.Digest)
            {
                return Run(run, packed);
            }
        }
        catch (Exception e) when (e is FormatException or InvalidDataException)
        {
            // Said below, the same as a wrong digest.
        }

        throw new PageException($"the detail of run {run.Line.RunId} was damaged on the way; nothing of this page was stored");
    }

    private static StoreRun Run(ExportedRun run, byte[]? packed) =>
        new(run.Line.RunId.Text, run.Line.StartedAt.ToUnixTimeMilliseconds(), JsonSerializer.Serialize(run.Line, WslCareJsonContext.Default.RunRecord), run.Detail.State, run.Detail.Source, packed is null ? null : run.Detail.Digest, packed is null ? null : run.Detail.Bytes, () => packed);

    /// <summary>Unpacks at most what an export may hold, so that a small page cannot fill the memory; the number of bytes.</summary>
    internal static long Unpack(byte[] packed, Action<ReadOnlySpan<byte>> take)
    {
        using var gzip = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress);
        var buffer = new byte[81920];
        var total = 0L;
        int read;
        while ((read = gzip.Read(buffer)) > 0)
        {
            total += read;
            if (total > RunExport.MaxDetailBytes)
            {
                throw new InvalidDataException("larger than a detail may be");
            }

            take(buffer.AsSpan(0, read));
        }

        return total;
    }
}

/// <summary>One checked run. <paramref name="Digest"/>, <paramref name="Bytes"/> and <paramref name="Packed"/> are there exactly when it is complete.</summary>
/// <param name="Line">Its line of the history, as JSON.</param>
/// <param name="File">The digest of the file on the machine.</param>
internal sealed record StoreRun(string Run, long Started, string Line, string State, string? File, string? Digest, long? Bytes, Func<byte[]?> Packed);
