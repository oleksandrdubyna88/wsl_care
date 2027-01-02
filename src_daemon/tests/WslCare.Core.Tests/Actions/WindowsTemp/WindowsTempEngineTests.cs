using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Actions.WindowsTemp;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Collect;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Actions.WindowsTemp;

/// <summary>
/// WR-T1 on the Windows legs: A23 through the REAL action engine, the real file system and the real deletion policy — over a
/// sandbox whose <c>%TEMP%</c> lies under a <see cref="TempRoot"/> (<c>WindowsEnvironment.Sandboxed</c>). The real <c>%TEMP%</c> is
/// never resolved: every path the product sees comes from the sandbox layout, and a test asserts it.
/// </summary>
public sealed class WindowsTempEngineTests : IDisposable
{
    private const int Pid = 4242;
    private const string WindowsOnly = "the real Windows file system, owner and reparse points: the Windows legs";

    private readonly SandboxHost _host = new("temp-engine");
    private readonly ManualTimeProvider _clock = new(DateTimeOffset.UtcNow);

    public void Dispose() => _host.Dispose();

    private string Temp => _host.Paths.TempDirectory;

    private string Make(string relative, int daysOld, params (string File, int Days)[] files) => TempTrees.Make(Temp, relative, daysOld, files);

    /// <summary>The account that owns what this test creates: the user, or — on an elevated CI runner — the Administrators group.</summary>
    private string RealSid
    {
        get
        {
            Directory.CreateDirectory(Temp);
            return _host.Files.OwnerSidOf(Temp);
        }
    }

    private ActionEngine Engine(IFileSystem? files = null, string? sid = null, string userConfig = "{}")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_host.Paths.UserConfigFile)!);
        File.WriteAllText(_host.Paths.UserConfigFile, userConfig);
        var fs = files ?? _host.Files;
        return new ActionEngine(new EngineContext(_host.Paths, fs, new RecordingCommandRunner { Policy = CommandPolicy.Product }, _clock, new FakeProbe(HostSide.Windows, _clock),
            ConfigLoader.Load(_host.Paths, fs), new FakeProcessTable().Alive(Pid, DateTimeOffset.UtcNow.AddMinutes(-1)), Pid, new ActionRegistry([new WindowsTempAction()]))
        {
            UserSid = sid ?? RealSid,
        });
    }

    private static ActRequest Run(RunTrigger trigger) => new([ActionId.Find("A23")!], trigger, Execute: true);

    private static ActResult.Done Done(ActResult result) => result.Should().BeOfType<ActResult.Done>().Subject;

    [Fact]
    [Additional]
    public async Task A_run_deletes_the_old_allowed_tree_and_keeps_the_young_one_and_records_itself()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        var old = Make("coai-old", 30, ("a.txt", 30), (@"sub\b.txt", 30));
        var young = Make("coai-young", 30, ("fresh.txt", 0));
        var other = Make("sometool-old", 30, ("x.txt", 30));
        var held = Make("coai-held", 30, ("open.txt", 30));
        var readOnly = Make("coai-read-only", 30, ("locked.txt", 30));
        File.SetAttributes(Path.Combine(readOnly, "locked.txt"), FileAttributes.ReadOnly);
        using var program = new FileStream(Path.Combine(held, "open.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);

        var done = Done(await Engine().ExecuteAsync(Run(RunTrigger.Cli), TestContext.Current.CancellationToken));

        File.SetAttributes(Path.Combine(readOnly, "locked.txt"), FileAttributes.Normal);
        var action = done.Detail.Actions.Should().ContainSingle().Subject;
        action.Status.Should().Be(ActionStatus.Ran);
        action.Run!.KeptInUse.Should().Be(1, "Windows says of coai-held that a program uses it, and of the read-only file only that access is denied");
        Directory.Exists(held).Should().BeTrue();
        Directory.Exists(old).Should().BeFalse();
        Directory.Exists(young).Should().BeTrue("something inside it is new");
        Directory.Exists(other).Should().BeTrue("not on the allow-list");
        done.Recording.Should().Be(Recording.Recorded);
        done.Detail.Side.Should().Be("windows");
    }

    [Fact]
    [Critical]
    public async Task A_dry_week_stamp_another_run_wrote_never_opens_deletion_for_a23_which_starts_its_own_week()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        var old = Make("coai-old", 30, ("a.txt", 30));
        Directory.CreateDirectory(_host.Paths.StateDirectory);
        File.WriteAllText(DryRunWindow.File(_host.Paths), $$"""{ "schemaVersion": 1, "at": "{{DateTimeOffset.UtcNow.AddDays(-30):O}}" }""");

        var done = Done(await Engine(userConfig: """{ "dryRun": false }""").ExecuteAsync(Run(RunTrigger.Timer), TestContext.Current.CancellationToken));

        done.Detail.Actions.Should().ContainSingle().Which.Status.Should().Be(ActionStatus.DryRun, "the common stamp is the watch's or the archive's week, not A23's");
        Directory.Exists(old).Should().BeTrue();
        File.Exists(DryRunWindow.File(_host.Paths, "A23")).Should().BeTrue("A23's own week started now");
    }

    [Fact]
    [Critical]
    public async Task A_junction_inside_a_tree_is_retained_and_its_target_is_untouched()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        var outside = Path.Combine(_host.Root.Path, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "precious.txt"), "keep");
        var tree = Make("coai-j", 30, ("a.txt", 30));
        Assert.SkipUnless(DirectoryLinks.TryCreate(Path.Combine(tree, "link"), outside), "this machine cannot make a directory link");
        var linked = Make("coai-direct", 30, ("a.txt", 30));
        Directory.Delete(linked, recursive: true);
        Assert.SkipUnless(DirectoryLinks.TryCreate(linked, outside), "this machine cannot make a directory link");

        await Engine().ExecuteAsync(Run(RunTrigger.Cli), TestContext.Current.CancellationToken);

        File.Exists(Path.Combine(outside, "precious.txt")).Should().BeTrue("a reparse point is never followed");
        Directory.Exists(tree).Should().BeTrue("a tree that holds a reparse point is retained");
        Directory.Exists(linked).Should().BeTrue("a candidate that is itself a link is retained, not entered");
    }
}
