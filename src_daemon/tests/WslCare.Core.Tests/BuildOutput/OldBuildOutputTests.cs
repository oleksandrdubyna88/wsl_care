using FluentAssertions;

using WslCare.Core.BuildOutput;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Folders;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.BuildOutput;

/// <summary>A24 (#241): what is old build output, what never is, and that a removal takes exactly what was judged.</summary>
public sealed class OldBuildOutputTests : IDisposable
{
    private const string Bin = BuildOutputWorld.Bin;
    private const string Obj = BuildOutputWorld.Obj;
    private const string Project = BuildOutputWorld.Project;

    /// <summary>One change to a project that would otherwise go, and why it then stays.</summary>
    private static readonly Dictionary<string, (Action<BuildOutputWorld> Change, string Reason)> Kept = new(StringComparer.Ordinal)
    {
        ["a young file in obj"] = (w => w.WrittenLater(Obj + "App.AssemblyInfo.cs", TimeSpan.FromDays(39)), KeepReasons.Young),
        ["a changed settings file"] = (w => w.Write(Bin + "appsettings.json", "{ \"a\": 2 }"), KeepReasons.Unproven),
        ["a library put there by hand"] = (w => w.Write(Project + "/bin/Release/lib/Vendor.dll", "the only copy"), KeepReasons.Unproven),
        ["a built library replaced later"] = (w => w.WrittenLater(Bin + "Lib.dll", TimeSpan.FromHours(1)), KeepReasons.Unproven),
        ["a built manifest edited later"] = (w => w.WrittenLater(Bin + "App.runtimeconfig.json", TimeSpan.FromHours(1)), KeepReasons.Unproven),
        ["a built library replaced before a later restore"] = (w => { w.WrittenLater(Bin + "Lib.dll", TimeSpan.FromHours(1)); w.Write(Project + "/obj/project.assets.json", "{}"); w.WrittenLater(Project + "/obj/project.assets.json", TimeSpan.FromHours(2)); }, KeepReasons.Unproven),
        ["a source written by hand in obj"] = (w => w.Write(Obj + "Customer.AssemblyInfo.cs", "the only copy"), KeepReasons.Unproven),
        ["a cache of a person in obj"] = (w => w.Write(Project + "/obj/backup/customer.cache.json", "the only copy"), KeepReasons.Unproven),
        ["notes named like a record"] = (w => w.Write(Project + "/obj/backup/customer.FileListAbsolute.txt", "the only copy"), KeepReasons.Unproven),
        ["a recorded file that is no program"] = (w => { w.Write(Bin + "notes", "edited"); w.Record(Bin + "notes"); }, KeepReasons.Unproven),
        ["a manifest of no library"] = (w => { w.Write(Bin + "customer.runtimeconfig.json", "edited"); w.Record(Bin + "customer.runtimeconfig.json"); }, KeepReasons.Unproven),
        ["a database"] = (w => w.Write(Bin + "app.db", "rows"), KeepReasons.NeverFile),
        ["a key"] = (w => w.Write(Obj + "signing.pfx", "key"), KeepReasons.NeverFile),
        ["an environment file"] = (w => w.Write(Bin + ".env.local", "X=1"), KeepReasons.NeverFile),
        ["a link"] = (w => w.Link(Bin + "data", "/home/me/data"), KeepReasons.Unreadable),
        ["a repository inside"] = (w => w.Write(Bin + "tool/.git/HEAD", "ref"), KeepReasons.NestedGit),
        ["a publish folder"] = (w => w.Write(Bin + "publish/App.dll", "App.dll"), KeepReasons.Publish),
        ["a file directly in bin"] = (w => w.Write(Project + "/bin/run.dll", "x"), KeepReasons.DirectFile),
        ["no record of a build"] = (w => File.Delete(w.OnDisk(Obj + "App.csproj.FileListAbsolute.txt")), KeepReasons.NoRecord),
        ["a tracked file"] = (w => w.Git("add", "-f", "App/bin/Debug/net10.0/App.dll"), KeepReasons.Tracked),
        ["no ignore rule"] = (w => w.Write("/home/me/git/repo/.gitignore", "bin/\n"), KeepReasons.NotIgnored),
        ["only a private ignore rule"] = (w => { w.Write("/home/me/git/repo/.gitignore", "bin/\n"); w.Write("/home/me/git/repo/.git/info/exclude", "obj/\n"); }, KeepReasons.NotIgnored),
        ["a process that works in it"] = (w => w.Link("/proc/100/cwd", Project + "/bin/Debug"), KeepReasons.InUse),
        ["a process that maps a file of it"] = (w => w.Write("/proc/100/maps", $"7f00-7f01 r--p 00000000 08:30 42    {Bin}App.dll\n"), KeepReasons.InUse),
        ["processes that cannot be seen"] = (w => File.Delete(w.OnDisk("/proc/self/cwd")), KeepReasons.ProcessesUnknown),
        ["a process that hides all but its command line"] = (w => w.Write("/proc/100/cmdline", $"{Bin}App\0--serve\0"), KeepReasons.InUse),
        ["a service that starts it"] = (w => w.Write("/home/me/.config/systemd/user/app.service", $"ExecStart=dotnet %h/git/repo/App/bin/Debug/net10.0/App.dll\n"), KeepReasons.Named),
        ["a service that works in its repository"] = (w => w.Write("/etc/systemd/system/app.service", "WorkingDirectory=/home/me/git/repo\nExecStart=/usr/bin/dotnet App/bin/Debug/net10.0/App.dll\n"), KeepReasons.Named),
        ["an MCP server of an agent"] = (w => w.Write("/home/me/.codex/config.toml", $"command = \"{Bin}App\""), KeepReasons.Named),
        ["a shell start-up file"] = (w => w.Write("/home/me/.bashrc", "alias app=\"$HOME/git/repo/App/bin/Debug/net10.0/App\"\n"), KeepReasons.Named),
        ["a link in a program folder"] = (w => w.Link("/home/me/.local/bin/app", "../../git/repo/App/bin/Debug/net10.0/App.dll"), KeepReasons.Named),
        ["a start-up file that is too long"] = (w => w.Write("/home/me/.bashrc", new string('#', 70_000)), KeepReasons.ReferencesUnknown),
    };

    public static TheoryData<string> KeptCases => [.. Kept.Keys];

    private readonly BuildOutputWorld _world = new();

    public void Dispose() => _world.Dispose();

    [Theory]
    [Critical]
    [MemberData(nameof(KeptCases))]
    public void A_project_stays_when_one_thing_speaks_against_it(string what)
    {
        Kept[what].Change(_world);

        var found = _world.Scan(s => s with { ReferenceFileMaxBytes = 65_536 }).Run(CancellationToken.None);

        found.Old.Should().BeEmpty(what);
        found.Units.Should().ContainSingle().Which.Kept.Should().Be(Kept[what].Reason);
    }

    /// <summary>#256: <c>walk.repositoryFolders</c> is for the report only. The same old project lies in <c>~/git</c> and in the named folder.</summary>
    [Fact]
    [Critical]
    public async Task A_folder_named_for_the_report_is_measured_and_never_cleaned()
    {
        _world.CopyRepositoryTo("/srv/git/repo");
        _world.Write("/etc/wsl-care/config.json", """{ "walk": { "repositoryFolders": ["/srv/git"] } }""");
        var before = Directory.GetFiles(_world.OnDisk("/srv"), "*", SearchOption.AllDirectories);
        var config = ConfigLoader.Load(_world.Paths, _world.Files).Config;

        var sample = await new FolderSizes(_world.Files, new RecordingCommandRunner(), TimeProvider.System)
            .MeasureAsync(_world.Paths, config.TextList(ConfigKeys.Walk.RepositoryFolders), TestContext.Current.CancellationToken);
        var found = _world.Scan().Run(CancellationToken.None);
        var removed = Clean(_world.Scan(), _world.Files);

        FolderSizes.NamedBuildOutput(sample).Should().ContainSingle().Which.Bytes.Should().BeGreaterThan(0);
        found.Units.Should().ContainSingle().Which.Project.Folder.Should().StartWith(_world.OnDisk("/home/me/git/"));
        removed.Files.Should().BeGreaterThan(0);
        Directory.GetFiles(_world.OnDisk("/srv"), "*", SearchOption.AllDirectories).Should().BeEquivalentTo(before);
        _world.Scan(paths: _world.Paths.WithProtectedHomes([_world.OnDisk("/srv")])).Run(CancellationToken.None).Old
            .Should().ContainSingle("only its place keeps the copy: in a home it would go").Which.Project.Folder.Should().StartWith(_world.OnDisk("/srv/git/"));
    }

    [Fact]
    [Critical]
    public void A_run_removes_exactly_the_old_build_output_and_nothing_else()
    {
        _world.Write("/home/me/git/repo/Other/Other.csproj", "<Project />");
        _world.Write("/home/me/git/repo/Other/bin/Debug/mine.txt", "not from a build");
        _world.Write("/home/me/git/repo/tools/bin/script.sh", "a bin folder without a project");
        _world.Write("/home/me/dotfiles/bashrc", "cd ~/git/repo; export PATH=~/git/repo/App/binaries:$PATH");
        _world.Link("/home/me/.bashrc", "dotfiles/bashrc");
        _world.Link("/etc/systemd/system/masked.service", "/dev/null");
        var before = _world.Everything();

        var report = Clean(_world.Scan(), _world.Files);

        before.Except(_world.Everything()).Should().OnlyContain(f => f.StartsWith(Project + "/bin/", StringComparison.Ordinal) || f.StartsWith(Project + "/obj/", StringComparison.Ordinal));
        Directory.Exists(_world.OnDisk(Project + "/bin")).Should().BeFalse();
        Directory.Exists(_world.OnDisk(Project + "/obj")).Should().BeFalse();
        report.Should().BeEquivalentTo(new { RunId = "run", StoppedBy = "", Projects = 1, Files = 12, Left = 0, Changed = 0, Failed = 0, Kept = new[] { new { Reason = KeepReasons.NoRecord, Projects = 1 } } });
    }

    [Fact]
    [Critical]
    public void A_project_that_git_takes_in_during_the_run_stays_and_a_run_without_time_removes_nothing()
    {
        var before = _world.Everything();
        var looks = 0;
        var later = new ChangingFolders(_world.Files, onLook: () => { if (++looks == 3) { _world.Git("add", "-f", "App/bin/Debug/net10.0/App.dll"); } });

        Clean(_world.Scan(), _world.Files, TimeSpan.Zero).Should().BeEquivalentTo(new { Projects = 0, Left = 1 });
        Clean(_world.Scan(folders: later), _world.Files).Should().BeEquivalentTo(new { Projects = 0, Changed = 1, Failed = 0 });
        _world.Everything().Should().Equal(before);
    }

    /// <summary>The second judgement takes longer than a look at the processes is good for, or than the run has.</summary>
    [Theory]
    [Critical]
    [InlineData(6, 1, 0)]
    [InlineData(600, 0, 1)]
    public void A_slow_second_judgement_sees_a_new_process_and_still_ends_with_an_answer(int seconds, int changed, int left)
    {
        var (before, clock, looks) = (_world.Everything(), new ManualTimeProvider(_world.Now) { SteppedTimestamps = true, DrivesTimers = true }, 0);
        var slow = new ChangingFolders(_world.Files, onLook: () =>
        {
            if (++looks == 3)
            {
                _world.Link("/proc/200/cwd", Project + "/bin/Debug");
                clock.Advance(TimeSpan.FromSeconds(seconds));
            }
        });

        Clean(_world.Scan(folders: slow), _world.Files, clock: clock).Should().BeEquivalentTo(new { Projects = 0, Changed = changed, Left = left, Failed = 0 });
        _world.Everything().Should().Equal(before);
    }

    /// <summary>A build that starts while the files go, and a run that ended inside <c>obj</c>.</summary>
    [Fact]
    [Critical]
    public void A_file_written_during_the_removal_stays_and_a_cut_run_is_finished_by_the_next()
    {
        var builds = new ChangingFolders(_world.Files, onRemoval: () => _world.Write(Bin + "New.dll", "a build has started"));
        Clean(_world.Scan(), builds).Should().BeEquivalentTo(new { Projects = 0, Changed = 0, Failed = 1 });
        File.Exists(_world.OnDisk(Bin + "New.dll")).Should().BeTrue();

        Directory.Delete(_world.OnDisk(Project + "/bin"), recursive: true);
        _world.Write(Project + "/obj/Release/App.AssemblyInfo.cs", "// a build without a record");
        _world.Lock(Project + "/obj/Release", true);
        Clean(_world.Scan(), _world.Files).Should().BeEquivalentTo(new { Projects = 0, Failed = 1 });
        File.Exists(_world.OnDisk(Obj + "App.csproj.FileListAbsolute.txt")).Should().BeTrue("the record of a build goes last");

        _world.Lock(Project + "/obj/Release", false);
        Clean(_world.Scan(), _world.Files).Should().BeEquivalentTo(new { Projects = 1, Failed = 0 });
        Directory.Exists(_world.OnDisk(Project + "/obj")).Should().BeFalse();
    }

    [Theory]
    [Critical]
    [InlineData("a link in its place")]
    [InlineData("another folder in its place")]
    [InlineData("a file with other bytes")]
    [InlineData("no permit")]
    public void Nothing_that_was_not_judged_is_removed(string what)
    {
        var (bin, folder, outside) = (_world.OnDisk(Project + "/bin"), _world.OnDisk(Bin), _world.OnDisk("/home/me/mine"));
        _world.Write("/home/me/mine/App.dll", "App.dll");
        var judged = _world.Files.Inventory(bin, 1000, CancellationToken.None);
        switch (what)
        {
            case "a link in its place":
                Directory.Delete(folder, recursive: true);
                Directory.CreateSymbolicLink(folder.TrimEnd('/'), outside);
                break;
            case "another folder in its place":
                Directory.Delete(folder, recursive: true);
                Directory.Move(outside, folder.TrimEnd('/'));
                outside = folder;
                break;
            case "a file with other bytes":
                _world.Write(Bin + "App.dll", "the work of a person");
                outside = folder;
                break;
            default:
                break;
        }

        var permit = what == "no permit" ? DeletionPermit.None : DeletionPermit.OldBuildOutput;
        var removal = _world.Files.RemoveInventory(bin, judged, new DeletionScope(_world.OnDisk(Project), "A24", permit), CancellationToken.None);

        removal.Stopped.Should().NotBeEmpty();
        File.Exists(Path.Combine(outside, "App.dll")).Should().BeTrue();
    }

    private static BuildOutputCleanReport Clean(BuildOutputScan scan, IBuildFolderFiles folders, TimeSpan? budget = null, TimeProvider? clock = null) =>
        new BuildOutputClean(scan, folders, clock ?? TimeProvider.System, CancellationToken.None).Run("run", budget ?? TimeSpan.FromMinutes(5));

    /// <summary>The real file system, with something happening right before each look at a folder or each removal.</summary>
    private sealed class ChangingFolders(IBuildFolderFiles inner, Action? onLook = null, Action? onRemoval = null) : IBuildFolderFiles
    {
        public BuildInventory Inventory(string folder, int maxEntries, CancellationToken cancellationToken)
        {
            onLook?.Invoke();
            return inner.Inventory(folder, maxEntries, cancellationToken);
        }

        public BuildFolderRemoval RemoveInventory(string folder, BuildInventory inventory, DeletionScope scope, CancellationToken cancellationToken)
        {
            onRemoval?.Invoke();
            return inner.RemoveInventory(folder, inventory, scope, cancellationToken);
        }

        public bool SameBytes(string first, string second, CancellationToken cancellationToken) => inner.SameBytes(first, second, cancellationToken);

        public bool IsElf(string path) => inner.IsElf(path);
    }
}
