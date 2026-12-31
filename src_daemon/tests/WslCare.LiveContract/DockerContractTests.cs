using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Docker;

namespace WslCare.LiveContract;

/// <summary>
/// The real <c>docker</c> of this machine against the product's parsers (plan §15b #6). Each test runs the
/// product's own <see cref="DockerCommands"/> argv and asserts structural facts that hold on any healthy
/// Docker — and, where Docker reports a figure twice (a total in <c>system df</c>, the rows in
/// <c>system df -v</c>), that the product's arithmetic over the rows lands on Docker's own total.
/// </summary>
public sealed class DockerContractTests
{

    [Fact]
    [Critical]
    public async Task Volume_ls_dangling_names_the_volumes_df_v_shows_without_a_link()
    {
        var (volumes, dfv) = await Live.QuietAsync(DockerCommands.DanglingVolumes, DockerCommands.SystemDfVerbose, text => text);
        var dangling = DanglingVolumes.Parse(volumes);
        var inventory = Available(DockerInventory.Parse(dfv));

        dangling.Should().BeEquivalentTo(inventory.Volumes.Where(v => v.Links.ValueOr(1) == 0).Select(v => v.Name));
    }

    private static T Available<T>(Reading<T> reading)
    {
        reading.Should().BeOfType<Reading<T>.Available>("the product's parser reads the real answer ({0})", reading.ReasonOrEmpty);
        return ((Reading<T>.Available)reading).Value;
    }
}
