using FluentAssertions;

using WslCare.Core.WslContainers;

namespace WslCare.Core.Tests.WslContainers;

/// <summary>Under which names a file of a volume is known through the links in it.</summary>
public sealed class VolumeLinksTests
{
    private static IReadOnlyCollection<string>? Names(string path, params (string Path, string Target)[] links) =>
        new VolumeLinks([.. links.Select(l => new WslcLink(l.Path, l.Target))], ["/data"]).NamesOf(path);

    [Theory]
    [Critical]
    [InlineData("hub/snapshots/r1/mine.bin", "../../blobs/abc", "hub/blobs/abc", "hub/snapshots/r1/mine.bin")]
    [InlineData("mine", "store/x", "store/x/deep/a.bin", "mine/deep/a.bin")]
    [InlineData("mine", "/data/store/x", "store/x/a.bin", "mine/a.bin")]
    [InlineData("mine", "/elsewhere/store/x", "store/x/a.bin", "mine/a.bin")]
    [InlineData("sub/mine", "../../data/store/x", "store/x/a.bin", "sub/mine/a.bin")]
    [InlineData("mine", "/data", "a.bin", "mine/a.bin")]
    [InlineData("mine", "dir/../store/x", "store/x/a.bin", "mine/a.bin")]
    public void A_link_gives_a_file_its_name(string link, string target, string file, string name) => Names(file, (link, target)).Should().Equal(file, name);

    [Fact]
    [Critical]
    public void A_link_to_a_link_and_one_through_a_linked_folder_count_too()
    {
        Names("blobs/abc", ("latest", "v1/model.bin"), ("v1/model.bin", "../blobs/abc")).Should().Equal("blobs/abc", "v1/model.bin", "latest");
        Names("blobs/abc", ("latest", "store/abc"), ("store", "blobs")).Should().Equal("blobs/abc", "store/abc", "latest");
    }

    [Theory]
    [Critical]
    [InlineData("mine", "dir/../x", "dir", "store/deep")]
    [InlineData("mine", "/data/dir/../x", "dir", "store/deep")]
    [InlineData("mine", "dir/sub/../../x", "dir", "store/deep/one")]
    public void Behind_a_folder_that_is_a_link_every_file_with_that_end_has_the_name(string link, string target, string folder, string real)
    {
        // For Linux ".." is the folder above the real one.
        Names("store/x", (link, target), (folder, real)).Should().Contain("mine");
        Names("store/other", (link, target), (folder, real)).Should().NotContain("mine");
        Names("store/a.bin", ("mine", "dir/.."), (folder, real)).Should().Contain("mine/a.bin");
    }

    [Fact]
    [Critical]
    public void A_link_to_its_own_folder_ends_and_too_many_names_are_not_looked_at()
    {
        Names("a/x.bin", ("a/self", ".")).Should().Contain("a/self/x.bin").And.HaveCountLessThan(10);

        Names("blobs/abc", [.. Enumerable.Range(0, 1_001).Select(n => ($"l{n}", "blobs/abc"))]).Should().BeNull();
        Names("other/abc", ("mine", "blobs/abc")).Should().Equal("other/abc");
    }
}
