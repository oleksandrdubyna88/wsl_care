using System.Text;

using FluentAssertions;

using WslCare.Core.Actions.Engine;
using WslCare.Core.History;
using WslCare.Core.Records;
using WslCare.Core.Store;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Store;

/// <summary>
/// The database of collected runs (#285), over the system's real SQLite and real export pages: every run of every machine is in it once, a
/// complete one is never lost to a worse copy, a page is stored whole or not at all, and a foreign file is left alone.
/// </summary>
public sealed class HistoryStoreTests : IDisposable
{
    private static readonly DateTimeOffset Day = new(2026, 10, 2, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = Day.AddDays(1);

    private readonly SandboxHost _one = new("store-one");
    private readonly SandboxHost _two = new("store-two");
    private readonly string _folder = Directory.CreateTempSubdirectory("wsl-care-store-").FullName;

    public void Dispose()
    {
        _one.Dispose();
        _two.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private string DatabaseFile => Path.Combine(_folder, HistoryStore.FileName);

    private static RunId Record(SandboxHost host, DateTimeOffset at, string marker)
    {
        var id = RunId.New(at, 5);
        RunRecorder.Record(host.Paths, host.Files, id, Encoding.UTF8.GetBytes(Detail(marker)), (relative, _) => new RunRecord(1, id, RunTrigger.Timer, at, at, RunOutcome.Completed, [], RecordedKind.Collect) { Detail = relative });
        return id;
    }

    private static string Detail(string marker) => $$"""{"redaction":{{RecordRedaction.Version}},"marker":"{{marker}}"}""";

    private static string PathOf(SandboxHost host, RunId id) => RunDetailStore.Absolute(host.Paths, RunDetailStore.RelativePath(id));

    private static RunExportPage Export(SandboxHost host, RunExportRequest request) => RunExport.Page(host.Paths, host.Files, new BootClock("boot", 1), request);

    private static string SourceOf(SandboxHost host) => SourceIdentity.Read(host.Paths, host.Files).Id!;

    /// <summary>One collection, as the extension does it: ask with what the database has, store what comes.</summary>
    private static StoreAddReport Collect(HistoryStore store, SandboxHost host, string name = "machine", DateTimeOffset? now = null) =>
        store.Add(Export(host, store.Request(SourceOf(host))), name, now ?? Now);

    private static string? Stored(HistoryStore store, SandboxHost host, RunId run) =>
        store.Detail(SourceOf(host), run) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    [Fact]
    [Critical]
    public void Runs_with_one_id_on_two_machines_stay_apart_and_a_repeated_collection_adds_nothing()
    {
        // Two machines may start a run in the same second under the same process id.
        var run = Record(_one, Day, "first machine");
        Record(_two, Day, "second machine").Should().Be(run);
        Record(_two, Day.AddHours(1), "more");

        using (var store = HistoryStore.Open(DatabaseFile))
        {
            Collect(store, _one, "a").Added.Should().Be(1);
            Collect(store, _two, "b").Added.Should().Be(2);
        }

        using var again = HistoryStore.Open(DatabaseFile);
        Collect(again, _two, "b renamed").Should().Be(new StoreAddReport(1, SourceOf(_two), 0, 0, 0, 0, null));
        again.Add(Export(_two, new RunExportRequest(1, null, null, null)), "b renamed", Now).Same.Should().Be(2, "a page that comes twice changes nothing");
        Stored(again, _one, run).Should().Be(Detail("first machine"));
        Stored(again, _two, run).Should().Be(Detail("second machine"));
        again.Sources().Select(s => (s.Id, s.Name, s.Runs, s.WithoutDetail)).Should().Equal((SourceOf(_one), "a", 1, 0), (SourceOf(_two), "b renamed", 2, 0));
    }

    [Fact]
    [Critical]
    public void A_complete_run_survives_a_lost_and_a_different_copy_and_an_incomplete_one_is_completed()
    {
        var (kept, late) = (Record(_one, Day, "kept"), Record(_one, Day.AddHours(1), "late"));
        File.Delete(PathOf(_one, late));
        using var store = HistoryStore.Open(DatabaseFile);
        Collect(store, _one);
        store.Sources().Single().WithoutDetail.Should().Be(1);

        File.WriteAllText(PathOf(_one, late), Detail("found"));
        File.Delete(PathOf(_one, kept));
        Collect(store, _one).Updated.Should().Be(1);
        store.Add(Export(_one, new RunExportRequest(1, null, null, null)), "machine", Now);
        Stored(store, _one, late).Should().Be(Detail("found"));
        Stored(store, _one, kept).Should().Be(Detail("kept"), "the machine has lost it, this PC has not");

        File.WriteAllText(PathOf(_one, kept), Detail("another"));
        Collect(store, _one).Conflicts.Should().Be(1);
        Stored(store, _one, kept).Should().Be(Detail("kept"));
        Export(_one, store.Request(SourceOf(_one))).Runs.Should().BeEmpty("the other copy is kept too and is not sent for ever");
        store.Sources().Single().Conflicts.Should().Be(1);
    }

    [Fact]
    [Critical]
    public void A_page_with_a_damaged_detail_stores_nothing()
    {
        Record(_one, Day, "good");
        Record(_one, Day.AddHours(1), "bad");
        var page = Export(_one, new RunExportRequest(1, null, null, null));
        var damaged = page with { Runs = [page.Runs[0], page.Runs[1] with { Detail = page.Runs[1].Detail with { Gzip = page.Runs[0].Detail.Gzip } }] };
        using var store = HistoryStore.Open(DatabaseFile);

        store.Invoking(s => s.Add(damaged, "machine", Now)).Should().Throw<StoreException>().WithMessage($"*{page.Runs[1].Line.RunId}*");
        store.Sources().Should().BeEmpty();

        store.Add(page, "machine", Now).Added.Should().Be(2);
    }

    [Fact]
    [Critical]
    public void Runs_that_a_machine_deleted_before_they_were_collected_are_told_as_a_gap()
    {
        Record(_one, Day, "a");
        using var store = HistoryStore.Open(DatabaseFile);
        Collect(store, _one, now: Day.AddHours(1));
        Record(_one, Day.AddHours(2), "b");
        Collect(store, _one, now: Day.AddHours(3));
        store.Sources().Single().Gaps.Should().BeEmpty("the machine still has a run from before the last collection");

        // The machine cleaned its history while this PC was off for a hundred days.
        File.Delete(RunHistory.File(_one.Paths));
        Record(_one, Day.AddDays(100), "c");
        Collect(store, _one, now: Day.AddDays(101));

        var source = store.Sources().Single();
        source.Gaps.Should().Equal(new StoreGap(Day.AddHours(3), Day.AddDays(100)));
        source.Runs.Should().Be(3, "what was collected stays when the machine deletes it");
    }

    [Fact]
    [Critical]
    public void A_database_of_another_program_or_of_a_newer_version_is_refused_and_not_changed()
    {
        var foreign = Path.Combine(_folder, "foreign.db");
        using (var db = Sqlite.Open(foreign, readOnly: false, TimeSpan.Zero))
        {
            db.Run("CREATE TABLE theirs (x)");
        }

        var open = () => HistoryStore.Open(foreign);
        open.Should().Throw<StoreException>().WithMessage("*another program*");
        using (var db = Sqlite.Open(foreign, readOnly: true, TimeSpan.Zero))
        {
            db.Query("SELECT name FROM sqlite_master", static row => row.Text(0)).Should().Equal("theirs");
        }

        HistoryStore.Open(DatabaseFile).Dispose();
        using (var db = Sqlite.Open(DatabaseFile, readOnly: false, TimeSpan.Zero))
        {
            db.Run("PRAGMA user_version = 99");
        }

        var newer = () => HistoryStore.Open(DatabaseFile);
        newer.Should().Throw<StoreException>().WithMessage("*newer version*");
    }
}
