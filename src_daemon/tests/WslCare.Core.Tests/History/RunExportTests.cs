using System.Buffers.Text;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Actions.Engine;
using WslCare.Core.Files;
using WslCare.Core.History;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.History;

/// <summary>
/// <c>runs export</c> (#285): a collector of many machines gets every run once, with a detail that says the same as the one on disk,
/// whatever the size of a page; what it holds is not sent again; and no secret of a detail older than the redaction rule leaves.
/// </summary>
public sealed class RunExportTests : IDisposable
{
    private const string Secret = "hunter2-Zq81xKfP03aLw";
    private static readonly DateTimeOffset Day = new(2026, 10, 2, 0, 0, 0, TimeSpan.Zero);

    private readonly SandboxHost _sandbox = new("export");

    public void Dispose() => _sandbox.Dispose();

    /// <summary>Records a run as the daemon does, the detail first.</summary>
    private RunId Record(DateTimeOffset at, string detail, int pid = 5)
    {
        var id = RunId.New(at, pid);
        RunRecorder.Record(_sandbox.Paths, _sandbox.Files, id, Encoding.UTF8.GetBytes(detail), (relative, _) => Line(id, at) with { Detail = relative });
        return id;
    }

    private static RunRecord Line(RunId id, DateTimeOffset at) => new(1, id, RunTrigger.Timer, at, at.AddMinutes(1), RunOutcome.Completed, [], RecordedKind.Collect);

    private static string Detail(string marker) => $$"""{"schemaVersion":1,"redaction":{{RecordRedaction.Version}},"marker":"{{marker}}"}""";

    private string PathOf(RunId id) => RunDetailStore.Absolute(_sandbox.Paths, RunDetailStore.RelativePath(id));

    private RunExportPage Page(RunCursor? after = null, IReadOnlyList<HeldRun>? held = null, DateTimeOffset? from = null) =>
        RunExport.Page(_sandbox.Paths, _sandbox.Files, new BootClock("boot-1", 1), new RunExportRequest(1, from, after, held));

    private static string Unpacked(ExportedRun run)
    {
        using var gzip = new GZipStream(new MemoryStream(Base64Url.DecodeFromChars(run.Detail.Gzip!)), CompressionMode.Decompress);
        using var text = new MemoryStream();
        gzip.CopyTo(text);
        var bytes = text.ToArray();
        run.Detail.Digest.Should().Be(Convert.ToHexStringLower(SHA256.HashData(bytes)));
        run.Detail.Bytes.Should().Be(bytes.Length);
        return Encoding.UTF8.GetString(bytes);
    }

    private static HeldRun Held(ExportedRun run) => new(run.Line.RunId, run.Detail.State, run.Detail.Source, RecordRedaction.Version);

    /// <summary>A detail that packing does not make smaller.</summary>
    private static string Random(int bytes) => Detail(Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)));

    [Fact]
    [Critical]
    public void Pages_within_the_limit_give_every_run_once_and_one_that_does_not_fit_holds_back_none()
    {
        // The first two started in one second and differ only in their process id. The third does not fit in any page.
        var details = new[] { Detail("a"), Detail("b"), Random(RunExport.MaxPageBytes), Random(1_000_000), Random(1_200_000), Random(1_400_000), Detail("c") };
        var ids = details.Select((detail, i) => Record(Day.AddHours(i < 2 ? 0 : i), detail, 5 + i)).ToList();

        var pages = new List<RunExportPage> { Page() };
        while (pages[^1].Next is { } next && pages.Count < 10)
        {
            pages.Add(Page(next));
        }

        var runs = pages.SelectMany(p => p.Runs).ToList();
        pages.Count.Should().BeGreaterThan(1);
        pages.Should().OnlyContain(p => JsonSerializer.SerializeToUtf8Bytes(p, WslCareJsonContext.Compact.RunExportPage).Length <= RunExport.MaxPageBytes);
        runs.Select(r => r.Line.RunId).Should().Equal(ids);
        runs[2].Detail.State.Should().Be(ExportState.TooLarge);
        (runs.Where(r => r.Detail.State == ExportState.Complete).Select(Unpacked).SequenceEqual(details.Where((_, i) => i != 2))).Should().BeTrue();
        pages.Should().OnlyContain(p => p.OldestKept == Day);
    }

    [Fact]
    [Critical]
    public void What_the_collector_holds_is_not_sent_again_until_this_machine_has_something_better()
    {
        var (same, changed, gone, late) = (Record(Day, Detail("same")), Record(Day.AddHours(1), Detail("old")), Record(Day.AddHours(2), Detail("gone")), Record(Day.AddHours(3), Detail("late")));
        File.Delete(PathOf(late));
        var held = Page().Runs.Select(Held).ToList();
        Page(held: held).Runs.Should().BeEmpty();

        File.WriteAllText(PathOf(changed), Detail("new"));
        File.Delete(PathOf(gone));
        File.WriteAllText(PathOf(late), Detail("found"));
        var again = Page(held: held).Runs;
        again.Select(r => r.Line.RunId).Should().Equal(changed, late);
        again.Select(Unpacked).Should().Equal(Detail("new"), Detail("found"));

        // A file that became unusable is told once, also to a collector that holds the run complete.
        File.WriteAllText(PathOf(same), """{"reason":"a","reason":"b"}""");
        var broken = Page(held: held).Runs.Single(r => r.Line.RunId == same);
        broken.Detail.State.Should().Be(ExportState.Unreadable);
        Page(held: [.. held.Where(h => h.RunId != same), Held(broken)]).Runs.Should().NotContain(r => r.Line.RunId == same);
        File.WriteAllText(PathOf(same), Detail("same"));

        var underOldRule = held.Select(h => h with { Redaction = RecordRedaction.Version - 1 }).ToList();
        Page(held: underOldRule).Runs.Select(r => r.Line.RunId).Should().Contain(same).And.NotContain(gone);
        Page(from: Day.AddHours(3)).Runs.Select(r => r.Line.RunId).Should().Equal(late);
    }

    [Fact]
    [Critical]
    public void A_secret_in_a_record_older_than_the_rule_does_not_leave_and_the_removed_objects_keep_their_names()
    {
        var volume = new string('a', 32) + "0123456789abcdef0123456789abcdef";
        var old = $$$"""{"actions":[{"reason":"token={{{Secret}}}","run":{"removed":[{"kind":"volume","name":"{{{volume}}}"}],"commands":[{"display":"run --password {{{Secret}}}","detail":"password: {{{Secret}}}"}]}}],"health":{"kernel":{"lines":["api_key={{{Secret}}}"]}},"notes":["secret={{{Secret}}}"]}""";
        var id = Record(Day, old);
        new RunRecordWriter(_sandbox.Paths, _sandbox.Files).Append(Line(RunId.New(Day.AddHours(1), 7), Day.AddHours(1)) with
        {
            Reason = $"password={Secret}",
            Actions = [new ActionRecord("A4", 0, 0) { Failure = $"token: {Secret}" }],
            Warnings = [new WarningRecord("x", "warn", $"secret={Secret}")],
        });

        var runs = Page().Runs;

        var text = Unpacked(runs[0]);
        text.Should().NotContain(Secret).And.Contain(volume);
        (text.Split("redacted").Length - 1).Should().Be(5);
        var line = runs[1].Line;
        new[] { line.Reason, line.Actions[0].Failure, line.Warnings![0].Reason }.Should().OnlyContain(t => t!.Contains("redacted") && !t.Contains(Secret));
        File.ReadAllText(PathOf(id)).Should().Be(old, "the record on this machine is not rewritten");
    }

    [Fact]
    [Critical]
    public void The_first_recorded_run_gives_the_machine_its_id_and_no_later_run_changes_it()
    {
        new RunRecordWriter(_sandbox.Paths, _sandbox.Files).Append(Line(RunId.New(Day, 5), Day));
        var before = Page();
        before.Problem.Should().Be(RunExport.NoSourceYet);
        before.Runs.Should().BeEmpty("runs without a source could be taken for another machine's");

        Record(Day.AddHours(1), Detail("first"));
        var source = Page().Source;
        Record(Day.AddHours(2), Detail("second"));

        Guid.TryParseExact(source.Id, "D", out var id).Should().BeTrue();
        id.Should().NotBe(Guid.Empty);
        Page().Source.Should().Be(source).And.Be(new SourceReport(source.Id, "boot-1"));
    }

    /// <summary>Run it again after a change of how the id is read or written.</summary>
    [Fact]
    [Additional]
    public void A_file_without_an_id_gets_one_and_a_file_that_cannot_be_read_is_said_and_kept()
    {
        Record(Day, Detail("a"));
        var file = SourceIdentity.File(_sandbox.Paths);
        File.WriteAllText(file, """{"schemaVersion":1,"id":"copied by hand"}""");
        Page().Problem.Should().Be(RunExport.NoSourceYet);
        Record(Day.AddHours(1), Detail("b"));
        Page().Runs.Should().HaveCount(2);

        var tooLarge = new string(' ', RootFileCaps.State + 1);
        File.WriteAllText(file, tooLarge);
        Record(Day.AddHours(2), Detail("c"));
        Page().Problem.Should().StartWith(SourceIdentity.FileName);
        File.ReadAllText(file).Should().Be(tooLarge);
    }
}
