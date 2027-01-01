using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Archive;
using WslCare.Core.BuildOutput;
using WslCare.Core.Json;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.BuildOutput;

/// <summary>Root takes figures from the account's own process only after it checked them (A24, #241).</summary>
public sealed class BuildOutputAnswersTests
{
    private static readonly BuildOutputScanReport Report = new(
        SchemaVersion.Current, "", 30, 1, 100, 2, [new("repo/App", 100, DateTimeOffset.UnixEpoch)], [new(KeepReasons.Young, 1, 5)], 0, "");

    [Fact]
    [Critical]
    public void An_answer_with_a_wrong_figure_a_foreign_path_or_another_run_is_refused()
    {
        static bool Takes(BuildOutputScanReport report) =>
            BuildOutputAnswers.Scan(JsonSerializer.Serialize(report, WslCareJsonContext.Compact.BuildOutputScanReport)) is ChildAnswer<BuildOutputScanReport>.Valid;

        Takes(Report).Should().BeTrue();
        Takes(Report with { Bytes = -1 }).Should().BeFalse();
        Takes(Report with { SchemaVersion = 99 }).Should().BeFalse();
        Takes(Report with { Kept = [new("a sentence of its own", 1, 5)] }).Should().BeFalse();
        Takes(Report with { Largest = [new("../../etc", 100, DateTimeOffset.UnixEpoch)] }).Should().BeFalse();
        Takes(Report with { Largest = [new("repo/\u001b[2J", 100, DateTimeOffset.UnixEpoch)] }).Should().BeFalse();
        Takes(Report with { StoppedBy = "a limit of its own" }).Should().BeFalse();
        BuildOutputAnswers.Scan("{}").Should().BeOfType<ChildAnswer<BuildOutputScanReport>.Invalid>();
        BuildOutputAnswers.Clean(JsonSerializer.Serialize(new BuildOutputCleanReport(SchemaVersion.Current, "one", "", 1, 1, 1, 0, 0, 0, []), WslCareJsonContext.Compact.BuildOutputCleanReport), "another")
            .Should().BeOfType<ChildAnswer<BuildOutputCleanReport>.Invalid>();
    }
}
