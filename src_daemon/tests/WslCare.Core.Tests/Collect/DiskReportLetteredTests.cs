using System.Text.Json;
using System.Text.Json.Nodes;

using FluentAssertions;

using WslCare.Core.Collect;
using WslCare.Core.Collectors;
using WslCare.Core.Json;
using WslCare.Core.Thresholds;

namespace WslCare.Core.Tests.Collect;

/// <summary>
/// E19.S1: the <c>disk.lettered</c> list of the run detail and of <c>status --json</c> — the per-volume judgements of
/// <c>disk.volumeFree</c> in their wire shape, so the extension never parses the verdict's value text. A figure the volume did not
/// give is OMITTED (never 0) and its reason rides in <c>judgedBy</c>.
/// </summary>
public sealed class DiskReportLetteredTests
{
    private const long Gib = 1L << 30;

    private static VolumeJudgement Critical() =>
        new("D", Reading.Of(195 * Gib), Reading.Of((long)(4.1 * Gib)), Level.Critical, "gib-or-percent", true);

    private static VolumeJudgement Unread() =>
        new("F", Reading.Of(195 * Gib), Reading.Missing<long>("Get-Volume gave no free space"), Level.Unknown, "not judged: the free space was not read (Get-Volume gave no free space)", true);

    [Fact]
    [Critical]
    public void The_wire_spelling_is_camel_case_with_a_lowercase_level_and_no_null_members()
    {
        var report = DiskReports.Unavailable("no virtual disk was read") with { Lettered = DiskReports.Lettered([Critical(), Unread()]) };

        var json = JsonNode.Parse(JsonSerializer.Serialize(report, WslCareJsonContext.Default.DiskReport))!;

        var lettered = json["lettered"]!.AsArray();
        lettered.Should().HaveCount(2);
        lettered[0]!.ToJsonString().Should().Be("""{"letter":"D","sizeBytes":209379655680,"freeBytes":4402341478,"freePercent":2.1,"level":"critical","judgedBy":"gib-or-percent"}""");
        lettered[1]!.AsObject().ContainsKey("freeBytes").Should().BeFalse("an unread free space is omitted, not 0");
        lettered[1]!["level"]!.GetValue<string>().Should().Be("unknown");
    }
}
