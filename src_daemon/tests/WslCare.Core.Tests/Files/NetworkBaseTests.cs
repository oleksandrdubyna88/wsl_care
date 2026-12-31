using FluentAssertions;

using WslCare.Core.Files;

namespace WslCare.Core.Tests.Files;

/// <summary>
/// Plan §15r, *E9 live gate step 8, first run (2026-10-10)*: on the owner's NAS, `archive run` refused both spellings of the base. A
/// mapped drive's files are answered by <c>GetFinalPathNameByHandle</c> under their UNC root, which the in-place check read as a link
/// (N1); <c>FlushFileBuffers</c> on a folder handle answers <c>ERROR_INVALID_FUNCTION</c> over SMB (N2); and the lease's refusal had
/// dropped the folder's own reason (N3).
/// </summary>
public sealed class NetworkBaseTests
{

    [Theory]
    [Additional]
    [InlineData(0, false, true)]
    [InlineData(0, true, true)]
    [InlineData(1, true, true)]
    [InlineData(1, false, false)]
    [InlineData(5, true, false)]
    public void Over_smb_a_folder_flush_the_redirector_does_not_offer_counts_as_done_and_nothing_else_does(int error, bool remote, bool done)
    {
        (NetworkPaths.FolderFlushed(error, remote) == 0).Should().Be(done);
    }
}
