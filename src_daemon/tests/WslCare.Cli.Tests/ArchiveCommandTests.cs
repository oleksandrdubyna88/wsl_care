using FluentAssertions;
using WslCare.Core.Hosting;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// E9.S0 in-process over the distro's layout (plan §15r D1, D7): <c>archive check-base</c> answers the base rules as this user and
/// refuses root (exit 81); <c>config set archive.baseFolder</c> writes the user layer only when the same rules accept the folder.
/// </summary>
public sealed class ArchiveCommandTests : IDisposable
{
    private const string MountInfo =
        "523 504 8:96 / / rw,relatime - ext4 /dev/sdg rw,discard,errors=remount-ro,data=ordered\n" +
        "479 523 0:154 / /mnt/v rw,relatime - 9p V: rw,aname=drvfs;path=V:;uid=1000;gid=1000;metadata;symlinkroot=/mnt/,cache=0x5,access=client,msize=65536,trans=fd,rfd=3,wfd=3\n";

    private readonly LinuxSandbox _sandbox = new("archive-cmd");

    public ArchiveCommandTests() => _sandbox.Write("/proc/self/mountinfo", MountInfo);

    public void Dispose() => _sandbox.Dispose();

    private CliHost Host(bool root = false) =>
        new CliHost(_sandbox.Paths, _sandbox.Files, new FixedTimeProvider(), new RecordingCommandRunner())
        {
            Privilege = new ProcessPrivilege(root, "a test says so"),
        };

    private void Folder(string distro) => Directory.CreateDirectory(_sandbox.Paths.DistroPath(distro));

    /// <summary>Plan §15s D3, the E10.S1 plan round's finding 1: the extension's <i>Stop archiving</i> writes the EXPLICIT empty value — and
    /// it must win over a machine-layer base, or the next timer would still archive. Through the real CLI: a machine base, the user's
    /// empty value, then the effective base is none.</summary>
    [Fact]
    [Critical]
    public void The_users_empty_base_folder_wins_over_a_machine_layer_base()
    {
        Folder("/mnt/v/ai-archive");
        _sandbox.Write("/etc/wsl-care/config.json", """{ "archive": { "baseFolder": "/mnt/v/ai-archive" } }""");
        CliRun.Over(Host(), "config", "get", "archive.baseFolder").Stdout.Should().Contain("/mnt/v/ai-archive", "the machine layer sets it");

        var set = CliRun.Over(Host(), "config", "set", "archive.baseFolder", "");
        var effective = CliRun.Over(Host(), "config", "get", "archive.baseFolder");

        set.Exit.Should().Be((int)ExitCode.Ok, set.Stderr);
        effective.Stdout.Should().NotContain("/mnt/v/ai-archive", "the user's empty value is the effective one: no archive");
    }
}
