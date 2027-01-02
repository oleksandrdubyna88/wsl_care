using System.Text;

using FluentAssertions;

using WslCare.Core.Collect;
using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Folders;
using WslCare.Core.Processes;
using WslCare.Core.Records;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Folders;

/// <summary>The folders of <c>walk.repositoryFolders</c> (#256): each byte once, what is not measured is said, and no run gets longer.</summary>
public sealed class RepositoryFoldersTests : IDisposable
{
    private const string Git = "/home/me/git";

    private static readonly DateTimeOffset Now = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

    private readonly LinuxSandbox _sandbox = new("repository-folders");

    public void Dispose() => _sandbox.Dispose();

    [Theory]
    [Critical]
    [InlineData("/srv/repos", "")]
    [InlineData("/srv/repos/", "")]
    [InlineData("/var/www", "")]
    [InlineData("/home/me/libs", "")]
    [InlineData("/", "it is the whole file system")]
    [InlineData("/etc", "it is a system folder, or it lies in one")]
    [InlineData("/usr/src", "it is a system folder, or it lies in one")]
    [InlineData("/var/", "it is a system folder, or it lies in one")]
    [InlineData("srv/repos", "it is not an absolute Linux path, which starts with /")]
    [InlineData(@"C:\repos", "it is not an absolute Linux path, which starts with /")]
    [InlineData("/srv/../etc", "it holds an empty, . or .. segment")]
    [InlineData("/srv/a,b", "it holds a comma, a backslash or a control character")]
    public void A_folder_is_taken_or_refused_with_the_rule(string folder, string rule)
    {
        var check = ConfigValidation.CheckLayer(ConfigKeys.Walk.RepositoryFolders, System.Text.Json.JsonDocument.Parse($"""["{folder.Replace(@"\", @"\\", StringComparison.Ordinal)}"]""").RootElement).Check;

        check.Should().Match<ValueCheck>(c => rule.Length == 0
            ? c is ValueCheck.Ok
            : ((ValueCheck.Invalid)c).Message.StartsWith("walk.repositoryFolders must be a list of at most 16 members") && ((ValueCheck.Invalid)c).Message.Contains($"\"{folder}\" is refused: ") && ((ValueCheck.Invalid)c).Message.EndsWith(rule));
    }

    [Fact]
    [Critical]
    public void Root_walks_no_folder_that_only_an_untrusted_account_names()
    {
        static (ConfigLayerFile, FileReadResult) Layer(ConfigLayer layer, string folder) =>
            (new(layer, $"/{layer}/config.json"), new FileReadResult.Content(Encoding.UTF8.GetBytes($$"""{ "walk": { "repositoryFolders": ["{{folder}}"] } }""")));

        var loaded = ConfigLoader.Load(
            [(ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults())), Layer(ConfigLayer.Machine, "/srv/repos"), Layer(ConfigLayer.User, "/srv/private")],
            new UserLayerTrust(1000, ForRoot: true, LoosenRefused: "WSL interop is not registered", Skipped: string.Empty));

        loaded.Config.TextList(ConfigKeys.Walk.RepositoryFolders).Should().Equal("/srv/repos");
        loaded.Notices.Should().Contain(n => n.Key == "walk.repositoryFolders");
    }

    /// <summary>Every file has its own power of two, so a sum says which files are in it.</summary>
    [Theory]
    [Critical]
    [InlineData("/srv/repos", 1 + 2 + 4 + 8)]
    [InlineData("/srv/repos /srv/repos/", 1 + 2 + 4 + 8)]
    [InlineData("/srv/repos/team /srv/repos", 1 + 2 + 4 + 8)]
    [InlineData("/srv/repos/node_modules/tool /srv/repos", 1 + 2 + 4 + 8 + 16)]
    [InlineData("/home/me", 1 + 2 + 32)]
    [InlineData("/home/me/git/app /home/me/git/_wt /home/me/git/_wt/one", 1 + 2)]
    [InlineData("/srv/alias/team", 1 + 2 + 8)]
    public async Task Each_byte_counts_once(string named, int all)
    {
        Built(Git + "/app/bin", 1);
        Built(Git + "/_wt/one/obj", 2);
        Built("/srv/repos/app/bin", 4);
        Built("/srv/repos/team/app/obj", 8);
        Built("/srv/repos/node_modules/tool/bin", 16);
        Built("/home/me/other/bin", 32);
        Built("/opt/elsewhere/bin", 64);
        Link("/srv/repos/linked", "/opt/elsewhere");
        Link("/srv/alias", "/srv/repos");

        var sample = await MeasureAsync(named.Split(' '));

        Verdict(sample).Should().Match<Verdict>(v => v.Level == Level.Ok);
        Total(sample).Should().Be(all);
        sample.Folders.Select(f => f.Id).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    [Critical]
    public async Task A_git_folder_that_is_a_link_to_a_named_folder_is_counted_there()
    {
        Built("/srv/repos/app/bin", 4);
        Built("/srv/repos/_wt/one/bin", 8);
        Link(Git, "/srv/repos");

        var sample = await MeasureAsync("/srv/repos");

        sample.Find(FolderSizes.BuildOutput)!.CountedIn.Should().Be(_sandbox.Paths.DistroPath("/srv/repos"));
        Total(sample).Should().Be(12);
        Verdict(sample).Level.Should().Be(Level.Ok);
        Verdict(await MeasureAsync("/srv/repos/app")).Should().Match<Verdict>(v => v.Level == Level.Unknown && v.Reason.Contains("is a link"));
    }

    [Theory]
    [Critical]
    [InlineData("/srv/missing", "does not exist")]
    [InlineData("/home/me/git/missing", "does not exist")]
    [InlineData("/srv/alias", "is a link")]
    [InlineData("/srv/file", "is a file")]
    [InlineData("/srv/system/src", "system folder")]
    public async Task What_is_not_measured_is_said_and_never_0(string named, string reason)
    {
        Built(Git + "/app/bin", 1);
        Built("/srv/repos/app/bin", 4);
        Built("/usr/src/bin", 8);
        _sandbox.Write("/srv/file", "x");
        Link("/srv/alias", "/srv/repos");
        Link("/srv/system", "/usr");

        var sample = await MeasureAsync(named, "/srv/repos");

        FolderSizes.NamedBuildOutput(sample).Single(f => f.Id.EndsWith(named, StringComparison.Ordinal)).Should().Match<FolderSize>(f => !f.Measured && f.Bytes == 0 && f.Unavailable.Contains(reason));
        Verdict(sample).Should().Match<Verdict>(v => v.Level == Level.Unknown && v.Value.StartsWith("at least") && v.Reason.Contains(_sandbox.Paths.DistroPath(named)) && v.Reason.Contains(reason));
    }

    /// <summary>A plain walk passes over a folder that it can not open, without a word.</summary>
    [Theory]
    [Critical]
    [InlineData("/srv/repos", "/srv/repos", "could not be read")]
    [InlineData("/home/me/git/private", "/home/me/git/private", "could not be read")]
    [InlineData("/srv/repos", "/srv/repos/private", "1 of its folders could not be opened")]
    public async Task A_folder_that_can_not_be_opened_leaves_the_size_unknown(string named, string closed, string reason)
    {
        Built(Git + "/private/bin", 1);
        Built("/srv/repos/private/bin", 4);
        await using var denial = await AccessDenial.TryDenyAsync(_sandbox.Paths.DistroPath(closed));
        Assert.SkipWhen(denial is null, "this account can not be denied a folder");

        var sample = await MeasureAsync(named);

        Verdict(sample).Should().Match<Verdict>(v => v.Level == Level.Unknown && v.Reason.Contains(reason));
    }

    /// <summary>First a look at each of them, then the walks, in the order of the setting.</summary>
    [Theory]
    [Critical]
    [InlineData(80, "/home/me/git 120, /srv/bb 40, /srv/a 40, /srv/bb 40")]
    [InlineData(120, "/home/me/git 120")]
    public async Task The_named_folders_get_only_the_time_that_the_git_folder_left(int git, string given)
    {
        foreach (var folder in new[] { Git, "/srv/a", "/srv/bb" })
        {
            Built(folder + "/app/bin", 1);
        }

        var clock = new ManualTimeProvider(Now) { SteppedTimestamps = true };
        var files = new SlowWalks(_sandbox, clock, (Git, git), ("/srv/a", 45), ("/srv/bb", 45));

        var sample = await new FolderSizes(files, new RecordingCommandRunner(), clock).MeasureAsync(_sandbox.Paths, ["/srv/bb", "/srv/a"], TestContext.Current.CancellationToken);

        string.Join(", ", files.Given).Should().Be(given);
        FolderSizes.NamedBuildOutput(sample).Single(f => f.Id.EndsWith("/srv/a", StringComparison.Ordinal)).Should().Match<FolderSize>(f => !f.Measured && f.Unavailable.Contains("used the whole time limit"));
    }

    [Fact]
    [Critical]
    public void The_verdict_judges_all_folders_together()
    {
        static FolderSize Row(string id, long gb) => new(id, id, gb * 1_000_000_000, 1, true, string.Empty);
        static Verdict Judge(FolderSize git, params FolderSize[] named) => BuildOutputVerdict.Evaluate(Reading.Of(git), named, Defaults);
        var (git, repos) = (Row("~/git", 60), Row("/srv/repos", 50));
        var noGit = git with { Bytes = 0, Unavailable = "~/git does not exist" };

        Judge(git, repos).Should().Match<Verdict>(v => v.Level == Level.Warn && v.Value == "110.0 GB" && v.Reason.Contains("~/git, /srv/repos"));
        Judge(git, repos with { Complete = false, Denied = 2 }).Should().Match<Verdict>(v => v.Level == Level.Warn && v.Value == "at least 110.0 GB" && v.Reason.Contains("2 of its folders could not be opened"));
        Judge(noGit, repos).Should().Match<Verdict>(v => v.Level == Level.Ok && v.Value == "50.0 GB" && v.Reason.Contains("under /srv/repos"));
        Judge(noGit, repos with { Complete = false }).Should().Match<Verdict>(v => v.Level == Level.Unknown && v.Reason.Contains("/srv/repos was not read to its end"));
        Judge(noGit, repos with { Bytes = 0, Unavailable = "/srv/repos does not exist" }).Should().Match<Verdict>(v => v.Level == Level.Unknown && v.Reason.Contains("/srv/repos does not exist"));
    }

    [Theory]
    [Critical]
    [InlineData(null, null, true)]
    [InlineData(2, null, false)]
    [InlineData(null, true, false)]
    public void Two_samples_that_read_different_things_have_no_growth(int? denied, bool? withoutGit, bool grew)
    {
        var before = new FolderSize(RepositoryFolders.RowPrefix + "/srv/repos", "/srv/repos", 5, 1, true, string.Empty);
        var now = before with { Bytes = 7, Complete = denied is null, Denied = denied, WithoutWorktrees = withoutGit };

        var growth = FoldersReports.From(Reading.Of(new AgedPart<FolderSizesSample>(new(Now, [now]), RunId.New(Now, 1), Now, TimeSpan.Zero)), Reading.Of(new FolderSizesSample(Now, [before])), measuredThisRun: true).Folders!.Single().GrowthSincePrevious;

        growth.Available.Should().Be(grew);
    }

    [Fact]
    [Critical]
    public async Task A_full_run_measures_the_folders_of_the_setting()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the folders are walked in the distribution");
        Built("/srv/repos/app/bin", 4);
        _sandbox.Write("/etc/wsl-care/config.json", """{ "walk": { "repositoryFolders": ["/srv/repos"] } }""");
        var clock = new FixedTimeProvider(Now);
        var context = new CollectContext(_sandbox.Paths, _sandbox.Files, new RecordingCommandRunner { Default = new CommandOutcome.FailedToStart("not installed in this test") }, clock,
            new FakeProbe(_sandbox.Paths.Side, clock), ConfigLoader.Load(_sandbox.Paths, _sandbox.Files), 4242, RunTrigger.Timer);

        var detail = (await CollectRun.RunAsync(context, CancellationToken.None)).Detail!;

        detail.Folders.Folders.Should().ContainSingle(f => f.Id == "git-build-output:/srv/repos").Which.Size.Bytes.Should().Be(4);
        detail.Thresholds.Single(v => v.Id == BuildOutputVerdict.Id).Should().Match<Verdict>(v => v.Level == Level.Ok && v.Value == "0.0 GB" && v.Reason.Contains("/srv/repos"));
    }

    private static EffectiveConfig Defaults => ConfigLoader.Load([(ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults()))]).Config;

    private static Verdict Verdict(FolderSizesSample sample) => BuildOutputVerdict.Evaluate(FolderSizes.AllBuildOutput(sample), FolderSizes.NamedBuildOutput(sample), Defaults);

    private static long Total(FolderSizesSample sample) =>
        FolderSizes.AllBuildOutput(sample).ValueOr(null!).Bytes + FolderSizes.NamedBuildOutput(sample).Sum(f => f.Bytes);

    private void Built(string folder, int bytes) => _sandbox.Write(folder + "/App.dll", new string('x', bytes));

    private void Link(string path, string target)
    {
        var link = _sandbox.Paths.DistroPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        Assert.SkipUnless(OperatingSystem.IsLinux(), "a link needs a right of its own on Windows");
        Directory.CreateSymbolicLink(link, _sandbox.Paths.DistroPath(target));
    }

    private Task<FolderSizesSample> MeasureAsync(params string[] named) =>
        new FolderSizes(_sandbox.Files, new RecordingCommandRunner(), new FixedTimeProvider(Now)).MeasureAsync(_sandbox.Paths, named, TestContext.Current.CancellationToken);

    /// <summary>The walks of these folders take this many seconds; a look at one entry takes none.</summary>
    private sealed class SlowWalks(LinuxSandbox sandbox, ManualTimeProvider clock, params (string Folder, int Seconds)[] walks) : DelegatingFileSystem(sandbox.Files)
    {
        /// <summary>Each call for one of them, with the time it was given.</summary>
        public List<string> Given { get; } = [];

        public override TreeMeasure WalkTree(string path, TreeLimits limits, TreeRules rules, CancellationToken cancellationToken)
        {
            foreach (var (folder, seconds) in walks.Where(w => Spelled(sandbox.Paths.DistroPath(w.Folder)) == Spelled(path)))
            {
                Given.Add($"{folder} {limits.MaxDuration.TotalSeconds}");
                clock.Advance(TimeSpan.FromSeconds(limits.MaxEntries > 1 ? seconds : 0));
            }

            return base.WalkTree(path, limits, rules, cancellationToken);
        }

        /// <summary>A real path has the separators of the system that runs the test.</summary>
        private static string Spelled(string path) => path.Replace('\\', '/');
    }
}
