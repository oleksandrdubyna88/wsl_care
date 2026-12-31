using FluentAssertions;

using WslCare.Core.Archive;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Archive;

/// <summary>
/// Plan §15r D7 (E9.S0) — the base rules on the Windows side, over a profile in a temporary folder and the real file system: a
/// drive folder accepted with its drive's kind, a Linux path, a drive root, a folder inside an agent's, inside the temporary folder
/// or reached through a junction refused. The Windows legs only (the rules read the drive and the reparse points).
/// </summary>
public sealed class WindowsBaseFolderTests : IDisposable
{
    private const string WindowsOnly = "the Windows side's rules read a Windows drive and its reparse points: the Windows legs";

    private readonly TempRoot _root = new("windows-base");

    public void Dispose() => _root.Dispose();

    private WindowsHostPaths Paths => new(new WindowsEnvironment(
        _root.Dir("profile"), _root.Dir(@"profile\AppData\Roaming"), _root.Dir(@"profile\AppData\Local"), _root.Dir("programdata"), _root.Dir("temp")));

    private BaseFolderReport Judge(string given)
    {
        var paths = Paths;
        return BaseFolderRules.Judge(paths, new PhysicalFileSystem(paths), [], given);
    }

    [Theory]
    [Critical]
    [InlineData(@"profile\.claude\archive")]
    [InlineData(@"profile\AppData\Roaming\Antigravity\archive")]
    [InlineData(@"temp\archive")]
    public void A_folder_inside_an_agents_folder_or_the_temporary_folder_is_refused(string relative)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);

        Judge(_root.Dir(relative)).Rule.Should().Be(BaseFolderRule.Overlap);
    }

    /// <summary>E9.S0 review round S3: a share that is this machine — the distribution's own files, a loopback name, this machine's
    /// name — or an administrative share reaches the protected places under another spelling; refused before anything is looked
    /// at (every leg: no disk is read).</summary>
    [Theory]
    [Additional]
    [InlineData(@"\\wsl$\Ubuntu\home\me\archive")]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\me\archive")]
    [InlineData(@"\\localhost\share\archive")]
    [InlineData(@"\\127.0.0.1\share\archive")]
    [InlineData(@"\\0--1.ipv6-literal.net\share\archive")]
    [InlineData(@"\\nas\C$\archive")]
    [InlineData(@"\\nas\ADMIN$\archive")]
    [InlineData(@"\\nas\C$/Users\me\archive")]
    [InlineData(@"\\localhost.\share\archive")]
    [InlineData(@"\\0-0-0-0-0-0-0-1.ipv6-literal.net\share\archive")]
    [InlineData(@"\\127.0.0.2\share\archive")]
    public void A_share_that_is_this_machine_or_an_administrative_share_is_refused(string given)
    {
        var report = Judge(given);

        report.Rule.Should().Be(BaseFolderRule.Shape, report.Refusal);
    }
}
