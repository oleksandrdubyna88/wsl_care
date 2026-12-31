using FluentAssertions;

using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// The <c>config</c> verbs end to end over a sandboxed host: accepted, refused, the broken user
/// layer reported and repaired, and the JSON contract the extension reads.
/// </summary>
public sealed class ConfigCommandTests
{

    [Fact]
    [Critical]
    public void Set_validates_writes_the_user_layer_and_get_then_shows_the_user_layer()
    {
        using var sandbox = new SandboxHost("cfg-set");

        var set = CliRun.Over(sandbox, "config", "set", "volumes.anonymousMaxGb", "25");
        var get = CliRun.Over(sandbox, "config", "get", "volumes.anonymousMaxGb");

        set.Exit.Should().Be(0);
        set.Stderr.Should().BeEmpty();
        set.Stdout.Trim().Should().Be("volumes.anonymousMaxGb = 25                       (user)");
        get.Stdout.Trim().Should().EndWith("(user)");
        sandbox.ReadUserConfig().Should().Contain("\"anonymousMaxGb\": 25");
    }
}
