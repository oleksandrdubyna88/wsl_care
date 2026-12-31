using FluentAssertions;

using WslCare.Core.Hosting;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// WR-T1 (PLAN_windows_runner.md §3.12): <c>act</c> on the Windows side. The distro's rule — every act is root's — is inverted there:
/// A23 runs in the person's own, unelevated process, and an elevated one is refused. Over a sandboxed layout; no real temp folder
/// is in reach, and nothing is deleted (a preview, or a refusal before any file is read).
/// </summary>
public sealed class ActWindowsTests
{
    private const string WindowsOnly = "a CliHost over a Windows layout is built on Windows only (its probe); the Linux legs run the other test";

    private static CliHost Host(SandboxHost windows, bool elevated) =>
        new(windows.Paths, windows.Files, new FixedTimeProvider(), new RecordingCommandRunner())
        {
            Privilege = new ProcessPrivilege(elevated, elevated ? "this process is elevated" : "this process is not elevated"),
            UserSid = () => windows.Files.OwnerSidOf(windows.Paths.TempDirectory),
        };

    [Fact]
    [Critical]
    public void An_elevated_windows_process_is_refused_before_anything_is_read()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var windows = new SandboxHost("act-a23-elevated");

        var (exit, stdout, stderr) = CliRun.Over(Host(windows, elevated: true), "act", "A23", "--confirm");

        exit.Should().Be((int)ExitCode.NotAsRoot);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("NOT elevated").And.Contain("Nothing was done");
        Directory.Exists(windows.Paths.StateDirectory).Should().BeFalse("no run lock, no state: the refusal came first");
    }
}
