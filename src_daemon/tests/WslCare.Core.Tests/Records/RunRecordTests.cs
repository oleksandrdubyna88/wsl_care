using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Json;
using WslCare.Core.Records;

namespace WslCare.Core.Tests.Records;

/// <summary>One run, one line of <c>history.jsonl</c> (plan §6), with <c>interrupted</c> among the outcomes from day one (plan §15a #0).</summary>
public sealed class RunRecordTests
{
    private static readonly DateTimeOffset Started = new(2026, 10, 2, 10, 15, 0, TimeSpan.Zero);

    private static RunRecord Record(RunOutcome outcome, int pid = 1234) =>
        new(SchemaVersion.Current, RunId.New(Started, pid), RunTrigger.Timer, Started, Started.AddSeconds(42), outcome, [new ActionRecord("A4", 3, 123_456_789)], RunKind.Collect);

    [Fact]
    [Critical]
    public void A_record_serializes_as_one_camel_case_line_with_string_enums_and_the_schema_version()
    {
        var json = JsonSerializer.Serialize(Record(RunOutcome.Interrupted), WslCareJsonContext.Compact.RunRecord);

        json.Should().NotContain("\n");
        json.Should().Contain("\"schemaVersion\":1")
            .And.Contain("\"runId\":\"20261002T101500Z-1234\"")
            .And.Contain("\"trigger\":\"timer\"")
            .And.Contain("\"outcome\":\"interrupted\"")
            .And.Contain("\"startedAt\":\"2026-10-02T10:15:00+00:00\"")
            .And.Contain("\"actions\":[{\"id\":\"A4\",\"count\":3,\"freedBytes\":123456789}]");
    }
}
