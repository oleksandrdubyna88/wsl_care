using FluentAssertions;

using WslCare.Core.Files;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Files;

/// <summary>
/// Plan §15q E7.S2d, consultation C-1: a listing bounded by an entry cap, the caller's deadline and its cancellation — asked at
/// every entry — that answers a folder it cannot read as UNREADABLE, never as an empty folder; and the session listing that
/// reads through it, whose scan is then never complete over a folder it lost.
/// </summary>
public sealed class BoundedListingTests : IDisposable
{
    private readonly LinuxSandbox _sandbox = new("bounded-listing");

    private TempRoot Root => _sandbox.Root;

    public void Dispose() => _sandbox.Dispose();

    private static ListingBounds Bounds(int max, bool outOfTime = false) => new(max, () => outOfTime, CancellationToken.None);

    private string FiveFiles()
    {
        foreach (var name in new[] { "a", "b", "c", "d", "e" })
        {
            Root.File($"five/{name}.log", "x");
        }

        return Root.Under("five");
    }

    [Fact]
    [Critical]
    public void A_folder_that_cannot_be_read_is_unreadable_never_empty()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "a folder with no read permission is a Linux mode; Windows ACLs are another test");
        Assert.SkipWhen(RegularFiles.EffectiveUid() == 0, "root reads a folder whatever its mode");
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var folder = FiveFiles();
        File.SetUnixFileMode(folder, UnixFileMode.None);
        try
        {
            var files = _sandbox.Files;
            files.ListEntries(folder, Bounds(10)).Should().BeOfType<EntryListing.Unreadable>();
            files.ListEntries(folder).Should().BeEmpty("the unbounded listing keeps its old answer for its old callers");
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    [Additional]
    public void A_folder_under_an_untraversable_parent_is_unreadable_never_empty()
    {
        // Final code round finding 4: Directory.Exists answers false for a folder whose parent may not be traversed, and the
        // bounded listing then answered "an empty folder, complete" — a log root behind it read as zero starts.
        Assert.SkipUnless(OperatingSystem.IsLinux(), "a folder with no execute permission is a Linux mode");
        Assert.SkipWhen(RegularFiles.EffectiveUid() == 0, "root traverses a folder whatever its mode");
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        Root.File("parent/child/one.log", "x");
        var parent = Root.Under("parent");
        File.SetUnixFileMode(parent, UnixFileMode.UserRead);
        try
        {
            _sandbox.Files.ListEntries(Root.Under("parent/child"), Bounds(10)).Should().BeOfType<EntryListing.Unreadable>();
            _sandbox.Files.ListEntries(Root.Under("parent/absent"), Bounds(10)).Should().BeOfType<EntryListing.Unreadable>("behind an untraversable parent even absence cannot be told");
        }
        finally
        {
            File.SetUnixFileMode(parent, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
