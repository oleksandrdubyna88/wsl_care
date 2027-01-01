using System.Text;

using FluentAssertions;

using WslCare.Core.Actions.Engine;
using WslCare.Core.History;
using WslCare.Core.Records;
using WslCare.Core.Store;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Store;

/// <summary>
/// The place of the database (#285) on real folders and the system's SQLite: one write puts a database in use, whatever stops before it changes
/// nothing, and a backup that is merged in takes nothing away.
/// </summary>
public sealed class StoreFilesTests : IDisposable
{
    private static readonly DateTimeOffset Day = new(2026, 10, 2, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = Day.AddDays(30);

    private readonly SandboxHost _pc = new("store-pc");
    private readonly SandboxHost _server = new("store-server");
    private readonly StorePlace _place;
    private readonly StoreFiles _store;

    public StoreFilesTests()
    {
        _place = new StorePlace(_pc.Paths, _pc.Files);
        _store = new StoreFiles(_pc.Paths, _pc.Files, _place, TimeSpan.Zero);
    }

    public void Dispose()
    {
        _pc.Dispose();
        _server.Dispose();
    }

    private string Folder(string name) => Path.Combine(_pc.Root.Path, name);

    private string SourceId => SourceIdentity.Read(_server.Paths, _server.Files).Id!;

    private RunId Record(DateTimeOffset at, string marker)
    {
        var id = RunId.New(at, 5);
        RunRecorder.Record(_server.Paths, _server.Files, id, Encoding.UTF8.GetBytes(Detail(marker)), (relative, _) => new RunRecord(1, id, RunTrigger.Timer, at, at, RunOutcome.Completed, [], RecordedKind.Collect) { Detail = relative });
        return id;
    }

    private static string Detail(string marker) => $$"""{"redaction":{{RecordRedaction.Version}},"marker":"{{marker}}"}""";

    private StorePage Everything() => StorePage.Of(RunExport.Page(_server.Paths, _server.Files, new BootClock("boot", 1), new RunExportRequest(1, null, null, null)));

    /// <summary>A database file with what the server has now, collected at <paramref name="at"/>.</summary>
    private string Collected(string file, DateTimeOffset at)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var store = HistoryStore.Open(file);
        store.Add(Everything(), "server", at);
        return file;
    }

    private string InUse(DateTimeOffset at) => Collected(_place.Read().Database, at);

    private StoreMoveReport Move(string to, DriveType drive = DriveType.Fixed, string? synced = null) => _store.Move(to, _ => drive, synced is null ? [] : [synced], Now);

    private static IReadOnlyList<string> Contents(string database, string source, RunId run)
    {
        using var store = HistoryStore.OpenToRead(database);
        using var raw = Sqlite.Open(database, readOnly: true, TimeSpan.Zero);
        return [Encoding.UTF8.GetString(store.Detail(source, run)!), .. raw.Query("SELECT digest FROM conflict", static row => row.Text(0))];
    }

    [Fact]
    [Critical]
    public void A_moved_database_is_used_from_then_on_and_only_the_old_one_is_removed()
    {
        var run = Record(Day, "text");
        var old = InUse(Now);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(old)!, "notes.txt"), "the person's own");

        // A move that was stopped before its last step left a file there.
        var left = Collected(Path.Combine(Folder("new"), HistoryStore.FileName), Now);
        var moved = Move(Folder("new"));

        moved.To.Should().NotBe(left).And.Be(_place.Read().Database);
        Contents(moved.To, SourceId, run).Should().Equal(Detail("text"));
        File.Exists(old).Should().BeTrue("the person removes it");

        _store.Discard().Removed.Should().Equal(old);
        Directory.GetFiles(Path.GetDirectoryName(old)!).Should().ContainSingle().Which.Should().EndWith("notes.txt");
        File.Exists(moved.To).Should().BeTrue();
        _store.Discard().Removed.Should().BeEmpty();
    }

    [Fact]
    [Critical]
    public void The_database_in_use_is_never_removed_although_a_stopped_discard_left_its_name_in_the_list()
    {
        var run = Record(Day, "text");
        var first = InUse(Now);
        Move(Folder("new"));

        // The discard deleted the first database, stopped before it wrote the place, and left a log of it.
        File.Delete(first);
        File.WriteAllText(first + "-wal", "a log of the removed one");
        var back = Move(Path.GetDirectoryName(first)!).To;
        back.Should().NotBe(first);
        _place.Write(_place.Read() with { Old = [first, back] });

        _store.Discard().Removed.Should().Equal(first);

        Contents(back, SourceId, run).Should().Equal(Detail("text"));
        _place.Read().Should().BeEquivalentTo(new StorePlaceFile(1, back, []));
    }

    [Fact]
    [Critical]
    public void An_old_database_with_something_that_the_one_in_use_does_not_have_is_not_removed()
    {
        var run = Record(Day, "text");
        var old = InUse(Now);
        Move(Folder("new"));
        File.WriteAllText(RunDetailStore.Absolute(_server.Paths, RunDetailStore.RelativePath(run)), Detail("another text of the same run"));
        Collected(old, Now);

        _store.Invoking(s => s.Discard()).Should().Throw<StoreInputException>().WithMessage("*merge it first*");
        _store.Merge(old, Now).Conflicts.Should().Be(1);
        _store.Discard().Removed.Should().Equal(old);
    }

    [Fact]
    [Critical]
    public void A_healthy_old_database_is_not_removed_while_the_one_in_use_is_damaged()
    {
        Record(Day, "text");
        var old = InUse(Now);
        File.WriteAllBytes(Move(Folder("new")).To, [.. Enumerable.Repeat((byte)'x', 5000)]);

        _store.Invoking(s => s.Discard()).Should().Throw<SqliteException>();

        File.Exists(old).Should().BeTrue();
    }

    [Fact]
    [Critical]
    public void Before_the_first_collection_the_place_can_be_chosen_and_a_read_only_backup_be_taken_in()
    {
        var run = Record(Day, "text");
        var backup = Collected(Path.Combine(Folder("new"), HistoryStore.FileName), Now);
        File.SetAttributes(backup, FileAttributes.ReadOnly);
        try
        {
            var moved = Move(Folder("new"));
            moved.To.Should().NotBe(backup, "the file there is not this PC's database");
            _place.Read().Should().BeEquivalentTo(new StorePlaceFile(1, moved.To, []));

            _store.Merge(backup, Now).Added.Should().Be(1);
            Contents(moved.To, SourceId, run).Should().Equal(Detail("text"));
            Directory.GetFiles(_pc.Root.Path, "merge*", SearchOption.AllDirectories).Should().BeEmpty();
        }
        finally
        {
            File.SetAttributes(backup, FileAttributes.Normal);
        }
    }

    [Fact]
    [Critical]
    public void A_folder_that_cannot_hold_the_database_is_refused_and_nothing_changes()
    {
        Record(Day, "text");
        var old = InUse(Now);
        foreach (var (move, why) in new (Func<StoreMoveReport>, string)[]
                 {
                     (() => Move("relative"), "*full path*"), (() => Move(Folder("nas"), DriveType.Network), "*network drive*"),
                     (() => Move(Folder(Path.Combine("cloud", "history")), synced: Folder("cloud")), "*cloud program*"), (() => Move(Path.GetDirectoryName(old)! + Path.DirectorySeparatorChar), "*already*"),
                 })
        {
            move.Should().Throw<StoreInputException>().WithMessage(why);
        }

        _place.Read().Should().BeEquivalentTo(new StorePlaceFile(1, old, []));
        Directory.Exists(Folder("nas")).Should().BeFalse();
    }

    [Fact]
    [Critical]
    public void A_link_to_a_folder_of_a_cloud_program_does_not_hide_it()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a link needs a right there that the account of a test does not have");
        Record(Day, "text");
        InUse(Now);
        Directory.CreateDirectory(Folder("cloud"));
        Directory.CreateSymbolicLink(Folder("link"), Folder("cloud"));

        this.Invoking(t => t.Move(Path.Combine(Folder("link"), "new"), synced: Folder("cloud"))).Should().Throw<StoreInputException>().WithMessage("*cloud program*");
    }

    [Fact]
    [Critical]
    public void A_place_that_does_not_read_is_never_replaced_by_the_default_one()
    {
        Record(Day, "text");
        InUse(Now);
        Move(Folder("new"));
        var file = Directory.GetFiles(_pc.Root.Path, "store.json", SearchOption.AllDirectories).Single();
        foreach (var damaged in new[] { "{", "{}", """{"schemaVersion":1,"database":"history.db","old":[]}""", """{"schemaVersion":2,"database":"/x/history.db","old":[]}""" })
        {
            File.WriteAllText(file, damaged);
            _place.Invoking(p => p.Read()).Should().Throw<StoreException>();
            _store.Invoking(s => s.Discard()).Should().Throw<StoreException>();
        }
    }

    [Fact]
    [Critical]
    public void While_one_window_works_on_the_database_another_one_changes_nothing()
    {
        using (_place.Lock(TimeSpan.Zero))
        {
            _store.Invoking(s => s.Discard()).Should().Throw<StoreBusyException>();
        }

        _store.Discard().Removed.Should().BeEmpty();
    }

    [Fact]
    [Critical]
    public void A_backup_and_a_newer_database_give_the_same_whichever_is_merged_into_the_other()
    {
        // The backup has the first text of a run and a run that the machine deleted later. The database has another text of the first one.
        var (changed, gone) = (Record(Day, "first"), Record(Day.AddHours(1), "gone"));
        var backup = Collected(Path.Combine(Folder("backup"), "a.db"), Day.AddDays(1));
        File.WriteAllText(RunDetailStore.Absolute(_server.Paths, RunDetailStore.RelativePath(changed)), Detail("second"));
        File.Delete(RunDetailStore.Absolute(_server.Paths, RunDetailStore.RelativePath(gone)));
        Record(Day.AddDays(2), "new");
        var database = InUse(Day.AddDays(3));
        var copy = Collected(Path.Combine(Folder("other"), "b.db"), Day.AddDays(3));

        _store.Merge(backup, Now).Should().Be(new StoreMergeReport(1, 0, 1, 0, 1, null));
        using (var other = HistoryStore.Open(backup))
        using (var same = HistoryStore.OpenToRead(copy))
        {
            // What is in the write-ahead log of a backup counts too: this one is open, so its log is not written back.
            other.Merge(same, Now);
            _store.Merge(backup, Now).Should().Be(new StoreMergeReport(1, 0, 0, 2, 1, null));
            using var ours = HistoryStore.OpenToRead(database);
            ours.Sources().Should().BeEquivalentTo(other.Sources());
            ours.Sources().Single().Should().Match<StoreSource>(s => s.Runs == 3 && s.WithoutDetail == 0 && s.Conflicts == 1 && s.Since == Day && s.Collected == Day.AddDays(3));
        }

        Contents(database, SourceId, gone)[0].Should().Be(Detail("gone"), "only the backup had it");
        var (ours1, theirs1) = (Contents(database, SourceId, changed), Contents(backup, SourceId, changed));
        ours1[0].Should().Be(Detail("second"), "the one in use stays, the other is beside it");
        theirs1[0].Should().Be(Detail("first"));
        ours1.Should().HaveCount(2);
        theirs1.Should().HaveCount(2).And.NotContain(ours1[1], "each has the other's text beside its own");
        Directory.GetFiles(_pc.Root.Path, "merge*", SearchOption.AllDirectories).Should().BeEmpty();
    }

    [Fact]
    [Critical]
    public void Damage_that_the_merge_itself_would_not_meet_is_found_before_it()
    {
        for (var i = 0; i < 60; i++)
        {
            Record(Day.AddMinutes(i), new string('t', 50) + Guid.NewGuid());
        }

        var backup = Collected(Path.Combine(Folder("backup"), "a.db"), Now);
        var database = InUse(Now);
        var bytes = File.ReadAllBytes(database);
        bytes.AsSpan(bytes.Length / 2, 4096).Fill(0xff);
        File.WriteAllBytes(database, bytes);

        _store.Merge(backup, Now).Should().Match<StoreMergeReport>(r => r.SetAside == database && r.Added == 60);
    }

    [Fact]
    [Critical]
    public void A_damaged_database_stays_as_it_is_and_a_new_one_starts_from_the_backup()
    {
        var run = Record(Day, "text");
        var backup = Collected(Path.Combine(Folder("backup"), "a.db"), Now);
        var database = InUse(Now);
        File.WriteAllBytes(database, [.. Enumerable.Repeat((byte)'x', 5000)]);

        _store.Merge(backup, Now).SetAside.Should().Be(database);

        File.ReadAllBytes(database).Should().HaveCount(5000).And.OnlyContain(b => b == (byte)'x');
        _store.Merge(backup, Now).SetAside.Should().BeNull("the new one is well");
        _place.Read().Old.Should().Equal(database);
        Contents(_place.Read().Database, SourceId, run).Should().Equal(Detail("text"));
        _store.Discard().Removed.Should().Equal(database);
    }

    [Fact]
    [Critical]
    public void A_backup_that_cannot_be_used_or_a_database_of_a_newer_version_changes_nothing()
    {
        Record(Day, "text");
        var backup = Collected(Path.Combine(Folder("backup"), "a.db"), Now);
        var database = InUse(Now);
        var damaged = Path.Combine(Folder("backup"), "damaged.db");
        File.WriteAllText(damaged, new string('x', 5000));
        foreach (var file in new[] { damaged, database, Path.Combine(Folder("backup"), "none.db"), "a.db" })
        {
            _store.Invoking(s => s.Merge(file, Now)).Should().Throw<StoreInputException>();
        }

        using (var raw = Sqlite.Open(database, readOnly: false, TimeSpan.Zero))
        {
            raw.Run("PRAGMA user_version = 99");
        }

        _store.Invoking(s => s.Merge(backup, Now)).Should().Throw<StoreException>().WithMessage("*newer version*");
        _place.Read().Should().BeEquivalentTo(new StorePlaceFile(1, database, []));
        Directory.GetFiles(_pc.Root.Path, "merge*", SearchOption.AllDirectories).Should().BeEmpty();
    }

    /// <summary>The days that two databases cover, as "from-to"; the gaps that stay.</summary>
    [Theory]
    [Critical]
    [InlineData("0-20 80-100", "40-60", "20-40 60-80")]
    [InlineData("0-20 80-100", "10-90", "")]
    [InlineData("0-20 80-100", "20-50", "50-80")]
    [InlineData("0-20", "50-60", "20-50")]
    [InlineData("0-20 30-40", "0-20 35-50", "20-30")]
    public void A_gap_stays_only_where_no_database_has_the_time(string one, string two, string gaps)
    {
        static StoreGap Span(string text) => text.Split('-') is [var from, var to] ? new StoreGap(Day.AddDays(int.Parse(from, null)), Day.AddDays(int.Parse(to, null))) : throw new ArgumentException(text);
        static StoreGap[] Spans(string text) => [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Span)];
        static Coverage Covered(string text) => Spans(text) is var spans ? new Coverage(spans[0].From, spans[^1].To, [.. spans.Zip(spans.Skip(1), (a, b) => new StoreGap(a.To, b.From))]) : null!;

        foreach (var joined in new[] { Coverage.Join([Covered(one), Covered(two)]), Coverage.Join([Covered(two), Covered(one)]) })
        {
            joined.Gaps.Should().Equal(Spans(gaps));
            joined.Since.Should().Be(Day);
        }
    }
}
