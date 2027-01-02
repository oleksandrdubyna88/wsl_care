using FluentAssertions;

using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.WslContainers;

namespace WslCare.Core.Tests.WslContainers;

/// <summary>What the policy says about <c>wslc.exe</c>: a command inside a session is judged as if it stood alone, and only in one shape.</summary>
public sealed class WslcPolicyTests
{
    private static readonly string[] Session = ["wslc.exe", "--session", "wslc-cli-me"];

    private static string? Broken(params IReadOnlyList<string> argv) => NeverList.FirstBroken(argv)?.Id;

    private static string? BrokenInside(params IReadOnlyList<string> command) => Broken(WslcArgv.Around(command));

    [Fact]
    [Critical]
    public void A_command_inside_a_session_is_judged_by_every_rule()
    {
        BrokenInside("df", "-B1").Should().BeNull();
        BrokenInside("sh", "-c", "true").Should().Be("shell");
        BrokenInside("rm", "-rf", "/var/lib/docker/volumes/models/_data/x").Should().Be("delete-by-command");
        BrokenInside("find", "/var/lib/docker/volumes/models/_data", "-delete").Should().Be("delete-by-command");
        BrokenInside("docker", "volume", "prune").Should().Be("docker-volume-prune");
        BrokenInside("docker", "system", "prune").Should().Be("docker-system-prune");
        BrokenInside("timeout", "5", "rm", "x").Should().Be("command-wrapper");
        BrokenInside("python3", "-c", "x").Should().Be("inline-code");
    }

    [Theory]
    [Critical]
    [InlineData("container", "prune")]
    [InlineData("image", "prune", "-a")]
    [InlineData("volume", "remove", "models")]
    [InlineData("volume", "rm", "models")]
    [InlineData("container", "remove", "--force", "x")]
    [InlineData("image", "rm", "-f", "x")]
    [InlineData("container", "remove", "-vf", "x")]
    [InlineData("system", "session", "terminate")]
    public void Wslc_removes_one_thing_unforced_or_nothing(params string[] words) =>
        Broken([.. Session, .. words]).Should().Be("wslc-removal");

    [Theory]
    [Critical]
    [InlineData("wslc.exe", "system", "session", "run", "timeout", "--kill-after=5s", "5", "df")]
    [InlineData("wslc.exe", "--session", "wslc-cli-me", "system", "session", "run", "df", "-B1")]
    [InlineData("wslc.exe", "--session", "wslc-cli-me", "system", "session", "run", "timeout", "5", "df")]
    [InlineData("wslc.exe", "--session", "wslc-cli-me", "system", "session", "run", "timeout", "--kill-after=5s", "0", "df")]
    [InlineData("wslc.exe", "--session", "wslc-cli-admin-me", "system", "session", "run", "timeout", "--kill-after=5s", "5", "df")]
    [InlineData("wslc.exe", "--session", "other", "system", "session", "run", "timeout", "--kill-after=5s", "5", "df")]
    [InlineData("wslc.exe", "--session", "wslc-cli-me", "system", "session", "enter")]
    [InlineData("C:\\Program Files\\WSL\\wslc.exe", "--session", "wslc-cli-me", "system", "session", "run", "timeout", "--kill-after=5s", "5", "df")]
    public void A_command_inside_runs_in_the_one_shape_only(params string[] argv) => Broken(argv).Should().Be("wslc-session");

    [Fact]
    [Critical]
    public void The_list_of_sessions_and_every_question_pass_the_policy()
    {
        Broken("wslc.exe", "system", "session", "list").Should().BeNull();
        foreach (var template in WslcCommands.Reads.Skip(2))
        {
            var values = new List<string> { "wslc-cli-me", "60" };
            values.AddRange(template.Name switch
            {
                "wslc-container-inspect" => [new string('a', 64)],
                "wslc-image-inspect" => ["sha256:" + new string('a', 64)],
                "wslc-volume-inspect" => ["models"],
                "wslc-events" => ["1700000000"],
                _ => [],
            });
            var argv = template.Bind(values).Should().BeOfType<TemplateBinding.Bound>().Subject.Arguments;

            CommandPolicy.Product.Review(new CommandRequest([WslcArgv.Program, .. argv], TimeSpan.FromSeconds(5))).Should().Be(CommandVerdict.Allowed, template.Name);
        }
    }

    [Theory]
    [Critical]
    [InlineData("wslc-cli-me", true)]
    [InlineData("wslc-cli-J. Doe", true)]
    [InlineData("wslc-cli-józef", true)]
    [InlineData("wslc-cli-admin-me", false)]
    [InlineData("wslc-cli-ADMIN-me", false)]
    [InlineData("wslc-cli-", false)]
    [InlineData("wslc-cli-me ", false)]
    [InlineData("wslc-cli-a\"b", false)]
    [InlineData("-wslc-cli-me", false)]
    [InlineData("my-session", false)]
    public void Only_an_accounts_own_session_is_named(string name, bool accepted) => new SlotKind.WslcSession().Accepts(name).Should().Be(accepted);

    [Fact]
    [Critical]
    public void A_group_binds_and_matches_whole_repetitions_only()
    {
        var template = new CommandTemplate(
            "x", CommandScope.Machine, "x", [new ArgPart.Literal("("), new ArgPart.Group("g", [new ArgPart.Literal("-a"), new ArgPart.Slot("n", new SlotKind.Number(0, 9))], "-o", 1, 2), new ArgPart.Literal(")")], TimeSpan.FromSeconds(1), 1);

        template.Bind(["1", "2"]).Should().BeOfType<TemplateBinding.Bound>().Which.Arguments.Should().Equal("(", "-a", "1", "-o", "-a", "2", ")");
        template.Bind([]).Should().BeOfType<TemplateBinding.Refused>();
        template.Bind(["1", "2", "3"]).Should().BeOfType<TemplateBinding.Refused>();
        template.Bind(["10"]).Should().BeOfType<TemplateBinding.Refused>();
        template.Matches(["(", "-a", "1", ")"]).Should().BeTrue();
        template.Matches(["(", "-a", "1", "-o", ")"]).Should().BeFalse();
        template.Matches(["(", "-a", "1", "-a", "-a", "2", ")"]).Should().BeFalse();
        template.Matches(["(", ")"]).Should().BeFalse();
        template.Matches(["(", "-a", "1", "-o", "-a", "1", "-o", "-a", "1", ")"]).Should().BeFalse();
    }
}
