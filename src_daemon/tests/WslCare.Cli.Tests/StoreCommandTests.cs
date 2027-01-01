using System.Text;
using System.Text.Json;

using FluentAssertions;

using WslCare.Cli.Commands;
using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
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

    private string SourceId => SourceIdentity.Read(_sandbox.Paths, _sandbox.Files).Id!;

    private int Added()
    {
        var request = Run(string.Empty, "store", "request", "--source", SourceId).Stdout;
        var page = Run(request, "runs", "export", "-").Stdout;
        return JsonSerializer.Deserialize(Run(page, "store", "add", "-", "--name", "a server").Stdout, WslCareJsonContext.Default.StoreAddReport)!.Added;
    }

    [Fact]
    [Critical]
    public void The_answers_of_the_commands_feed_each_other_until_everything_is_collected()
    {
        Record(Day);
        Record(Day.AddHours(1));
        Added().Should().Be(2);
        var before = Status().File;
        var folder = Path.Combine(_sandbox.Root.Path, "moved");
        Run(string.Empty, "store", "move", "--to", folder).Exit.Should().Be((int)ExitCode.Ok);
        Record(Day.AddHours(2));
        Added().Should().Be(1, "the moved database has the first two");

        var status = Status();
        status.Should().Match<Core.Store.StoreStatusReport>(s => s.File.StartsWith(folder) && s.Bytes > 0 && s.Old.Count == 1 && s.Old[0] == before);
        status.Sources.Should().ContainSingle().Which.Should().Match<Core.Store.StoreSource>(s => s.Id == SourceId && s.Name == "a server" && s.Runs == 3);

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

    /// <summary>The run details are the recorder's, so what the machine answers and what the database answers differ in nothing.</summary>
    [Fact]
    [Critical]
    public void A_collected_machine_answers_from_the_database_what_it_answers_itself()
    {
        Record(Day.AddHours(1));
        Cleaned(Day);
        Added().Should().Be(2);
        var folder = Path.Combine(_sandbox.Root.Path, "nas");
        Directory.CreateDirectory(folder);
        Run(string.Empty, "store", "share", "--to", folder);
        Run(string.Empty, "store", "copy").Exit.Should().Be((int)ExitCode.Ok);
        foreach (var command in new string[][] { ["logs", "--period", "2026-10-01..2026-10-05", "--detail", "--json"], ["runs", "--period", "2026-10-01..2026-10-05", "--json"], ["runs", "show", RunId.New(Day, 5).Text, "--json"] })
        {
            var itself = Run(string.Empty, command);
            itself.Stdout.Should().Contain(RunId.New(Day, 5).Text).And.NotContain("unreadable").And.NotContain("\"lost\"");
            Run(string.Empty, ["store", "read", "--source", SourceId, .. command]).Stdout.Should().Be(itself.Stdout);
            Run(string.Empty, ["store", "read", "--source", SourceId, "--shared", .. command]).Stdout.Should().Be(itself.Stdout);
        }

        Run(string.Empty, "store", "read", "--source", Guid.NewGuid().ToString("D"), "runs", "--json").Exit.Should().Be((int)ExitCode.Usage);
        Run(string.Empty, "store", "read", "--source", SourceId, "config", "get").Exit.Should().Be((int)ExitCode.Usage);
    }

    private void Cleaned(DateTimeOffset at)
    {
        var id = RunId.New(at, 5);
        var outcome = new ActionOutcome("A4", "A4 summary", ActionStatus.Ran, "ran", null, new ActionRun(1, 7, "measured", null, null, [new ActionItem("volume", "aaa", 7)], [], string.Empty));
        var detail = new ActRunDetail(1, id, RunTrigger.Manual, at, at, false, "act", RunOutcome.Completed, "wsl", "a button never dry-runs", new WslCare.Core.Actions.Engine.TargetUserReport(true, "me", "/home/me", "test"), [outcome], []);
        RunDetailStore.Write(_sandbox.Paths, _sandbox.Files, id, JsonSerializer.SerializeToUtf8Bytes(detail, WslCareJsonContext.Default.ActRunDetail));
        new RunRecordWriter(_sandbox.Paths, _sandbox.Files).Append(new RunRecord(1, id, RunTrigger.Manual, at, at, RunOutcome.Completed, [new ActionRecord("A4", 1, 7) { Status = ActionStatus.Ran }], null) { Detail = RunDetailStore.RelativePath(id) });
    }

    [Fact]
    [Critical]
    public void The_shared_folder_is_copied_to_and_one_that_hangs_ends_the_command()
    {
        Record(Day);
        Added().Should().Be(1);
        var folder = Path.Combine(_sandbox.Root.Path, "nas");
        Directory.CreateDirectory(folder);
        Run(string.Empty, "store", "copy").Exit.Should().Be((int)ExitCode.Usage, "no folder was named");
        Run(string.Empty, "store", "share", "--to", folder).Exit.Should().Be((int)ExitCode.Ok);

        Run(string.Empty, "store", "copy").Exit.Should().Be((int)ExitCode.Ok);

        Status().Share.Pcs.Should().ContainSingle().Which.Sources.Should().ContainSingle().Which.Name.Should().Be("a server");
        Run(string.Empty, "store", "share", "--off").Exit.Should().Be((int)ExitCode.Ok);
        Status().Share.Folder.Should().BeNull();

        using var never = new ManualResetEventSlim();
        Action hanging = () => Commands.StoreCommand.Within(TimeSpan.FromMilliseconds(50), () => never.Wait(TimeSpan.FromMinutes(1)));
        hanging.Should().Throw<IOException>().WithMessage("*did not answer*");
        never.Set();
    }
}
