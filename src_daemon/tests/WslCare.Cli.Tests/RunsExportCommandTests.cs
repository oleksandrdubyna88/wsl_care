using System.Text;
using System.Text.Json;

using FluentAssertions;

using WslCare.Cli.Commands;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary><c>runs export -</c> (#285) at the command line: the request comes on stdin, and a bad one is refused without being quoted.</summary>
public sealed class RunsExportCommandTests : IDisposable
{
    private static readonly DateTimeOffset Day = new(2026, 10, 2, 0, 0, 0, TimeSpan.Zero);

    private readonly SandboxHost _sandbox = new("runs-export");

    public void Dispose() => _sandbox.Dispose();

    private (int Exit, string Stdout, string Stderr) Export(string stdin) =>
        CliRun.Over(new CliHost(_sandbox.Paths, _sandbox.Files, new FixedTimeProvider(), new RecordingCommandRunner()) { StandardInput = () => new MemoryStream(Encoding.UTF8.GetBytes(stdin)) }, "runs", "export", "-");

    private RunId Record(DateTimeOffset at)
    {
        var id = RunId.New(at, 5);
        RunRecorder.Record(_sandbox.Paths, _sandbox.Files, id, "{}"u8.ToArray(), (relative, _) => new RunRecord(1, id, RunTrigger.Timer, at, at, RunOutcome.Completed, [], RecordedKind.Collect) { Detail = relative });
        return id;
    }

    [Fact]
    [Critical]
    public void The_cursor_and_the_held_runs_of_the_request_choose_the_runs_of_the_answer()
    {
        var (first, second, third) = (Record(Day), Record(Day.AddHours(1)), Record(Day.AddHours(2)));
        string Ask(string rest) => $$"""{"schemaVersion":1,"after":{"startedAt":"2026-10-02T00:00:00Z","runId":"{{first}}"}{{rest}}}""";

        var all = Export(Ask(string.Empty));
        all.Exit.Should().Be((int)ExitCode.Ok);
        var page = JsonSerializer.Deserialize(all.Stdout, WslCareJsonContext.Default.RunExportPage)!;
        page.Runs.Select(r => r.Line.RunId).Should().Equal(second, third);

        var held = page.Runs[0].Detail;
        var rest = Export(Ask($$""","held":[{"runId":"{{second}}","state":"{{held.State}}","source":"{{held.Source}}","redaction":{{page.Redaction}}}]"""));
        JsonSerializer.Deserialize(rest.Stdout, WslCareJsonContext.Default.RunExportPage)!.Runs.Select(r => r.Line.RunId).Should().Equal(third);
    }

    [Theory]
    [InlineData("")]
    [InlineData("secret words")]
    [InlineData("""{"schemaVersion":2}""")]
    [InlineData("""{"schemaVersion":1,"held":[{"runId":"secret"}]}""")]
    [InlineData("""{"schemaVersion":1,"held":[null]}""")]
    [InlineData("""{"schemaVersion":1,"held":[{"runId":"20261002T000000Z-5","state":"secret"}]}""")]
    [InlineData("""{"schemaVersion":1,"after":{"runId":"20261002T000000Z-5"}}""")]
    [InlineData("""{"schemaVersion":1,"after":{"startedAt":"2026-10-02T00:00:00Z"}}""")]
    [Critical]
    public void A_request_that_is_not_the_shape_is_refused_and_not_quoted(string stdin)
    {
        var run = Export(stdin);

        run.Exit.Should().Be((int)ExitCode.Usage);
        run.Stdout.Should().BeEmpty();
        run.Stderr.Should().Contain("runs export").And.NotContain("secret");
    }
}
