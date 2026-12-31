using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Processes;

namespace WslCare.Core.Tests.Processes;

/// <summary>
/// Where the distro sees the Windows system drive (<see cref="WindowsSystemDrive.Mount"/>, over <c>/proc/self/mountinfo</c>)
/// and whether WSL interop can run a Windows program (<see cref="WindowsSystemDrive.InteropRefusal"/>) — one fixture per
/// shape the rule must take or refuse. Pure text: these run on every leg. The resolver's use of both is
/// <see cref="SystemDriveResolverTests"/>.
/// </summary>
public sealed class WindowsSystemDriveTests
{
    /// <summary>The system drive's line of <c>/proc/self/mountinfo</c> on the owner's machine, 2026-10-04 (WSL 2.7.10,
    /// kernel 6.18), UNEDITED — it holds no user data (<c>uid=1000</c> is the default account's number, not a name).</summary>
    private const string ObservedC =
        @"487 523 0:159 / /mnt/c rw,noatime - 9p C:\134 rw,aname=drvfs;path=C:\;uid=1000;gid=1000;symlinkroot=/mnt/,cache=0x5,access=client,msize=65536,trans=fd,rfd=6,wfd=6";

    private static Reading<SystemDriveMount> MountOf(string mountInfo) => WindowsSystemDrive.Mount(mountInfo, "/mnt/");

    private static string Refusal(string mountInfo) =>
        MountOf(mountInfo).Should().BeOfType<Reading<SystemDriveMount>.Unavailable>().Which.Reason;

    [Fact]
    [Critical]
    public void A_9p_line_is_judged_by_its_path_option_never_by_its_source_label()
    {
        Refusal(@"501 523 0:171 / /mnt/c rw,noatime - 9p C:\134 rw,aname=drvfs;path=D:\;uid=1000").Should().Contain(@"C:\");
        Refusal(@"502 523 0:172 / /mnt/c rw,noatime - 9p C:\134 rw,aname=other;path=C:\").Should().Contain(@"C:\");
    }

    [Fact]
    [Critical]
    public void A_bind_of_a_folder_of_the_drive_is_not_the_drive()
    {
        var folder = ObservedC.Replace("487 523 0:159 / /mnt/c ", "902 523 0:159 /Windows /srv/win ", StringComparison.Ordinal);

        MountOf(folder + "\n" + ObservedC).Should().Be(Reading.Of(new SystemDriveMount("/mnt/c", 0, 159)));
        Refusal(folder).Should().Contain("nothing is mounted at /mnt/c");
    }
}
