using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Json;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// <c>act &lt;A#&gt;[,&lt;A#&gt;…] (--preview or --confirm) [--json]</c> in-process: the parse, root first (refused whole before the lock
/// or any state, plan §15c #0), every exit code, the JSON answer. The distro's layout over a temporary root; journalctl is a
/// recording runner under the product policy.
/// </summary>
public sealed class ActCommandTests : IDisposable
{
    private static readonly ProcessPrivilege Root = new(true, "a test says so");
    private static readonly ProcessPrivilege NotRoot = new(false, "this process does not run as root (a test)");

    private readonly LinuxSandbox _sandbox = new("act-cli");
    private readonly RecordingCommandRunner _runner = new RecordingCommandRunner { Policy = CommandPolicy.Product }
        .Script(Core.Systemd.SystemdCommands.JournalDiskUsage.Argv, 0, "Archived and active journals take up 1.5G in the file system.");

    public ActCommandTests()
    {
        _sandbox.Write("/etc/passwd", "root:x:0:0::/root:/bin/bash\nme:x:1000:1000::/home/me:/bin/bash\n");
    }

    public void Dispose() => _sandbox.Dispose();

    private CliHost Host(ProcessPrivilege privilege, IFileSystem? files = null) =>
        new(_sandbox.Paths, files ?? _sandbox.Files, new FixedTimeProvider(), _runner) { Privilege = privilege, Processes = new FakeProcessTable() };

    private static ActReport Report(string stdout) => JsonSerializer.Deserialize(stdout, WslCareJsonContext.Default.ActReport)!;

    [Theory]
    [Critical]
    [InlineData("act")]
    [InlineData("act", "--preview")]
    [InlineData("act", "A10")]
    [InlineData("act", "A10", "--preview", "--confirm")]
    [InlineData("act", "A10", "--preview", "--preview")]
    [InlineData("act", "A10", "--force")]
    [InlineData("act", "A99", "--preview")]
    [InlineData("act", "A10,A10", "--confirm")]
    public void An_act_without_known_actions_and_exactly_one_of_preview_and_confirm_is_a_usage_refusal(params string[] argv)
    {
        CommandLine.Parse(argv).Should().BeOfType<Request.Failed>();
    }

    [Theory]
    [Critical]
    [InlineData("--preview")]
    [InlineData("--confirm")]
    public void An_unprivileged_act_is_refused_whole_before_the_lock_or_any_state_is_touched(string mode)
    {
        var (exit, stdout, stderr) = CliRun.Over(Host(NotRoot), "act", "A10", mode, "--json");

        exit.Should().Be((int)ExitCode.NeedsRoot);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("needs root").And.Contain("nothing was done");
        Directory.Exists(_sandbox.Paths.StateDirectory).Should().BeFalse("no state: not running.json, not a history line, not the dry-run stamp");
        File.Exists(_sandbox.Paths.RunLockFile).Should().BeFalse("not even the lock file");
        _runner.Requests.Should().BeEmpty("not even a read command");
    }

    [Fact]
    [Critical]
    public void A_confirmed_act_runs_records_and_answers_with_the_measured_result()
    {
        var (exit, stdout, stderr) = CliRun.Over(Host(Root), "act", "A10", "--confirm", "--json");

        exit.Should().Be((int)ExitCode.Ok, stderr);
        var report = Report(stdout);
        report.Result.Should().Be("recorded");
        report.DryRun.Should().BeFalse("a button or the CLI never dry-runs");
        report.Actions.Single().Status.Should().Be(ActionStatus.Ran);
        report.Actions.Single().Run!.FreedBasis.Should().Contain("gone after");
        RunHistory.Read(_sandbox.Paths, _sandbox.Files).Records.Single().DetailPath.Should().Be(report.DetailFile);
        _runner.Commands.Should().Equal("journalctl --disk-usage", "journalctl --vacuum-time=30d");
    }

    [Fact]
    [Critical]
    public void An_only_file_with_a_line_that_is_not_a_volume_name_is_refused_naming_the_line_never_its_content()
    {
        var file = _sandbox.Write("/tmp/shown.txt", $"{new string('a', 64)}\nsecret-looking text\n");

        var (exit, stdout, stderr) = CliRun.Over(Host(Root), "act", "A4", "--confirm", "--only", file);

        exit.Should().Be((int)ExitCode.Usage);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("line 2").And.NotContain("secret-looking");
        _runner.Requests.Should().BeEmpty("nothing was read from Docker, nothing removed");
    }

    [Theory]
    [Critical]
    [InlineData("A27,A4", "--only", "/x", "separate runs")]
    [InlineData("A26,A27", "--only", "/x", "separate runs")]
    [InlineData("A4,A26", "--only", "/x", "separate runs")]
    [InlineData("A26", "--volume", "0000000000000000000000000000000000000000000000000000000000000001", "need A4")]
    [InlineData("A27", "--volume", "0000000000000000000000000000000000000000000000000000000000000001", "need A4")]
    [InlineData("A25", "--only", "/x", "need A4")]
    public void A_shown_list_goes_to_the_one_action_that_showed_it(string ids, string flag, string value, string words) =>
        CommandLine.Parse(["act", ids, "--confirm", flag, value]).Should().BeOfType<Request.Failed>().Which.Message.Should().Contain(words);

    [Fact]
    [Critical]
    public void A27_takes_back_the_keys_that_its_preview_gave_and_removes_only_those_files()
    {
        var world = new WslcWorld(_runner);
        world.Volume("models", WslcWorld.File(1, "a.bin", 60), WslcWorld.File(2, "b.bin", 60));
        _sandbox.Write("/home/me/.config/wsl-care/config.json", WslcWorld.Options);
        var (exit, preview, stderr) = CliRun.Over(Host(Root), "act", "A27", "--preview", "--json");
        exit.Should().Be((int)ExitCode.Ok, stderr);
        var files = Report(preview).Actions.Single().VolumeFiles!.Files;
        files.Select(f => f.Path).Should().Equal("a.bin", "b.bin");

        CliRun.Over(Host(Root), "act", "A27", "--confirm", "--manual", "--json").Stdout.Should().Contain("must pass the files");
        world.Files["models"].Should().HaveCount(2, "nothing goes without the list");
        var (_, done, _) = CliRun.Over(Host(Root), "act", "A27", "--confirm", "--manual", "--only", _sandbox.Write("/tmp/keys", files[1].Key + "\n"), "--json");

        Report(done).Actions.Single().Run!.Count.Should().Be(1);
        world.Files["models"].Select(f => f.Path).Should().Equal("a.bin");
    }

    [Fact]
    [Critical]
    public void A26_takes_back_the_keys_that_its_preview_gave_and_removes_only_those_images()
    {
        var world = new WslcWorld(_runner);
        world.Image(1, 60);
        world.Image(2, 60);
        _sandbox.Write("/home/me/.config/wsl-care/config.json", WslcWorld.Options);
        var (exit, preview, stderr) = CliRun.Over(Host(Root), "act", "A26", "--preview", "--json");
        exit.Should().Be((int)ExitCode.Ok, stderr);
        var line = Report(preview).Actions.Single();
        line.Images!.Images.Select(i => i.Key).Should().Equal(line.Shown);

        CliRun.Over(Host(Root), "act", "A26", "--confirm", "--manual", "--json").Stdout.Should().Contain("must pass the images");
        world.Images.Should().HaveCount(2, "nothing goes without the list");
        var (_, done, _) = CliRun.Over(Host(Root), "act", "A26", "--confirm", "--manual", "--only", _sandbox.Write("/tmp/keys", line.Shown![0] + "\n"), "--json");

        Report(done).Actions.Single().Run!.Count.Should().Be(1);
        world.Images.Select(i => i.Id).Should().Equal(WslcWorld.ImageId(1));
    }

    [Fact]
    [Critical]
    public void As_root_working_for_the_target_user_config_set_refuses_rather_than_leave_a_root_owned_file_in_their_home()
    {
        var host = Host(Root) with { HomeOwner = new HomeOwner.Target(new TargetUser("me", 1000, "/home/me"), "test") };

        var (exit, _, stderr) = CliRun.Over(host, "config", "set", "dryRun", "false");
        var reset = CliRun.Over(host, "config", "reset", "dryRun");

        // E7.S1/S2 review round: its own exit code, so a client can tell "the distribution's default user is root" from a bad value.
        exit.Should().Be((int)ExitCode.NotAsRoot);
        reset.Exit.Should().Be((int)ExitCode.NotAsRoot);
        stderr.Should().Contain("run them as me, not as root");
        File.Exists(_sandbox.Paths.UserConfigFile).Should().BeFalse();
    }
}
