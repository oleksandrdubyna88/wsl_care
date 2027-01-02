using System.Text;

using FluentAssertions;

using WslCare.Core.Actions.Engine;
using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.History;
using WslCare.Core.Records;
using WslCare.Core.Store;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Store;

/// <summary>
/// The folder that several PCs share (#285), with two PCs, two servers, real files and the system's SQLite. On Windows the folder is reached
/// over the network when this PC offers its drive, as a CI runner does.
/// </summary>
public sealed class StoreShareTests : IDisposable
{
    private static readonly DateTimeOffset Day = new(2026, 10, 2, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = Day.AddDays(30);

    private static readonly LogPeriod Always = ((PeriodParse.Parsed)LogPeriod.Parse("2026-10-01..2026-10-05", Now)).Period;

    private readonly Machine _server = new("share-server");
    private readonly Machine _other = new("share-other");
    private readonly Pc _a = new("share-a");
    private readonly Pc _b = new("share-b");
    private readonly SandboxHost _nas = new("share-nas");

    private string Folder { get; }

    private string Shared => Path.Combine(Folder, "wsl-care", "history.db");

    public StoreShareTests()
    {
        var local = Path.Combine(_nas.Root.Path, "nas");
        Directory.CreateDirectory(local);
        var network = OperatingSystem.IsWindows() ? $@"\\localhost\{local[0]}${local[2..]}" : local;
        Folder = Directory.Exists(network) ? network : local;
    }

    public void Dispose()
    {
        foreach (var host in new IDisposable[] { _server, _other, _a, _b, _nas })
        {
            host.Dispose();
        }
    }

    private IReadOnlyList<string> Parts(string pc) => [.. Directory.GetFiles(Path.Combine(Folder, "wsl-care", "parts", pc)).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal)];

    private static IReadOnlyList<(string Name, int Runs)> Machines(string database)
    {
        using var store = HistoryStore.OpenToRead(database);
        return [.. store.Sources().Select(s => (s.Name, s.Runs))];
    }

    private static string[] PcsOf(StoreShareReport share) => [.. share.Pcs.Select(pc => $"{pc.Name}: {(pc.Problem is null ? string.Join(", ", pc.Sources.Select(s => s.Name)) : "problem")}")];

    [Fact]
    [Critical]
    public void Two_PCs_have_one_database_with_the_runs_of_both_and_a_machine_that_both_collect_is_in_it_once()
    {
        _server.Record(Day);
        _other.Record(Day);
        _a.Collect(_server);
        _b.Collect(_server);
        _b.Collect(_other);
        _a.Share.Set(Folder).Pcs.Should().BeEmpty();
        _b.Share.Set(Folder);

        PcsOf(_a.Copy().Share).Should().Equal("share-a: share-server");
        _server.Record(Day.AddHours(1));
        _b.Collect(_server);
        PcsOf(_b.Copy().Share).Should().Equal("share-a: share-server", "share-b: share-other, share-server");
        PcsOf(_a.Status()).Should().Equal(["share-a: share-server"], "the status tells the last copy and asks no folder");
        _a.Copy().NotReplaced.Should().BeNull();

        foreach (var database in new[] { Shared, _a.Place.Read().Share!.Database!, _b.Place.Read().Share!.Database! })
        {
            Machines(database).Should().Equal(("share-other", 1), ("share-server", 2));

            // Both machines have a run with the same number, and each answers for its own only.
            using var store = HistoryStore.OpenToRead(database);
            store.Sources().Should().OnlyContain(source => new StoredRunRecords(store, source.Id).Read(Always).Records.Count == source.Runs);
        }

        // The next copy leaves the new part and the one before it, and nothing of a copy that was stopped.
        var pc = _a.Place.Read().Share!.Pc;
        File.WriteAllText(Path.Combine(Folder, "wsl-care", "parts", pc, "00000001-0000000a.db.tmp"), "half");
        File.WriteAllText(Path.Combine(Folder, "wsl-care", "parts", pc, "00000000-mine.db"), "a file of the person");
        _a.Copy();
        Parts(pc).Should().HaveCount(3).And.OnlyContain(name => name.EndsWith(".db")).And.Contain("00000000-mine.db");
        _a.Share.Set(null).Should().Match<StoreShareReport>(s => s.Folder == null && s.Pcs.Count == 0);
        File.Exists(Shared).Should().BeTrue();
        _a.Share.Set(Folder).Pc.Should().Be(pc, "off and on again is the same PC");
    }

    [Fact]
    [Critical]
    public void A_copied_disk_gets_an_id_of_its_own_and_both_PCs_keep_their_runs()
    {
        _server.Record(Day);
        _other.Record(Day);
        _a.Collect(_server);
        _b.Collect(_other);
        _a.Share.Set(Folder);
        _a.Copy();
        _b.Place.Write(_b.Place.Read() with { Share = _a.Place.Read().Share! with { Database = null } });

        // Both publish a part with the same number before either sees the other's.
        _b.Files.BeforeUpload = () => _a.Copy();
        _b.Copy();
        _b.Files.BeforeUpload = null;
        _a.Copy();
        _b.Copy();
        _a.Copy();

        _a.Status().Pc.Should().NotBe(_b.Status().Pc);
        Machines(Shared).Should().Equal(("share-other", 1), ("share-server", 1));
        _a.Status().Pcs.Where(pc => pc.Id == _a.Status().Pc || pc.Id == _b.Status().Pc).Should().HaveCount(2);
    }

    [Fact]
    [Critical]
    public void A_copied_disk_is_seen_after_a_copy_of_its_own_that_failed()
    {
        _server.Record(Day);
        _a.Collect(_server);
        _b.Collect(_server);
        _a.Share.Set(Folder);
        _a.Copy();
        _b.Place.Write(_b.Place.Read() with { Share = _a.Place.Read().Share! with { Database = null, Pending = "00000009-0000000c.db" } });
        _a.Copy();

        _b.Copy();

        _b.Status().Pc.Should().NotBe(_a.Status().Pc);
    }

    [Fact]
    [Critical]
    public void A_PC_that_was_stopped_after_its_upload_and_failed_once_more_is_still_the_same_PC()
    {
        _server.Record(Day);
        _a.Collect(_server);
        var pc = _a.Share.Set(Folder).Pc;
        _a.Copy();

        // Stopped after the part had its name and before the PC wrote that down.
        var arrived = "00000002-0000000b.db";
        File.Copy(Path.Combine(Folder, "wsl-care", "parts", pc!, Parts(pc!)[0]), Path.Combine(Folder, "wsl-care", "parts", pc!, arrived));
        _a.Place.Write(_a.Place.Read() is var place ? place with { Share = place.Share! with { Pending = arrived } } : null!);
        _a.Files.BeforeUpload = () => throw new IOException("the folder is gone");
        _a.Invoking(a => a.Copy()).Should().Throw<IOException>();
        _a.Files.BeforeUpload = null;
        var half = Path.Combine(Folder, "wsl-care", "parts", pc!, _a.Place.Read().Share!.Pending + ".tmp");
        File.WriteAllText(half, "half");

        _a.Copy().Share.Pcs.Should().ContainSingle().Which.Id.Should().Be(pc);
        Parts(pc!).Should().HaveCount(2).And.Contain(arrived);
        File.Exists(half).Should().BeFalse();
    }

    [Fact]
    [Critical]
    public void A_damaged_part_of_another_PC_leaves_it_in_the_list_and_a_folder_that_is_gone_leaves_everything_here()
    {
        _server.Record(Day);
        _other.Record(Day);
        _a.Collect(_server);
        _b.Collect(_other);
        _a.Share.Set(Folder);
        _b.Share.Set(Folder);
        _b.Copy();
        _a.Copy();
        var pc = _b.Status().Pc!;
        foreach (var damaged in new[] { new string('x', 5000), string.Empty })
        {
            File.WriteAllText(Path.Combine(Folder, "wsl-care", "parts", pc, Parts(pc)[^1]), damaged);
            PcsOf(_a.Copy().Share).Should().Equal("share-a: share-server", "share-b: problem");
        }

        Machines(Shared).Should().Equal(("share-server", 1));
        _b.Copy();
        PcsOf(_a.Copy().Share).Should().Equal("share-a: share-server", "share-b: share-other");

        var before = _a.Status();
        Directory.Move(Folder, Folder + "-off");
        _a.Invoking(a => a.Copy()).Should().Throw<IOException>().WithMessage("*does not answer*");
        _a.Status().Should().BeEquivalentTo(before);
        Machines(_a.Place.Read().Database).Should().Equal(("share-server", 1));
    }

    [Fact]
    [Critical]
    public void A_move_of_the_database_while_a_copy_runs_is_kept_and_a_second_copy_is_refused()
    {
        _server.Record(Day);
        _a.Collect(_server);
        _a.Share.Set(Folder);
        var target = Path.Combine(_a.Root, "moved");
        var mine = Path.Combine(target, "shared-a.db");
        Directory.CreateDirectory(target);
        File.WriteAllText(mine, "a file of the person");
        _a.Files.BeforeUpload = () =>
        {
            _a.Files.BeforeUpload = null;
            _a.Move(target);
            _a.Invoking(a => a.Copy()).Should().Throw<StoreBusyException>();
            _a.Invoking(a => a.Share.Set(null)).Should().Throw<StoreBusyException>();
        };

        PcsOf(_a.Copy().Share).Should().Equal("share-a: share-server");

        _a.Place.Read().Database.Should().StartWith(target);
        _a.Status().Folder.Should().Be(Folder);
        _a.Copy();
        _a.Copy();
        File.ReadAllText(mine).Should().Be("a file of the person");
    }

    [Fact]
    [Critical]
    public void The_database_in_use_is_never_in_the_place_of_the_shared_one()
    {
        _server.Record(Day);
        _a.Collect(_server);
        _a.Share.Set(Folder);
        var inside = Path.Combine(Folder, "wsl-care");

        _a.Invoking(a => a.Move(inside)).Should().Throw<StoreInputException>();

        // A link leads there, which a move does not see.
        _a.Move(Path.Combine(_a.Root, "moved"));
        var database = _a.Place.Read().Database;
        Directory.CreateDirectory(inside);
        File.Copy(database, Path.Combine(inside, "history.db"));
        _a.Place.Write(_a.Place.Read() with { Database = Path.Combine(inside, "history.db") });
        _a.Invoking(a => a.Copy()).Should().Throw<StoreInputException>();
        _a.Share.Set(null);
        _a.Invoking(a => a.Share.Set(Folder)).Should().Throw<StoreInputException>();
        Machines(Shared).Should().Equal(("share-server", 1));
    }

    [Fact]
    [Critical]
    public void A_folder_that_hangs_ends_the_command_and_another_one_hears_at_once_that_a_copy_runs()
    {
        using var answers = new ManualResetEventSlim();
        _a.Share.Set(Folder);
        _a.Files.BeforeLook = answers.Wait;
        var impatient = _a.ShareWith(new StoreShareWaits(TimeSpan.Zero, TimeSpan.FromMilliseconds(100), TimeSpan.FromMinutes(1)));

        impatient.Invoking(s => s.Copy("share-a", Now)).Should().Throw<IOException>().WithMessage("*did not answer*");

        // The call that hangs cannot be ended, so its lock stays too.
        _a.Invoking(a => a.Copy()).Should().Throw<StoreBusyException>();
        answers.Set();
    }

    [Fact]
    [Critical]
    public void A_folder_that_is_away_for_a_moment_ends_the_copy_and_the_database_with_the_runs_stays()
    {
        // It goes before the parts are listed, or between the list and the reading.
        _server.Record(Day);
        _a.Collect(_server);
        _a.Share.Set(Folder);
        _a.Copy();
        _a.Files.Away = true;

        _a.Invoking(a => a.Copy()).Should().Throw<IOException>().WithMessage("*not whole*");

        PcsOf(_a.Status()).Should().Equal("share-a: share-server");
        Machines(Shared).Should().Equal(("share-server", 1));
        _a.Files.Away = false;
        _a.Files.Gone = true;
        _a.Invoking(a => a.Copy()).Should().Throw<IOException>().WithMessage("*stopped answering*");
        PcsOf(_a.Status()).Should().Equal("share-a: share-server");
        Machines(Shared).Should().Equal(("share-server", 1));
        _a.Files.Gone = false;
        _a.Copy().NotReplaced.Should().BeNull();
    }

    [Fact]
    [Critical]
    public void A_copy_that_could_not_replace_the_shared_database_says_so_and_stays_due()
    {
        _server.Record(Day);
        _a.Collect(_server);
        _a.Share.Set(Folder);
        Directory.CreateDirectory(Shared);

        _a.Copy().Should().Match<StoreCopyReport>(copy => copy.NotReplaced != null && copy.Share.Copied == null);

        Directory.Delete(Shared);
        _a.Copy().Share.Copied.Should().Be(Now);
    }

    [Fact]
    [Critical]
    public void A_PC_without_runs_gets_the_runs_of_the_others_and_never_replaces_them_with_nothing()
    {
        _b.Share.Set(Folder);
        _b.Copy().Should().Match<StoreCopyReport>(copy => copy.NotReplaced == null && copy.Share.Copied == Now);
        File.Exists(Shared).Should().BeFalse("nobody has a run yet");
        _server.Record(Day);
        _a.Collect(_server);
        _a.Share.Set(Folder);
        _a.Copy();

        PcsOf(_b.Copy().Share).Should().Equal("share-a: share-server");
        _b.Files.Away = true;
        _b.Invoking(b => b.Copy()).Should().Throw<IOException>().WithMessage("*not whole*");
        PcsOf(_b.Status()).Should().Equal("share-a: share-server");

        Machines(Shared).Should().Equal(("share-server", 1));
    }

    [Fact]
    [Critical]
    public void Another_folder_starts_without_the_PCs_of_the_one_before()
    {
        _server.Record(Day);
        _a.Collect(_server);
        _a.Share.Set(Folder);
        _a.Copy();
        var second = Path.Combine(_nas.Root.Path, "second");
        _a.Invoking(a => a.Share.Set(second)).Should().Throw<IOException>();
        _a.Status().Folder.Should().Be(Folder);
        Directory.CreateDirectory(second);

        _a.Share.Set(second).Should().Match<StoreShareReport>(s => s.Folder == second && s.Pcs.Count == 0 && s.Copied == null);
        _a.Invoking(a => a.Share.Set("relative")).Should().Throw<StoreInputException>();

        // Back in the first one it knows its own parts, whatever it published in the second.
        var pc = _a.Copy().Share.Pc!;
        _a.Copy();
        var other = Guid.NewGuid().ToString("D");
        _a.Place.Write(_a.Place.Read() is var known ? known with { Share = known.Share! with { Pc = other } } : null!);
        _a.Copy().Share.Pc.Should().Be(other, "a copied disk was met in the second folder");
        _a.Share.Set(null);
        _a.Share.Set(Folder + Path.DirectorySeparatorChar);
        _a.Copy().Share.Pcs.Should().ContainSingle().Which.Id.Should().Be(pc);
        Parts(pc).Should().HaveCount(2);
    }

    /// <summary>A server with runs.</summary>
    private sealed class Machine(string name) : IDisposable
    {
        private readonly SandboxHost _host = new(name);

        public string Name { get; } = name;

        public void Dispose() => _host.Dispose();

        public void Record(DateTimeOffset at)
        {
            var id = RunId.New(at, 5);
            RunRecorder.Record(_host.Paths, _host.Files, id, Encoding.UTF8.GetBytes($$"""{"redaction":{{RecordRedaction.Version}}}"""), (relative, _) => new RunRecord(1, id, RunTrigger.Timer, at, at, RunOutcome.Completed, [], RecordedKind.Collect) { Detail = relative });
        }

        public StorePage Page() => StorePage.Of(RunExport.Page(_host.Paths, _host.Files, new BootClock("boot", 1), new RunExportRequest(1, null, null, null)));
    }

    private sealed class Pc : IDisposable
    {
        private readonly SandboxHost _host;
        private readonly string _name;

        public Pc(string name)
        {
            (_name, _host) = (name, new SandboxHost(name));
            Files = new NetworkFiles(_host.Files);
            Place = new StorePlace(_host.Paths, _host.Files);
            Share = ShareWith(new StoreShareWaits(TimeSpan.Zero, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1)));
        }

        public StoreShare ShareWith(StoreShareWaits waits) => new(_host.Paths, Files, Place, waits);

        public NetworkFiles Files { get; }

        public StorePlace Place { get; }

        public StoreShare Share { get; }

        public string Root => _host.Root.Path;

        public void Dispose() => _host.Dispose();

        public void Collect(Machine server)
        {
            var database = Place.Read().Database;
            Directory.CreateDirectory(Path.GetDirectoryName(database)!);
            using var store = HistoryStore.Open(database);
            store.Add(server.Page(), server.Name, Now);
        }

        public StoreCopyReport Copy() => Share.Copy(_name, Now);

        public StoreShareReport Status() => StoreShare.Report(Place.Read().Share);

        public void Move(string folder) => new StoreFiles(_host.Paths, _host.Files, Place, TimeSpan.Zero).Move(folder, static _ => DriveType.Fixed, [], Now);
    }

    /// <summary>The moment in which a part has left this PC and is not in the folder yet.</summary>
    private sealed class NetworkFiles(IFileSystem inner) : DelegatingFileSystem(inner)
    {
        public Action? BeforeUpload { get; set; }

        public Action? BeforeLook { get; set; }

        /// <summary>The folder lists nothing and gives no error, as a network folder that does not answer.</summary>
        public bool Away { get; set; }

        /// <summary>The parts are listed and cannot be found a moment later.</summary>
        public bool Gone { get; set; }

        public override bool FileExists(string path) => !(Gone && path.Contains("parts", StringComparison.Ordinal)) && base.FileExists(path);

        public override IReadOnlyList<string> ListDirectories(string path) => Away ? [] : base.ListDirectories(path);

        public override bool DirectoryExists(string path)
        {
            BeforeLook?.Invoke();
            return base.DirectoryExists(path);
        }

        public override DeletionVerdict CopyFile(string from, string to, DeletionScope scope)
        {
            if (to.EndsWith(".db.tmp", StringComparison.Ordinal) && to.Contains("parts", StringComparison.Ordinal))
            {
                BeforeUpload?.Invoke();
            }

            return base.CopyFile(from, to, scope);
        }
    }
}
