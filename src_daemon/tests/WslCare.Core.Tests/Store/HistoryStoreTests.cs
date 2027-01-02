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
        store.Add(StorePage.Of(Export(host, store.Request(SourceOf(host)))), name, now ?? Now);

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
        again.Add(StorePage.Of(Export(_two, new RunExportRequest(1, null, null, null))), "b renamed", Now).Same.Should().Be(2, "a page that comes twice changes nothing");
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
        store.Add(StorePage.Of(Export(_one, new RunExportRequest(1, null, null, null))), "machine", Now);
        Stored(store, _one, late).Should().Be(Detail("found"));
        Stored(store, _one, kept).Should().Be(Detail("kept"), "the machine has lost it, this PC has not");

        File.WriteAllText(PathOf(_one, kept), Detail("another"));
        Collect(store, _one).Conflicts.Should().Be(1);
        Stored(store, _one, kept).Should().Be(Detail("kept"));
        Export(_one, store.Request(SourceOf(_one))).Runs.Should().BeEmpty("the other copy is kept too and is not sent for ever");
        store.Add(StorePage.Of(Export(_one, new RunExportRequest(1, null, null, null))), "machine", Now).Conflicts.Should().Be(1, "the same page again");
        store.Sources().Single().Conflicts.Should().Be(1);
    }

    [Fact]
    [Critical]
    public void A_damaged_page_is_refused_before_it_reaches_the_database()
    {
        Record(_one, Day, "good");
        Record(_one, Day.AddHours(1), "bad");
        var page = Export(_one, new RunExportRequest(1, null, null, null));
        RunExportPage With(Func<ExportedDetail, ExportedDetail> change) => page with { Runs = [page.Runs[0], page.Runs[1] with { Detail = change(page.Runs[1].Detail) }] };
        const string digestOfNothing = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

        foreach (var (damaged, why) in new (RunExportPage, string)[]
                 {
                     (With(d => d with { Gzip = page.Runs[0].Detail.Gzip }), $"*{page.Runs[1].Line.RunId}*"), (With(d => d with { Gzip = "!!!" }), "*damaged*"),
                     (With(d => d with { Gzip = null, Bytes = 0, Digest = digestOfNothing }), "*damaged*"), (page with { Side = null! }, "*not a page*"),
                     (page with { SchemaVersion = 2 }, "*not a page*"), (page with { Source = new SourceReport("a name", null) }, "*no runs*"), (page with { Problem = "no history" }, "*no history*"),
                 })
        {
            FluentActions.Invoking(() => StorePage.Of(damaged)).Should().Throw<PageException>().WithMessage(why);
        }

        // Of an incomplete detail only the state counts, whatever comes with it.
        using var store = HistoryStore.Open(DatabaseFile);
        store.Add(StorePage.Of(With(d => d with { State = ExportState.TooLarge, Gzip = "!!!" })), "machine", Now).Added.Should().Be(2);
        store.Sources().Single().WithoutDetail.Should().Be(1);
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
    public void A_database_of_another_program_or_of_a_newer_version_is_refused_and_keeps_every_byte()
    {
        string Made(string name, params string[] statements)
        {
            var file = Path.Combine(_folder, name);
            using var db = Sqlite.Open(file, readOnly: false, TimeSpan.Zero);
            foreach (var statement in statements)
            {
                db.Run(statement);
            }

            return file;
        }

        void Refused(string file, string why)
        {
            var before = File.ReadAllBytes(file);
            var open = () => HistoryStore.Open(file);
            open.Should().Throw<StoreException>().WithMessage(why);
            File.ReadAllBytes(file).Should().Equal(before);
        }

        Refused(Made("foreign.db", "CREATE TABLE theirs (x)"), "*another program*");
        Refused(Made("emptied.db", "CREATE TABLE theirs (x)", "DROP TABLE theirs"), "*another program*");
        Refused(Made("numbered.db", "PRAGMA user_version = 99"), "*another program*");
        HistoryStore.Open(DatabaseFile).Dispose();
        Refused(Made(HistoryStore.FileName, "PRAGMA journal_mode = DELETE", "PRAGMA user_version = 99"), "*newer version*");
    }

    [Fact]
    [Critical]
    public void A_newer_redaction_rule_replaces_what_is_held_and_an_older_one_is_ignored()
    {
        Record(_one, Day, "text");
        var page = Export(_one, new RunExportRequest(1, null, null, null));
        RunExportPage Under(int rule, string marker)
        {
            File.WriteAllText(PathOf(_one, page.Runs[0].Line.RunId), Detail(marker));
            return Export(_one, new RunExportRequest(1, null, null, null)) with { Redaction = rule };
        }

        using var store = HistoryStore.Open(DatabaseFile);
        store.Add(StorePage.Of(page), "machine", Now);
        store.Add(StorePage.Of(Under(RecordRedaction.Version + 1, "newer rule")), "machine", Now).Updated.Should().Be(1);
        store.Add(StorePage.Of(Under(RecordRedaction.Version, "older rule")), "machine", Now).Same.Should().Be(1);
        var held = store.Request(SourceOf(_one)).Held!.Single().Source;
        held.Should().NotBe(Export(_one, new RunExportRequest(1, null, null, null)).Runs[0].Detail.Source, "an ignored copy does not count as held");

        Stored(store, _one, page.Runs[0].Line.RunId).Should().Be(Detail("newer rule"));
        store.Sources().Single().Conflicts.Should().Be(0);
    }

    [Fact]
    [Critical]
    public void A_collection_that_stopped_half_way_does_not_hide_the_gap_before_it()
    {
        Record(_one, Day, "a");
        using var store = HistoryStore.Open(DatabaseFile);
        Collect(store, _one, now: Day.AddHours(1));
        File.Delete(RunHistory.File(_one.Paths));
        Record(_one, Day.AddDays(100), "b");
        var page = Export(_one, store.Request(SourceOf(_one)));

        store.Add(StorePage.Of(page with { Next = new RunCursor(page.Runs[0].Line.StartedAt, page.Runs[0].Line.RunId) }), "machine", Day.AddDays(101)).Next.Should().NotBeNull();
        store.Sources().Single().Collected.Should().Be(Day.AddHours(1));
        Collect(store, _one, now: Day.AddDays(102));
        Collect(store, _one, now: Day.AddDays(103));

        store.Sources().Single().Gaps.Should().Equal(new StoreGap(Day.AddHours(1), Day.AddDays(100)));
    }

    [Fact]
    [Critical]
    public async Task Two_windows_that_collect_at_once_lose_nothing_and_a_reader_does_not_wait()
    {
        foreach (var (host, hours) in new[] { (_one, 3), (_two, 4) })
        {
            for (var i = 0; i < hours; i++)
            {
                Record(host, Day.AddHours(i), "x");
            }
        }

        // All of them stand before the file that is not there yet, then before the write lock.
        SandboxHost[] hosts = [_one, _two, _one, _two];
        using var together = new Barrier(hosts.Length);
        await Task.WhenAll(hosts.Select(host => Task.Factory.StartNew(
            () =>
            {
                try
                {
                    together.SignalAndWait();
                    using var store = HistoryStore.Open(DatabaseFile);
                    var page = StorePage.Of(Export(host, store.Request(SourceOf(host))));
                    together.SignalAndWait();
                    store.Add(page, "machine", Now);
                }
                catch
                {
                    together.RemoveParticipant(); // the others go on, so the test shows this failure and does not hang
                    throw;
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default)));

        using var writer = Sqlite.Open(DatabaseFile, readOnly: false, TimeSpan.Zero);
        writer.Run("BEGIN IMMEDIATE");
        writer.Run("DELETE FROM run");
        using var reader = HistoryStore.OpenToRead(DatabaseFile);
        reader.Sources().Select(s => s.Runs).Should().BeEquivalentTo([3, 4]);
    }
}
