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

    public void Dispose() => _sandbox.Dispose();

    private Core.Store.StoreStatusReport Status() => JsonSerializer.Deserialize(Run(string.Empty, "store", "status").Stdout, WslCareJsonContext.Default.StoreStatusReport)!;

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
        string Request() => Run(string.Empty, "store", "request", "--source", source).Stdout;
        int Added() => JsonSerializer.Deserialize(Run(Run(Request(), "runs", "export", "-").Stdout, "store", "add", "-", "--name", "a server").Stdout, WslCareJsonContext.Default.StoreAddReport)!.Added;

        Added().Should().Be(2);
        var before = Status().File;
        var folder = Path.Combine(_sandbox.Root.Path, "moved");
        Run(string.Empty, "store", "move", "--to", folder).Exit.Should().Be((int)ExitCode.Ok);
        Record(Day.AddHours(2));
        Added().Should().Be(1, "the moved database has the first two");

        var status = Status();
        status.Should().Match<Core.Store.StoreStatusReport>(s => s.File.StartsWith(folder) && s.Bytes > 0 && s.Old.Count == 1 && s.Old[0] == before);
        status.Sources.Should().ContainSingle().Which.Should().Match<Core.Store.StoreSource>(s => s.Id == source && s.Name == "a server" && s.Runs == 3);

        Run(string.Empty, "store", "merge", "--from", before).Exit.Should().Be((int)ExitCode.Ok);
        Run(string.Empty, "store", "discard").Exit.Should().Be((int)ExitCode.Ok);
        File.Exists(before).Should().BeFalse();
    }

    [Fact]
    [Critical]
    public void Reading_makes_no_database_and_a_page_that_is_none_is_refused()
    {
        var file = Status().File;
        Status().Exists.Should().BeFalse();

        // The second one is what a machine answers before its first run.
        foreach (var input in new[] { """{"runs":[{}]}""", Run("""{"schemaVersion":1}""", "runs", "export", "-").Stdout })
        {
            var add = Run(input, "store", "add", "-", "--name", "x");
            add.Exit.Should().Be((int)ExitCode.Usage, add.Stderr);
        }

        Directory.Exists(Path.GetDirectoryName(file)).Should().BeFalse();

        // A window that was stopped while it made the database leaves an empty file; the next collection must start.
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, string.Empty);
        Run(string.Empty, "store", "request", "--source", Guid.NewGuid().ToString("D")).Exit.Should().Be((int)ExitCode.Ok);
    }
}
