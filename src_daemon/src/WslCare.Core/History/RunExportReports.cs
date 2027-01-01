using System.Text.Json.Serialization;

using WslCare.Core.Records;

namespace WslCare.Core.History;

// The wire shape of `runs export -` (#285): a collector asks with one JSON object on stdin and gets one page.

/// <summary>A place in the order of the runs: by start, then by id.</summary>
public sealed record RunCursor([property: JsonRequired] DateTimeOffset StartedAt, [property: JsonRequired] RunId RunId);

/// <summary>A run the collector already holds.</summary>
/// <param name="State">The state its detail had (<see cref="ExportState"/>).</param>
/// <param name="Source">The digest of the detail FILE it was made from; absent when there was none.</param>
/// <param name="Redaction">The <see cref="RecordRedaction.Version"/> it was exported under.</param>
public sealed record HeldRun(RunId RunId, string State, string? Source, int Redaction);

/// <summary>What the collector asks: runs from <paramref name="From"/> on, past <paramref name="After"/>, without those it holds.</summary>
public sealed record RunExportRequest(int SchemaVersion, DateTimeOffset? From, RunCursor? After, IReadOnlyList<HeldRun>? Held);

/// <summary>What an exported detail is.</summary>
public static class ExportState
{
    /// <summary>The detail is in the page.</summary>
    public const string Complete = "complete";

    /// <summary>The line names no detail.</summary>
    public const string None = "none";

    /// <summary>The line names a detail that is gone.</summary>
    public const string Lost = "lost";

    /// <summary>The packed detail does not fit in a page.</summary>
    public const string TooLarge = "tooLarge";

    /// <summary>The detail could not be read, or is no JSON object.</summary>
    public const string Unreadable = "unreadable";

    public static IReadOnlyList<string> All { get; } = [Complete, None, Lost, TooLarge, Unreadable];
}

/// <summary>A run's detail in a page.</summary>
/// <param name="Source">The SHA-256 of the file on this machine: it answers only whether the file changed.</param>
/// <param name="Digest">The SHA-256 of the text in <paramref name="Gzip"/>.</param>
/// <param name="Bytes">The length of that text in UTF-8, unpacked.</param>
/// <param name="Gzip">The text, packed with gzip and written in base64url.</param>
public sealed record ExportedDetail(
    string State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Source,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Digest,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Bytes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Gzip,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason);

/// <summary>One run: its history line and its detail.</summary>
public sealed record ExportedRun(RunRecord Line, ExportedDetail Detail);

/// <summary>One page.</summary>
/// <param name="Source">Whose runs these are; without an id nothing is exported.</param>
/// <param name="OldestKept">The start of the oldest run that this machine still keeps: a collector sees from it whether it missed some.</param>
/// <param name="Next">Where the next page starts; absent on the last one.</param>
/// <param name="Problem">Why there are no runs, when that is not because there are none.</param>
public sealed record RunExportPage(
    int SchemaVersion,
    SourceReport Source,
    string Side,
    int Redaction,
    IReadOnlyList<ExportedRun> Runs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? OldestKept,
    int UnparseableLines,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RunCursor? Next,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Problem);
