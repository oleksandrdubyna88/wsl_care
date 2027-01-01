using System.Text.Json.Serialization;

using WslCare.Core.History;

namespace WslCare.Core.Store;

/// <summary>What one page did to the database (<c>store add -</c>).</summary>
/// <param name="Updated">Runs held incomplete that came in another state, mostly complete, and complete ones that came under a newer redaction rule.</param>
/// <param name="Conflicts">Runs that were held complete and came again with another content: the held one stays, the other is kept beside it.</param>
/// <param name="Next">What to ask the machine for next; absent when this was its last page.</param>
public sealed record StoreAddReport(
    int SchemaVersion,
    string Source,
    int Added,
    int Updated,
    int Same,
    int Conflicts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RunExportRequest? Next);

/// <summary>A time in which a machine may have had runs that it deleted before they were collected.</summary>
public sealed record StoreGap(DateTimeOffset From, DateTimeOffset To);

/// <summary>One machine in the database.</summary>
/// <param name="Name">The name it had at the last collection.</param>
/// <param name="Since">From when on its runs were collected; absent while a first collection is not complete.</param>
/// <param name="Collected">When its last page was stored; absent while a first collection is not complete.</param>
/// <param name="WithoutDetail">Runs whose detail is not here, whatever the reason.</param>
public sealed record StoreSource(
    string Id,
    string Name,
    string Side,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BootId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? Since,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? Collected,
    int Runs,
    int WithoutDetail,
    int Conflicts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? First,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? Last,
    IReadOnlyList<StoreGap> Gaps)
{
    internal Coverage? Covered => Since is { } since && Collected is { } until ? new Coverage(since, until, Gaps) : null;
}

/// <summary>The database (<c>store status</c>).</summary>
/// <param name="Old">The databases that were replaced by a move or a merge and are still there (<c>store discard</c>).</param>
/// <param name="Exists">False before the first collection, also when its file is still empty: reading never creates it.</param>
public sealed record StoreStatusReport(int SchemaVersion, string File, bool Exists, long Bytes, IReadOnlyList<string> Old, IReadOnlyList<StoreSource> Sources);
