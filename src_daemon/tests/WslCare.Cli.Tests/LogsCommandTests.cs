using System.Text.Json;

using FluentAssertions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Files;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// <c>logs [--period …] [--action &lt;A#&gt;] [--json]</c> and <c>runs [--period …] [--json]</c> in-process (E3.S3): the parse,
/// today as the default, every exit code (2 a bad period, 4 an unreadable history), the JSON answers, read-only (nothing
/// written, no lock), and the text form.
/// </summary>
public sealed class LogsCommandTests : IDisposable
{
    private static readonly DateTimeOffset Today = new(2026, 10, 2, 0, 0, 0, TimeSpan.Zero);

    private readonly SandboxHost _sandbox = new("logs-cli");

    public LogsCommandTests()
    {
        Append(Today.AddHours(-1), [new ActionRecord("A4", 2, 2_000_000_000) { Status = ActionStatus.Ran }]);
        Append(Today.AddHours(3), [new ActionRecord("A10", 1, 500_000_000) { Status = ActionStatus.Ran }, new ActionRecord("A1", 0, 0) { Status = ActionStatus.Deferred }]);
    }

    public void Dispose() => _sandbox.Dispose();

    private void Append(DateTimeOffset at, IReadOnlyList<ActionRecord> actions) =>
        new RunRecordWriter(_sandbox.Paths, _sandbox.Files).Append(new RunRecord(1, RunId.New(at, 3), RunTrigger.Timer, at, at, RunOutcome.Completed, actions, RunKind.Collect) { DryRun = false });

    [Fact]
    [Additional]
    public void A_history_that_cannot_be_read_is_exit_4_with_the_reason()
    {
        var (exit, stdout, stderr) = CliRun.Over(_sandbox, new UnreadableHistory(_sandbox.Files), "runs", "--json");

        exit.Should().Be(4);
        JsonSerializer.Deserialize(stdout, WslCareJsonContext.Default.RunsReport)!.Problem.Should().Contain("permission denied (test)");
        stderr.Should().Contain("permission denied (test)");
    }

    private sealed class UnreadableHistory(IFileSystem inner) : DelegatingFileSystem(inner)
    {
        public override FileReadResult ReadFile(string path) =>
            path.EndsWith(RunRecordWriter.FileName, StringComparison.Ordinal) ? new FileReadResult.Unreadable("permission denied (test)") : base.ReadFile(path);
    }
}
