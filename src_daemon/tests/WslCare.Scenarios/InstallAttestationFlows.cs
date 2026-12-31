using System.Runtime.Versioning;

using FluentAssertions;

using WslCare.FakeTool;

using static WslCare.Scenarios.InstallChecks;

namespace WslCare.Scenarios;

/// <summary><c>install.sh</c>'s attestation (plan §15e #4, E4.S1, the E5 code round): a refused or missing attestation, the
/// exact signer identity, the bundle decoder, the gh it accepts, a run without gh (and the last-resort line it is told), and
/// the escape that skips the check. See <see cref="InstallFlows"/> for the harness.</summary>
/// <remarks>Linux only: the script is POSIX sh over GNU coreutils and tar, which the Linux CI legs have and the Windows
/// leg does not. Run by hand in WSL from a copy of the worktree under <c>/tmp</c>, as the test user — never as root, so a
/// path that escaped the prefix would be refused by the operating system.</remarks>
[SupportedOSPlatform("linux")]
public sealed class InstallAttestationFlows
{
    /// <summary>The value after <paramref name="flag"/> in <paramref name="call"/>, or empty.</summary>
    private static string ValueOf(FakeCall call, string flag)
    {
        var at = call.Argv.ToList().IndexOf(flag);
        return at >= 0 && at + 1 < call.Argv.Count ? call.Argv[at + 1] : string.Empty;
    }

    [Fact]
    [Critical]
    public async Task Under_sudo_root_verifies_a_bundle_it_fetched_itself_with_no_login_no_token_and_no_runuser()
    {
        Linux();
        using var world = new InstallWorld("sudo-user") { SudoUser = "alice", GhToken = "ghp_not_for_the_installer" };

        Succeeded(await world.RunAsync());

        world.CallsOf("runuser").Should().BeEmpty("the person who ran sudo has no say in the verdict: their gh login, config and cache are not used");
        var verify = Verifications(world).Should().ContainSingle().Subject;
        ValueOf(verify, "--bundle").Should().StartWith(world.Temp, "the bundle is the one root fetched into its own temporary folder");
        foreach (var variable in new[] { "HOME", "GH_CONFIG_DIR", "XDG_CONFIG_HOME", "XDG_CACHE_HOME", "XDG_DATA_HOME", "XDG_STATE_HOME" })
        {
            verify.Environment.Should().ContainKey(variable).WhoseValue.Should().StartWith(world.Temp, $"gh's {variable} is inside the installer's temporary folder, nobody's home");
        }

        verify.Environment.Should().NotContainKey("GH_TOKEN", "a bundle needs no login, so no token is handed to gh");
        var api = world.CallsOf("curl").Should().ContainSingle(c => c.Argv[1].StartsWith(InstallWorld.AttestationsApi, StringComparison.Ordinal)).Subject;
        api.Argv.Should().NotContain(a => a.Contains("Authorization", StringComparison.OrdinalIgnoreCase), "the attestation API of a public repository is read unauthenticated");
    }

    [Fact]
    [Critical]
    public async Task An_attestation_of_another_release_tag_is_refused_the_identity_is_the_tag_of_the_version_installed()
    {
        Linux();
        using var world = new InstallWorld("other-tag");
        world.Publish(InstallWorld.NewestDaemon, "linux-x64", signers: [InstallWorld.GenuineSigner("0.0.9")]);
        var before = world.Tree();

        var result = await world.RunAsync();

        FailedAt(result, "attestation");
        NothingChanged(world, before);
        var verify = Verifications(world).Should().ContainSingle().Subject;
        ValueOf(verify, "--cert-identity").Should().Be(InstallWorld.SignerIdentity(InstallWorld.NewestDaemon), "pinned to release.yml AT the tag daemon-v<version>");
        verify.Argv.Should().Contain("--deny-self-hosted-runners").And.NotContain("--signer-workflow", "gh matches a signer workflow as a prefix, whatever the ref");
        ValueOf(verify, "--repo").Should().Be(InstallWorld.Repo);
    }

    [Theory]
    [Critical]
    [InlineData("")]
    [InlineData("/usr/bin/mawk")]
    [InlineData("/usr/bin/gawk")]
    public async Task A_real_github_bundle_is_decompressed_byte_for_byte_so_gh_reads_its_signer(string awk)
    {
        Linux();
        Assert.SkipWhen(awk.Length > 0 && !File.Exists(awk), $"{awk} is not installed here");
        using var world = new InstallWorld("captured-bundle", awk: awk);
        var digest = world.Publish(InstallWorld.NewestDaemon, "linux-x64");
        world.ServeAttestations(digest, [File.ReadAllBytes(ScenarioHome.Fixture("attestation/cli-cli-gh_2.60.0_linux_amd64.tar.gz.json.sn"))]);
        var before = world.Tree();

        var result = await world.RunAsync();

        FailedAt(result, "attestation");
        result.Stderr.Should().Contain("https://github.com/cli/cli/.github/workflows/deployment.yml@refs/heads/trunk",
            "the fake gh read the captured bundle's certificate — only an exact decompression of its 133 snappy elements gives it valid JSON");
        NothingChanged(world, before);
    }

    [Fact]
    [Critical]
    public async Task No_attestation_or_an_unreadable_bundle_is_refused_before_anything_is_installed()
    {
        Linux();
        foreach (var (purpose, bundles, says) in new (string, byte[][], string)[]
        {
            ("none", [], "no attestation"),
            ("corrupt", [[0x05, 0x00, 0x41]], "could not be read"),
        })
        {
            using var world = new InstallWorld($"attestation-{purpose}");
            world.ServeAttestations(world.Publish(InstallWorld.NewestDaemon, "linux-x64"), bundles);
            var before = world.Tree();

            var result = await world.RunAsync();

            FailedAt(result, "attestation");
            result.Stderr.Should().Contain(says, purpose);
            NothingChanged(world, before);
        }
    }

    /// <summary>#257: no hand-made step before an installation. The second case is a <c>/tmp</c> that starts no programs.</summary>
    [Theory]
    [Critical]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Without_a_gh_the_installer_brings_its_own_verifies_with_it_and_leaves_nothing_of_it(bool temporaryFolderStartsNothing)
    {
        Linux();
        using var world = new InstallWorld($"own-gh-{temporaryFolderStartsNothing}", withoutTools: ["gh"]);
        world.ServeOwnGh(temporaryFolderStartsNothing ? $"case \"$0\" in '{world.Temp}'/*) exit 126 ;; esac\n" : string.Empty);
        Directory.CreateDirectory(world.At("/opt"));

        var result = await world.RunAsync();

        Succeeded(result);
        result.Stdout.Should().Contain("for this run only");
        Verifications(world).Should().ContainSingle();
        Directory.EnumerateFileSystemEntries(world.Temp).Should().BeEmpty();
        Directory.EnumerateFileSystemEntries(world.At("/opt")).Select(Path.GetFileName).Should().Equal("wsl-care");
    }

    [Fact]
    [Critical]
    public async Task A_gh_with_other_bytes_than_the_known_ones_is_never_started_and_nothing_is_installed()
    {
        Linux();
        using var world = new InstallWorld("other-gh", withoutTools: ["gh"]);
        world.ServeAnotherGh();
        var before = world.Tree();

        var result = await world.RunAsync();

        FailedAt(result, "preflight");
        result.Stderr.Should().Contain("is not the file this installer knows");
        world.CallsOf("gh").Should().BeEmpty();
        world.CallsOf("curl").Should().ContainSingle("the archive is not even asked for");
        NothingChanged(world, before);
    }
}
