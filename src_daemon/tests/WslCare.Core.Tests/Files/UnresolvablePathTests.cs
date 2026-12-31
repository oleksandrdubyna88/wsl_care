using FluentAssertions;

using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Files;

/// <summary>
/// Fail closed: a component whose link status cannot be read is never taken for a plain name, so
/// every destructive operation through it is refused by <see cref="DeletionRule.Unresolvable"/> and
/// nothing is deleted, moved or written.
/// </summary>
/// <remarks>The seam tests hand <see cref="PhysicalFileSystem"/> the REAL link reader for every
/// component except one, which throws exactly what an access denial throws. The last test denies a
/// real directory, because the seam proves the decision and only the disk proves the real reader
/// reports the failure at all (measured 2026-10-02: <c>FileInfo.LinkTarget</c> alone answers
/// <c>null</c> for an unreadable component, on both families).</remarks>
public sealed class UnresolvablePathTests
{

    [Fact]
    [Critical]
    public async Task A_directory_this_account_may_not_read_refuses_a_delete_under_it_as_unresolvable()
    {
        using var host = new SandboxHost("unresolvable-acl");
        var (root, locked) = Layout(host);
        var file = host.Root.File("work/locked/a.txt", "x");
        DeletionVerdict verdict;
        await using (var denial = await AccessDenial.TryDenyAsync(locked))
        {
            Assert.SkipWhen(denial is null, "this account cannot be denied access to its own directory (root or elevated)");
            verdict = host.Files.DeleteFile(file, new DeletionScope(root, "test"));
        }

        File.Exists(file).Should().BeTrue("the denial was lifted and the file is still there");
        verdict.Should().BeOfType<DeletionVerdict.Refused>().Which.Rule.Should().Be(DeletionRule.Unresolvable);
    }

    /// <summary><c>work/</c> is the declared root, <c>work/locked/</c> the component that cannot be inspected.</summary>
    private static (string Root, string Locked) Layout(SandboxHost host) => (host.Root.Dir("work"), host.Root.Dir("work/locked"));
}
