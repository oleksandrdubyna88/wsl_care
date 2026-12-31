using FluentAssertions;

using WslCare.Core.Config;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Config;

/// <summary>Plan §15q, the E7.S0 review round (own reviews: security, correctness) — the configuration findings.</summary>
public sealed class ConfigReviewRoundTests : IDisposable
{

    private readonly LinuxSandbox _sandbox = new("config-review-round");

    public void Dispose() => _sandbox.Dispose();

    /// <summary>S6: a linked <c>~/.config/wsl-care</c> must not lead root's read anywhere — no link anywhere below the home, and
    /// nothing about a file outside the user's tree (its owner, its mode) in the reason.</summary>
    [Fact]
    [Critical]
    public void A_link_on_the_way_to_the_user_layer_is_refused_and_nothing_beyond_it_is_described()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "a link needs no privilege on Linux; run in WSL or on the Linux legs");
        var elsewhere = _sandbox.Write("/root/wsl-care/config.json", """{ "dryRun": false }""");
        var config = _sandbox.Paths.DistroPath("/home/me/.config");
        Directory.CreateDirectory(config);
        Directory.CreateSymbolicLink(Path.Combine(config, "wsl-care"), Path.GetDirectoryName(elsewhere)!);

        var result = ConfigLoader.Load(_sandbox.Paths, _sandbox.Files);

        result.Should().BeOfType<ConfigLoadResult.ObserveOnly>();
        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("link").And.NotContain("mode").And.NotContain("uid");
        result.Config.Bool(ConfigKeys.DryRun).Should().BeTrue();
    }
}
