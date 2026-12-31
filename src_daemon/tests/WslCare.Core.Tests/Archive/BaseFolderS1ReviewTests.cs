using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Agents;
using WslCare.Core.Archive;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Archive;

/// <summary>
/// The E9.S1 review round (plan §15r *E9.S1 review round*), the base rules' half, over the distro's layout in a sandbox: a
/// spelling with an empty or <c>.</c> segment never reaches the mount checks (B1); an 8.3 short name on drvfs is refused (M2);
/// a Windows-side manual agent's folders are protected from the distro (M3); without the Windows profile the profile-independent
/// places are still protected and the base is warned (m1); a drvfs mount of a loopback share is refused (m2); a second whole
/// mount of the root disk and a btrfs subvolume are judged as what they are (m6, m7).
/// </summary>
public sealed class BaseFolderS1ReviewTests : IDisposable
{
    // The source is escaped by the kernel, the super options are printed raw (main's PR #10 retro round, O3) — this table had
    // them escaped until the rebase of 2026-10-07, which the parser no longer decodes.
    private const string MountInfo =
        "523 504 8:96 / / rw,relatime - ext4 /dev/sdg rw,discard,errors=remount-ro,data=ordered\n" +
        @"481 523 0:153 / /mnt/c rw,noatime - 9p C:\134 rw,aname=drvfs;path=C:\;uid=1000;gid=1000;symlinkroot=/mnt/,cache=0x5,access=client,msize=65536,trans=fd,rfd=5,wfd=5" + "\n" +
        @"482 523 0:160 / /mnt/lh rw,noatime - 9p \134\134localhost\134C$ rw,aname=drvfs;path=\\localhost\C$;uid=1000;gid=1000;symlinkroot=/mnt/,cache=0x5,access=client,msize=65536,trans=fd,rfd=7,wfd=7" + "\n" +
        "600 523 0:60 / /dev/shm rw,nosuid,nodev - tmpfs tmpfs rw\n" +
        "702 523 8:96 / /data rw,relatime - ext4 /dev/sdg rw\n" +
        "703 523 8:96 /home/me/.claude /mnt/bound rw,relatime - ext4 /dev/sdg rw\n" +
        "706 523 0:46 /@srv /srv/sub rw,relatime - btrfs /dev/sdh rw,subvol=/@srv\n";

    private readonly LinuxSandbox _sandbox = new("base-s1-review");

    public BaseFolderS1ReviewTests() => _sandbox.Write("/proc/self/mountinfo", MountInfo);

    public void Dispose() => _sandbox.Dispose();

    private void Folder(string distro) => Directory.CreateDirectory(_sandbox.Paths.DistroPath(distro));

    private BaseFolderReport Judge(string given, string profile = "", params string[] windowsAgentFolders) =>
        BaseFolderRules.Judge(_sandbox.Paths, _sandbox.Files, new BaseFolderContext(ExtraAgentRules.CleanupRoots(ActionRegistry.Product, _sandbox.Paths.Home, _sandbox.Paths.Rules), profile) { WindowsAgentFolders = windowsAgentFolders }, given);

    /// <summary>B1: a spelling the kernel resolves to the same folder must not be judged as another one — an empty segment, a
    /// <c>.</c> segment, a doubled leading slash. Refused by the shape before any mount is looked at.</summary>
    [Theory]
    [Additional]
    [InlineData("//mnt/c/Users/me/.claude")]
    [InlineData("/mnt/./c/Users/me/AppData/Local/Temp")]
    [InlineData("/mnt/c/Users/me/./.claude")]
    [InlineData("/mnt//c")]
    [InlineData("//mnt/bound/archive")]
    [InlineData("//dev/shm/x")]
    public void A_spelling_with_an_empty_or_dot_segment_is_refused_before_any_mount_is_looked_at(string given)
    {
        Folder(given.Replace("//", "/", StringComparison.Ordinal).Replace("/./", "/", StringComparison.Ordinal));

        Judge(given).Rule.Should().Be(BaseFolderRule.Shape, Judge(given).Refusal);
    }
}
