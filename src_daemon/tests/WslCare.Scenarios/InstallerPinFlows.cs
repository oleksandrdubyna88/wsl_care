using System.Runtime.Versioning;
using System.Security.Cryptography;

using FluentAssertions;

using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>The hash of the installer that an extension carries, held against the file at the tag (<c>verify-installer-pin.sh</c>).</summary>
[SupportedOSPlatform("linux")]
public sealed class InstallerPinFlows
{
    [Fact]
    [Critical]
    public async Task An_extension_is_released_only_with_the_hash_of_the_installer_at_the_tag_that_it_names()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), ReleaseScripts.LinuxOnly);
        using var root = new TempRoot("installer-pin");
        var checkout = root.Dir("checkout");
        var installer = root.File("checkout/install.sh", "echo released\n");
        var hash = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(installer, TestContext.Current.CancellationToken)));
        await GitAsync(checkout, "init", "-q");
        await GitAsync(checkout, "add", "install.sh");
        await GitAsync(checkout, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false", "commit", "-qm", "x");
        await GitAsync(checkout, "tag", "daemon-v1.2.3");
        // The file of the checkout is a later one: only the tag's counts.
        root.File("checkout/install.sh", "echo later\n");

        (await PinnedAsync(root, checkout, "1.2.3", hash)).Exit.Should().Be(0);
        (await PinnedAsync(root, checkout, "1.2.3", new string('0', 64))).Exit.Should().Be(1);
        (await PinnedAsync(root, checkout, "1.2.4", hash)).Exit.Should().Be(1);
    }

    private static Task<ChildResult> PinnedAsync(TempRoot root, string checkout, string version, string hash)
    {
        root.File("checkout/src_vs_code/min-daemon.json", $"{{ \"installDaemon\": \"{version}\", \"installerSha256\": \"{hash}\" }}\n");

        return ReleaseScripts.RunAsync("verify-installer-pin.sh", [], checkout);
    }

    private static async Task GitAsync(string checkout, params string[] args)
    {
        var result = await ChildProcess.RunAsync("/usr/bin/git", args, new Dictionary<string, string?>(), checkout, TimeSpan.FromSeconds(60));
        result.Exit.Should().Be(0, result.Stdout + result.Stderr);
    }
}
