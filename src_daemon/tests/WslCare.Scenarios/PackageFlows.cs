using System.Runtime.Versioning;
using System.Text;

using FluentAssertions;

using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// The release archive (plan §9, §15e #1; E4.S2 — E4.S1's open item): <c>.github/scripts/package-daemon.sh</c>, the
/// script release.yml packs every RID with, run here against a stub binary, and its archive LISTED — exactly the
/// members install.sh unpacks, regular files and folders only, under one top folder — then handed to the real
/// install.sh, which must install it. The members are derived from install.sh's own unpack loop, so the packer and the
/// installer cannot drift apart without this going red.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class PackageFlows
{

    private static void Linux() => Assert.SkipUnless(OperatingSystem.IsLinux(), ReleaseScripts.LinuxOnly);

    private static Task<(ChildResult Result, string Archive)> PackAsync(TempRoot root, string rid, byte[] binary, string binaryName = "wsl-care") =>
        PackagePathFlows.PackAsync(root, rid, binary, binaryName);

    [Fact]
    [Critical]
    public async Task The_installer_installs_the_archive_the_release_script_packed()
    {
        Linux();
        using var root = new TempRoot("package-install");
        using var world = new InstallWorld("packed");
        var (result, archive) = await PackAsync(root, "linux-x64", Encoding.UTF8.GetBytes(world.StubScript()));
        result.Exit.Should().Be(0, result.Stderr);
        world.PublishFiles(InstallWorld.NewestDaemon, "linux-x64", archive, archive + ".sha256");

        var install = await world.RunAsync();

        install.Exit.Should().Be(0, $"install.sh must accept what release.yml packs:\n{install.Stdout}\n{install.Stderr}");
        File.ReadAllText(world.At(InstallWorld.BinaryPath)).Should().Be(world.StubScript(), "the packed binary is what was installed");
        foreach (var unit in ShippedFiles.UnitNames)
        {
            File.ReadAllBytes(world.At($"/etc/systemd/system/{unit}")).Should().Equal(File.ReadAllBytes(Path.Combine(ShippedFiles.SystemdDirectory, unit)));
        }

        File.ReadAllBytes(world.At("/etc/wsl-care/config.json")).Should().Equal(File.ReadAllBytes(ShippedFiles.MachineConfig));
        world.StubInvocations.Should().NotBeEmpty("the installed binary was run by the installer's verification");
    }
}

/// <summary>
/// The packaging script on EVERY operating system the release builds on (E4 review B1/B2): the Windows release leg runs
/// <c>package-daemon.sh</c> under Git Bash and hands the path it prints to <c>attest-build-provenance</c> and
/// <c>upload-artifact</c> — Windows programs, which read an MSYS path such as <c>/d/a/…</c> as <c>D:\d\a\…</c>. Run here
/// under the bash the workflows use (Git for Windows' on Windows), the printed path is opened by .NET, a program that is
/// not bash, exactly as the actions would open it.
/// </summary>
public sealed class PackagePathFlows
{
    private const string Version = "0.1.0";

    internal static async Task<(ChildResult Result, string Archive)> PackAsync(TempRoot root, string rid, byte[] binary, string binaryName = "wsl-care")
    {
        var publish = root.Dir("publish");
        File.WriteAllBytes(Path.Combine(publish, binaryName), binary);
        var result = await ReleaseScripts.RunAsync("package-daemon.sh", [Version, rid, publish, root.Under("out")], root.Path);
        return (result, result.StdoutLines.LastOrDefault() ?? string.Empty);
    }
}
