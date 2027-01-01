using System.Text;
using System.Text.Json;

using FluentAssertions;

using WslCare.Cli.Commands;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>The collection as the extension does it (#285): it only carries text from one command to the next, on this system's own SQLite.</summary>
public sealed class StoreCommandTests : IDisposable
{
    private static readonly DateTimeOffset Day = new(2026, 10, 2, 0, 0, 0, TimeSpan.Zero);

    private readonly SandboxHost _sandbox = new("store-cmd");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wsl-care-store-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _sandbox.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private (int Exit, string Stdout, string Stderr) Run(string stdin, params string[] args) =>
        CliRun.Over(new CliHost(_sandbox.Paths, _sandbox.Files, new FixedTimeProvider(), new RecordingCommandRunner()) { StandardInput = () => new MemoryStream(Encoding.UTF8.GetBytes(stdin)) }, args);

    private void Record(DateTimeOffset at)
    {
        var id = RunId.New(at, 5);
        RunRecorder.Record(_sandbox.Paths, _sandbox.Files, id, "{}"u8.ToArray(), (relative, _) => new RunRecord(1, id, RunTrigger.Timer, at, at, RunOutcome.Completed, [], RecordedKind.Collect) { Detail = relative });
    }

    [Fact]
    [Critical]
    public void The_answers_of_the_commands_feed_each_other_until_everything_is_collected()
    {
        Record(Day);
        Record(Day.AddHours(1));
        var source = SourceIdentity.Read(_sandbox.Paths, _sandbox.Files).Id!;
        string Request() => Run(string.Empty, "store", "request", "--source", source, "--folder", _folder).Stdout;
        int Added() => JsonSerializer.Deserialize(Run(Run(Request(), "runs", "export", "-").Stdout, "store", "add", "-", "--name", "a server", "--folder", _folder).Stdout, WslCareJsonContext.Default.StoreAddReport)!.Added;

        Added().Should().Be(2);
        Record(Day.AddHours(2));
        Added().Should().Be(1);

        var status = JsonSerializer.Deserialize(Run(string.Empty, "store", "status", "--folder", _folder).Stdout, WslCareJsonContext.Default.StoreStatusReport)!;
        status.Sources.Should().ContainSingle().Which.Should().Match<Core.Store.StoreSource>(s => s.Id == source && s.Name == "a server" && s.Runs == 3);
        status.Bytes.Should().BePositive();
    }

    [Fact]
    [Critical]
    public void Reading_makes_no_database_and_a_page_that_is_none_is_refused()
    {
        var status = Run(string.Empty, "store", "status", "--folder", _folder);
        status.Exit.Should().Be((int)ExitCode.Ok);
        JsonSerializer.Deserialize(status.Stdout, WslCareJsonContext.Default.StoreStatusReport)!.Exists.Should().BeFalse();

        // The second one is what a machine answers before its first run.
        foreach (var input in new[] { """{"runs":[{}]}""", Run("""{"schemaVersion":1}""", "runs", "export", "-").Stdout })
        {
            var add = Run(input, "store", "add", "-", "--name", "x", "--folder", _folder);
            add.Exit.Should().Be((int)ExitCode.Usage, add.Stderr);
        }

        Directory.Exists(_folder).Should().BeFalse();

        // A window that was stopped while it made the database leaves an empty file; the next collection must start.
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "history.db"), string.Empty);
        Run(string.Empty, "store", "request", "--source", Guid.NewGuid().ToString("D"), "--folder", _folder).Exit.Should().Be((int)ExitCode.Ok);
    }
}
