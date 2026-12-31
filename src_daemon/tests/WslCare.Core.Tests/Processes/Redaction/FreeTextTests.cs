using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Archive;
using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Docker;
using WslCare.Core.Health;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Processes.Redaction;
using WslCare.Core.Records;
using WslCare.Core.Tests.Health;
using WslCare.Core.Worktrees;
using WslCare.TestSupport;

using static WslCare.Core.Tests.Processes.Redaction.RedactionCases;

namespace WslCare.Core.Tests.Processes.Redaction;

/// <summary>#228: an error line or a kernel line that a run record keeps shows no secret, and stays readable. Every secret is invented.</summary>
public sealed class FreeTextTests
{
    private const string Token = "ghp_AbCdEfGhIjKlMnOpQrStUvWxYz0123456789";

    [Theory]
    [Critical]
    [InlineData("fatal: unable to access 'https://me:hunter2@example.test/a.git/': 403", "hunter2")]
    [InlineData("remote rejected the token " + Token + ".", Token)]
    [InlineData("login failed, password: hunter2", "hunter2")]
    [InlineData("login failed, password:   hunter2", "hunter2")]
    [InlineData("sent Authorization: Bearer abc.def", "abc.def")]
    [InlineData("sent Authorization: Basic abcdef", "abcdef")]
    [InlineData("sent Authorization: ApiKey hunter2 to the server", "hunter2")]
    [InlineData("login failed, password: \"correct hunter2 horse", "hunter2")]
    [InlineData("login failed, password = correct-hunter2", "hunter2")]
    [InlineData("login failed, password =hunter2", "hunter2")]
    [InlineData("bad config {\"token\" : \"blue hunter2\"}", "hunter2")]
    [InlineData("login failed, password: \"alice's hunter2 pass\"", "hunter2")]
    [InlineData("login failed, password: \"my \\\"blue\\\" hunter2\"", "hunter2")]
    [InlineData("first line\nAuthorization: Basic hunter2", "hunter2")]
    [InlineData("sent Authorization:Basic hunter2", "hunter2")]
    [InlineData("login failed, password: Authorization: Basic hunter2", "hunter2")]
    [InlineData("login failed, token=\"Authorization: ApiKey x\" hunter2", "hunter2")]
    [InlineData("said \"password=\\\"blue \\\\\\\"fox\\\\\\\" hunter2\\\" x\"", "hunter2")]
    [InlineData("sent \"Authorization\": \"ApiKey hunter2 x\"", "hunter2")]
    [InlineData("rejected (Bearer hunter2)", "hunter2")]
    [InlineData("config error: password := hunter2", "hunter2")]
    [InlineData("assert token == hunter2", "hunter2")]
    [InlineData("auth failed: password => hunter2", "hunter2")]
    [InlineData("curl --password \"blue hunter2\" failed", "hunter2")]
    [InlineData("login failed, password: \"blue <redacted> hunter2 horse\"", "hunter2")]
    [InlineData("login failed, password: 'a\" hunter2 \" still'", "hunter2")]
    [InlineData("{\"password\":\"blue fox\",\"token\":\"green hunter2\"}", "hunter2")]
    [InlineData("{\"token\":\"blue\\\\\", \"password\":\"green hunter2\"}", "hunter2")]
    [InlineData("login failed, password=\"correct hunter2 horse", "hunter2")]
    [InlineData("Killed process 12 (node) --token=hunter2 total-vm:1kB", "hunter2")]
    [InlineData("curl --password hunter2 failed", "hunter2")]
    [InlineData("bad config {\"token\":\"hunter2\"}", "hunter2")]
    [InlineData("bad config {\"token\": \"my hunter2 word\"} in a.json", "hunter2")]
    public void A_secret_in_a_sentence_is_not_shown(string text, string secret)
    {
        FreeText.Shown(text, Limits).Should().NotContain(secret).And.Contain(Redacted);
    }

    [Theory]
    [Additional]
    [InlineData("/home/me/secrets/a.json: No such file or directory")]
    [InlineData("can't open the user's file, it isn't there")]
    [InlineData("fatal: not a git repository (or any of the parent directories): .git")]
    [InlineData("could not read Password for 'https://example.test': terminal prompts disabled")]
    [InlineData("node invoked oom-killer: gfp_mask=0xcc0(GFP_KERNEL), order=0, oom_score_adj=0")]
    [InlineData("oom-kill:constraint=CONSTRAINT_MEMCG,nodemask=(null),cpuset=a.service,oom_memcg=/system.slice/a.service,task=node,pid=12,uid=0")]
    [InlineData("kworker/u64:2: page allocation failure: order:7, mode:0xcc0(GFP_KERNEL), nodemask=(null),cpuset=/,mems_allowed=0")]
    public void An_ordinary_line_stays_as_it_is(string text)
    {
        FreeText.Shown(text, Limits).Should().Be(text);
    }

    /// <summary>A secret ends where it ends: what follows is the reason that a person needs.</summary>
    [Theory]
    [Critical]
    [InlineData("failed \"token: blue fox\" retry", $"failed \"token: {Redacted}\" retry")]
    [InlineData("failed \"token: blue fox retry", $"failed \"token: {Redacted}")]
    [InlineData("auth failed, token: isn't valid for this host", $"auth failed, token: {Redacted} valid for this host")]
    [InlineData("password: 'a\"b c' retry", $"password: {Redacted} retry")]
    [InlineData("password=\\\"blue fox\\\" retry failed", $"password={Redacted} retry failed")]
    [InlineData("said \\\"token: blue fox\\\" retry", $"said \\\"token: {Redacted}\\\" retry")]
    [InlineData("Authorization: Bearer abc\nFailed to connect to bus", $"Authorization: {Redacted} Failed to connect to bus")]
    public void The_text_after_a_secret_stays(string text, string expected)
    {
        FreeText.Shown(text, Limits).Should().Be(expected);
    }

    [Theory]
    [Additional]
    [InlineData(" ")]
    [InlineData("= ")]
    [InlineData("a")]
    public void A_very_long_line_is_read_in_one_pass(string repeated)
    {
        var text = "password" + string.Concat(Enumerable.Repeat(repeated, 200_000 / repeated.Length));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        FreeText.Shown(text, Limits);

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5), "a quadratic scan takes minutes");
    }

    [Fact]
    [Critical]
    public void The_record_of_a_volume_removal_names_the_volume_and_hides_a_secret()
    {
        var id = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));

        OwnCommandText.Of(["docker", "volume", "rm", id]).Should().Be($"docker volume rm {id}");
        OwnCommandText.Of(["docker", "login", "-p", id]).Should().NotContain(id, "only a command that a template of the product describes keeps an id");
        OwnCommandText.Of(["git", "clone", "https://me:hunter2@example.test/a.git"]).Should().NotContain("hunter2");
    }

    [Fact]
    [Critical]
    public void The_reasons_that_a_run_keeps_are_redacted_before_they_are_cut()
    {
        const string error = "fatal: unable to access 'https://me:hunter2@example.test/a.git/'";
        var tool = new ToolCommand("systemctl", "test", ["show"], TimeSpan.FromSeconds(1), 1000);
        var longError = new string('x', GitReasons.MaxChars - Token.Length / 2 - 1) + " " + Token;

        ToolAnswers.Read(tool, Failed(error)).Should().BeOfType<Reading<string>.Unavailable>().Which.Reason.Should().Contain("fatal").And.NotContain("hunter2");
        GitReasons.FirstLine(error, 200).Should().Contain("fatal").And.NotContain("hunter2");
        GitReasons.FirstLine(longError, GitReasons.MaxChars).Should().NotContain(Token[..8]);
        DockerCli.FromStderr(tool, 1, longError).Reason.Should().NotContain(Token[..8]);
        CommandPolicy.Product.Review(new CommandRequest(["git", "clone", "https://me:hunter2@example.test/a.git"], TimeSpan.FromSeconds(1)))
            .Should().BeOfType<CommandVerdict.Refused>().Which.Reason.Should().Contain("git clone").And.NotContain("hunter2");
    }

    [Fact]
    [Critical]
    public async Task A_kernel_line_is_counted_as_it_came_and_kept_redacted()
    {
        using var sandbox = new LinuxSandbox("kernel-lines");
        var runner = HealthFixture.Script(new RecordingCommandRunner()).ScriptEffect(argv => argv.Contains("--dmesg"), _ => RecordingCommandRunner.Exited(
            0, "node invoked oom-killer: --token=hunter2\noom-kill:constraint=CONSTRAINT_MEMCG,oom_memcg=/system.slice/token=hunter2.service,task=node\n"));

        var health = await new HealthCollector(runner, sandbox.Files, sandbox.Paths, new FixedTimeProvider(HealthFixture.CapturedAt))
            .CollectAsync(HealthFixture.CapturedAt.AddHours(-4), TestContext.Current.CancellationToken);

        var signals = health.Kernel.Should().BeOfType<Reading<KernelSignals>.Available>().Subject.Value;
        signals.Kills.Groups.Should().ContainSingle("the pair is one kill of a group, although its lines hold secret words");
        string.Join(' ', signals.Lines).Should().Contain("invoked oom-killer").And.NotContain("hunter2");
    }

    [Fact]
    [Critical]
    public async Task The_failure_of_an_archive_child_is_redacted()
    {
        using var sandbox = new LinuxSandbox("archive-child");
        var vacuum = new JournalVacuum();
        var user = new TargetUserResult.None("not needed");
        var context = new ActionContext(sandbox.Paths, sandbox.Files, new FixedTimeProvider(DateTimeOffset.UnixEpoch), ConfigLoader.Load(sandbox.Paths, sandbox.Files).Config, RunTrigger.Cli, user);
        var commands = new ActionCommands(vacuum, new RecordingCommandRunner { Default = Failed("cannot start, password: hunter2") }, user, []);

        var child = await ArchiveGates.ChildTextAsync(context, commands, vacuum.Commands[0], [0], CancellationToken.None);

        child.Failure.Should().Contain("cannot start").And.NotContain("hunter2");
    }

    [Fact]
    [Critical]
    public async Task The_record_of_a_failed_command_and_the_reason_of_an_unread_unit_are_redacted()
    {
        const string error = "Failed to connect, password: hunter2";
        var runner = new RecordingCommandRunner { Default = Failed(error) };
        var vacuum = new JournalVacuum();
        var commands = new ActionCommands(vacuum, runner, new TargetUserResult.None("not needed"), []);

        await commands.RunAsync(vacuum.Commands[0], [], CancellationToken.None);
        await commands.RunAsync(vacuum.Commands[0], ["--password=hunter2"], CancellationToken.None);
        var unit = await RequestSweep.UnitStateAsync(runner, RunId.New(DateTimeOffset.UnixEpoch, 1));

        commands.Ran.Select(ran => ran.Outcome).Should().Equal("exited", "refused");
        commands.Ran[0].Detail.Should().Contain("Failed to connect");
        string.Join(' ', commands.Ran).Should().NotContain("hunter2");
        unit.ToString().Should().Contain("Failed to connect").And.NotContain("hunter2");
    }

    /// <summary>The ids stay only where the product itself put them: after its three commands. The reason of a refusal hides them always;
    /// the display of a command that a template describes keeps them, also when that command is refused.</summary>
    [Fact]
    [Critical]
    public void A_full_id_is_shown_only_at_the_places_of_the_product_s_own_commands()
    {
        var id = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));

        OwnCommandText.Of(["docker", "rm", "-v", id]).Should().EndWith(id);
        OwnCommandText.Of(["docker", "container", "inspect", "--format", DockerCommands.InspectTemplate, id]).Should().EndWith(id);
        OwnCommandText.Of(["docker", "container", "inspect", "--format", "{{.Name}}", id]).Should().NotContain(id);
        OwnCommandText.Of([]).Should().BeEmpty();
        OwnCommandText.Of(["docker", "login", "--password", "hunter2"]).Should().NotContain("hunter2");
        CommandPolicy.Product.Review(new CommandRequest(["docker", "volume", "prune", id], TimeSpan.FromSeconds(1)))
            .Should().BeOfType<CommandVerdict.Refused>().Which.Reason.Should().NotContain(id);
    }

    private static CommandOutcome.Exited Failed(string stderr) => new(1, CapturedText.Empty, new CapturedText(stderr, false), TimeSpan.Zero);
}
