using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

using FluentAssertions;

using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// The two refusals release-extension.yml rests on (E5.S3), run as it runs them: the guard
/// (<c>release-extension-guard.sh</c> — the tag, package.json, the publisher, main, and THE MECHANICAL LIVE GATE: the
/// minimum daemon published and verified in POST_DEPLOY.md, plan §15g M4) and the asset set
/// (<c>verify-extension-assets.sh</c> — the .vsix and its .sha256, nothing else). Each refusal is asserted by its exit code:
/// a check that prints and exits 0 stops nothing. GitHub is a fake <c>gh</c> on PATH that answers the release query and
/// records what it was asked.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class ReleaseExtensionScriptFlows
{
    private static void Linux() => Assert.SkipUnless(OperatingSystem.IsLinux(), ReleaseScripts.LinuxOnly);

    /// <summary>The set as the build makes it: the .vsix and a true .sha256.</summary>
    private static string AssetSet(TempRoot root, string version)
    {
        var dir = root.Dir("assets");
        var name = ReleaseFiles.ExtensionVsix(version);
        var bytes = Encoding.UTF8.GetBytes("PK fake vsix");
        File.WriteAllBytes(Path.Combine(dir, name), bytes);
        File.WriteAllText(Path.Combine(dir, name + ".sha256"), $"{Convert.ToHexStringLower(SHA256.HashData(bytes))}  {name}\n");
        return dir;
    }

    [Fact]
    [Additional]
    public async Task The_extension_asset_set_passes_whole_and_is_refused_broken()
    {
        Linux();
        var damage = new (string What, Action<string> Break, string Says)[]
        {
            ("the .vsix missing", dir => File.Delete(Path.Combine(dir, ReleaseFiles.ExtensionVsix("0.1.0"))), "expected exactly"),
            ("the .sha256 missing", dir => File.Delete(Path.Combine(dir, ReleaseFiles.ExtensionVsix("0.1.0") + ".sha256")), "expected exactly"),
            ("an extra file", dir => File.WriteAllText(Path.Combine(dir, "notes.txt"), "x"), "expected exactly"),
            ("a tampered .vsix", dir => File.AppendAllText(Path.Combine(dir, ReleaseFiles.ExtensionVsix("0.1.0")), "x"), "does not match its .sha256"),
            ("a .sha256 naming another file", dir => File.WriteAllText(Path.Combine(dir, ReleaseFiles.ExtensionVsix("0.1.0") + ".sha256"), new string('0', 64) + $"  {ReleaseFiles.ExtensionVsix("0.0.9")}\n"), $"names '{ReleaseFiles.ExtensionVsix("0.0.9")}'"),
            ("a .sha256 naming another package", dir => File.WriteAllText(Path.Combine(dir, ReleaseFiles.ExtensionVsix("0.1.0") + ".sha256"), new string('0', 64) + "  another-package-0.1.0.vsix\n"), "is not one"),
            // E7.S5a: from the targeted release on, the universal package name is refused by name.
            ("the universal package", dir => File.WriteAllText(Path.Combine(dir, $"{ReleaseFiles.ExtensionName}-0.1.0.vsix"), "PK"), "the universal package name; from E7.S5a on the package is"),
        };

        using (var root = new TempRoot("ext-assets-ok"))
        {
            var ok = await ReleaseScripts.RunAsync("verify-extension-assets.sh", ["0.1.0", AssetSet(root, "0.1.0")], root.Path);
            ok.Exit.Should().Be(0, ok.Stdout + ok.Stderr);
        }

        foreach (var (what, breakIt, says) in damage)
        {
            using var root = new TempRoot("ext-assets-bad");
            var dir = AssetSet(root, "0.1.0");
            breakIt(dir);

            var result = await ReleaseScripts.RunAsync("verify-extension-assets.sh", ["0.1.0", dir], root.Path);

            result.Exit.Should().Be(1, $"{what}:\n{result.Stdout}");
            result.Stdout.Should().Contain(says, what);
        }
    }
}
