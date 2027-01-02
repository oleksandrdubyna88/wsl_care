using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.WslContainers;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.WslContainers;

/// <summary>The answers of WSL containers in the forms measured on 2027-01-02 (wslc 3.0.5), with invented names. Anything else is unavailable.</summary>
public sealed class WslcAnswersTests
{
    private static T Read<T>(Reading<T> reading) => reading.Should().BeOfType<Reading<T>.Available>().Subject.Value;

    [Theory]
    [Additional]
    [InlineData("ID  Creator PID  Display Name\r\n1   4711         wslc-cli-me\r\n2   4712         wslc-cli-J. Doe\r\n")]
    [InlineData("I\0D\0  Creator PID  Display Name\r\n1   4711         wslc-cli-\0me\r\n2   4712         wslc-cli-J. Doe\r\n")]
    public void Sessions_are_read_with_their_carriage_returns_and_nuls(string text) => Read(WslcAnswers.Sessions(text)).Should().Equal("wslc-cli-me", "wslc-cli-J. Doe");

    [Fact]
    [Critical]
    public void A_running_container_has_no_end_and_its_start_is_its_last_change()
    {
        var id = WslcWorld.Id(1);
        var line = $$"""["{{id}}","/box","{{WslcWorld.ImageId(2)}}","2026-12-01T10:00:00.123456789Z",{"Status":"running","StartedAt":"2026-12-05T10:00:00Z","FinishedAt":"0001-01-01T00:00:00Z"},[{"Type":"volume","Name":"models","Destination":"/m","RW":false},{"Type":"bind","Source":"/x","Destination":"/y","RW":true}],null]""";

        var box = Read(WslcAnswers.Containers(line + "\n")).Single();

        box.Should().Match<WslcContainer>(c => c.Id == id && c.Name == "box" && !c.Stopped && c.LastChange == new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        box.Mounts.Should().Equal(new WslcMount("models", "/m", true));
    }

    [Theory]
    [Critical]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""["short","/box","sha256:x","2026-12-01T10:00:00Z",{"Status":"exited","StartedAt":"","FinishedAt":""},[],null]""")]
    public void One_line_of_another_form_makes_the_whole_list_of_containers_unavailable(string line) =>
        WslcAnswers.Containers(line + "\n").ReasonOrEmpty.Should().Contain("could not be read");

    [Fact]
    [Critical]
    public void A_list_of_files_that_was_cut_is_unavailable_and_a_strange_name_changes_nothing()
    {
        const string Two = "f|11|1|500000000|1798898032.1234567890|1790000000.0|1790000000.0|a|b\nc.bin\0l|a|name\0../b\nc\0d|o|v\nl\0f|12|2|7|0.0000000000|0.0|0.0|x\0";

        var (files, links, folders) = Read(WslcAnswers.Listing(Two));

        links.Should().Equal(new WslcLink("a|name", "../b\nc"));
        folders.Should().Equal("o|v\nl");
        files.Select(f => f.Path).Should().Equal("a|b\nc.bin", "x");
        files[0].Should().Match<WslcFile>(f => f.Inode == 11 && f.Links == 1 && f.Bytes == 500_000_000);
        WslcAnswers.Listing(Two[..^1]).IsAvailable.Should().BeFalse();
        WslcAnswers.Listing(string.Empty).IsAvailable.Should().BeTrue("an empty volume is an answer");
    }

    [Fact]
    [Critical]
    public void A_removal_that_was_cut_counts_only_the_files_it_printed_whole() =>
        WslcAnswers.Removed("11|500|a.bin\012|600|b.b").Should().Equal((new FileToRemove(11, "a.bin"), 500L));

    [Fact]
    [Additional]
    public void Free_space_and_disk_use_are_read_in_bytes_the_three_largest_volumes_first()
    {
        Read(WslcAnswers.Space("  1B-blocks         Used        Avail\n1081101176832 1013612281856 12498026496\n")).Should().Be(new WslcSpace(1081101176832, 1013612281856, 12498026496));
        var use = Read(WslcAnswers.Use("""{"Images":[{"UniqueSize":"1.5GB"},{"UniqueSize":"500MB"}],"Volumes":[{"Name":"a","Size":"1GB"},{"Name":"b","Size":"3GB"},{"Name":"c","Size":"0B"},{"Name":"d","Size":"2GB"}]}"""));

        use.ImageBytes.Should().Be(2_000_000_000);
        use.Largest.Select(v => v.Name).Should().Equal("b", "d", "a");
    }

    [Fact]
    [Critical]
    public void The_look_at_the_caller_counts_only_the_machine_of_the_own_session()
    {
        static WslcCaller Caller(string machines, string account = "me") => Read(WslcCaller.Parse($"wslc.program=True\r\nwslc.elevated=False\r\nwslc.account={account}\r\n{machines}end=1\r\n"));

        Caller("wslc.machine=vmmemwslc-cli-me\r\n").MachineRuns.Should().BeTrue();
        Caller("wslc.machine=vmmemwslc-cli-other\r\n").MachineRuns.Should().BeFalse();
        Caller("wslc.machine=vmmemwslc-cli-J. Doe\r\n", "J. Doe").MachineRuns.Should().BeFalse("how wslc writes such a name there is not known");
        WslcCaller.Parse("wslc.program=True\nwslc.elevated=False\nwslc.account=me\n").IsAvailable.Should().BeFalse("an answer without its end was cut");
    }
}
