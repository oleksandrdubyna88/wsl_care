using System.Text.Json.Nodes;

using FluentAssertions;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Records;

/// <summary>
/// The PR #16 retro round (plan §15o, 2026-10-06): a <c>kind</c> this build does not know — written by a NEWER build, met
/// after a downgrade — is read as UNKNOWN, never guessed into <c>collect</c> or <c>act</c>, and never makes the record it sits
/// in unreadable. Three states, kept apart: the member is ABSENT (an older writer: the legacy inference applies), the member
/// holds a KNOWN name, or the member holds anything else (unknown: no inference, never written back). Every fixture is raw
/// JSON, so each test states the bytes on disk, not this build's reading of them.
/// </summary>
public sealed class RunKindDowngradeTests : IDisposable
{
    private static readonly RunId DeadRun = RunId.TryParse("20261002T115100Z-4321")!;

    private readonly SandboxHost _sandbox = new("run-kind-downgrade");

    public void Dispose() => _sandbox.Dispose();

    // ---------- a history line ----------

    [Theory]
    [Critical]
    [InlineData("\"archive\"")]
    [InlineData("null")]
    [InlineData("0")]
    public void A_history_line_with_a_kind_this_build_does_not_know_still_parses(string kindJson)
    {
        AppendLine(LineJson(DeadRun, kindJson));

        var read = RunHistory.Read(_sandbox.Paths, _sandbox.Files);

        read.Unparseable.Should().Be(0, "an unknown kind is a fact about the line, not a broken line");
        read.Records.Should().ContainSingle().Which.RunId.Should().Be(DeadRun);
    }

    private static string LineJson(RunId runId, string? kindJson)
    {
        var line = JsonNode.Parse("""{"schemaVersion":1,"trigger":"manual","startedAt":"2026-10-02T11:51:00+00:00","endedAt":"2026-10-02T11:52:00+00:00","outcome":"completed","actions":[]}""")!.AsObject();
        line["runId"] = runId.Text;
        if (kindJson is not null)
        {
            line["kind"] = JsonNode.Parse(kindJson);
        }

        return line.ToJsonString();
    }

    private void AppendLine(string json)
    {
        Directory.CreateDirectory(_sandbox.Paths.StateDirectory);
        File.AppendAllText(RunRecordWriter.HistoryFileIn(_sandbox.Paths), json + "\n");
    }
}
