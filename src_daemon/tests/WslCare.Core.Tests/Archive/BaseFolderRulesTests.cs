using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Agents;
using WslCare.Core.Archive;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Archive;

/// <summary>
/// Plan §15r D7 (E9.S0) — where the archive may live, judged in the distribution: a Windows drive path placed at its drvfs mount,
/// an existing folder never created, no link on the way, no root, not the home, nothing it moves or a cleanup removes, nothing a
/// shutdown empties, writable — and what a person should know when it is accepted. Over the distro's layout in a sandbox, so it
/// runs on every leg; the mode warnings are Linux's own.
/// </summary>
public sealed class BaseFolderRulesTests : IDisposable
{
    /// <summary>The mount table of the owner's distribution as observed (2026-10-04, WSL 2.7.10: the root disk and two drvfs
    /// drives, one of them a network drive), plus a tmpfs and a FAT stick to judge.</summary>
    private const string MountInfo =
        "523 504 8:96 / / rw,relatime - ext4 /dev/sdg rw,discard,errors=remount-ro,data=ordered\n" +
        "479 523 0:154 / /mnt/v rw,relatime - 9p V: rw,aname=drvfs;path=V:;uid=1000;gid=1000;metadata;symlinkroot=/mnt/,cache=0x5,access=client,msize=65536,trans=fd,rfd=3,wfd=3\n" +
        @"483 523 0:157 / /mnt/d rw,noatime - 9p D:\134 rw,aname=drvfs;path=D:\;uid=1000;gid=1000;symlinkroot=/mnt/,cache=0x5,access=client,msize=65536,trans=fd,rfd=6,wfd=6" + "\n" +
        "600 523 0:60 / /srv/ram rw,nosuid,nodev - tmpfs tmpfs rw,size=1024k\n" +
        "601 523 8:113 / /media/stick rw,relatime - vfat /dev/sdh1 rw,fmask=0022\n";

    private readonly LinuxSandbox _sandbox = new("base-folder");

    public BaseFolderRulesTests() => _sandbox.Write("/proc/self/mountinfo", MountInfo);

    public void Dispose() => _sandbox.Dispose();

    private string Folder(string distro)
    {
        var path = _sandbox.Paths.DistroPath(distro);
        Directory.CreateDirectory(path);
        return path;
    }

    private BaseFolderReport Judge(string given) =>
        BaseFolderRules.Judge(_sandbox.Paths, _sandbox.Files, ExtraAgentRules.CleanupRoots(ActionRegistry.Product, _sandbox.Paths.Home, _sandbox.Paths.Rules), given);

    /// <summary>The archive never mixes with what it moves, nor with what a cleanup removes — an archive under <c>~/.cache</c> would
    /// be deleted by A17, one inside <c>~/.claude</c> would be inside what it archives.</summary>
    [Theory]
    [Critical]
    [InlineData("/home/me/.claude/archive")]
    [InlineData("/home/me/.gemini")]
    [InlineData("/home")]
    [InlineData("/home/me/git/archive")]
    [InlineData("/tmp/claude/archive")]
    [InlineData("/tmp/archive")]
    [InlineData("/home/me/.cache/ms-playwright/archive")]
    [InlineData("/home/me/.config/wsl-care/archive")]
    [InlineData("/var/lib/wsl-care/archive")]
    public void A_base_inside_or_holding_an_agent_folder_git_claude_temp_a_cleanup_folder_or_the_products_own_is_refused(string given)
    {
        Folder(given);
        Folder("/home/me/.claude");

        Judge(given).Should().Match<BaseFolderReport>(r => !r.Accepted && r.Rule == BaseFolderRule.Overlap);
    }

    [Fact]
    [Critical]
    public void A_filesystem_a_shutdown_empties_is_refused()
    {
        Folder("/srv/ram/archive");

        Judge("/srv/ram/archive").Should().Match<BaseFolderReport>(r => r.Rule == BaseFolderRule.Volatile && r.Refusal.Contains("tmpfs"));
    }
}
