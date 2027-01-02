using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.WslContainers;
using WslCare.Core.Records;
using WslCare.Core.WslContainers;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.WslContainers;

/// <summary>What A27 says about a volume: to a person before they choose, and why the timer leaves it; and what a database in it keeps.</summary>
public sealed class WslcVolumeWordsTests : IDisposable
{
    private const string Writable = """{ "wslContainers": { "volumes": ["models"], "writableVolumes": ["models"] } }""";

    private readonly LinuxSandbox _sandbox = new("wslc-words");
    private readonly WslcWorld _world = new();

    public WslcVolumeWordsTests()
    {
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
    }

    public void Dispose() => _sandbox.Dispose();

    private static string Date(double days) => WslcWorld.Ago(days).ToString("yyyy-MM-dd");

    private Task<ActionPreview> Look(RunTrigger trigger, string config = WslcWorld.Options)
    {
        var (action, context) = (new VolumeFileCleanup(), _world.Context(_sandbox, config, trigger, string.Empty));
        return action.PreviewAsync(context, _world.Commands(action, context), CancellationToken.None);
    }

    private Task<ActionPreview> Timer(string config = WslcWorld.Options) => Look(RunTrigger.Timer, config);

    private async Task<ListedVolume> Person(string config = WslcWorld.Options) => (await Look(RunTrigger.Manual, config)).VolumeFiles!.Volumes.Single();

    private void State(Func<WslcState, WslcState> change)
    {
        var store = new WslcStateStore(_sandbox.Paths, _sandbox.Files);
        store.Write(change(store.Read().State));
    }

    // ---- what is not known -------------------------------------------------------------------------------------------

    [Theory]
    [Critical]
    [InlineData(40, "unknown")]
    [InlineData(60, "known")]
    public async Task A_person_is_warned_of_a_file_that_the_timer_keeps_in_a_writable_volume(double readDays, string reads)
    {
        _world.Files["models"][0] = WslcWorld.File(1, "a.bin", readDays);
        _world.Image(1, readDays: 40);

        (await Timer(Writable)).Count.Should().Be(reads == "known" ? 1 : 0);

        var volume = await Person(Writable);
        volume.Reads.Should().Be(reads);
        (volume.Warning.Length > 0).Should().Be(reads == "unknown");
        if (reads == "unknown")
        {
            volume.Warning.Should().Contain("example/app-1:1").And.Contain("open");
        }
    }

    [Fact]
    [Critical]
    public async Task The_warning_names_a_newer_use_that_nobody_saw_beside_the_read_only_mount()
    {
        _world.Container(1, 20, mounts: [new WslcMount("models", "/m", true)]);
        _world.ContainersChanged = WslcWorld.Ago(0.5);

        var volume = await Person();

        volume.Reads.Should().Be("seenReadOnly");
        volume.Warning.Should().Contain("read-only on " + Date(20)).And.Contain("a container that nobody saw may have run after " + Date(1));
        (await Timer()).Skip.Should().Contain("read-only on " + Date(20)).And.Contain("may have run after " + Date(1));
    }

    [Fact]
    [Critical]
    public async Task The_timer_names_a_date_only_when_nothing_ran_unseen()
    {
        State(s => s with { ForgottenUntil = WslcWorld.Ago(10) });
        // 31 days after the time that was not watched; the first week of the volume is over.
        (await Timer()).Skip.Should().Contain("from " + Date(-21) + " on").And.Contain("if no container");

        State(s => s with { FirstLooks = [] });
        (await Timer()).Skip.Should().Contain("from " + Date(-28) + " on", "the first week begins only then");

        _world.ContainersChanged = WslcWorld.Ago(0.5);
        (await Timer()).Skip.Should().NotContain(" on, ").And.NotContain("from 20").And.Contain("no date");
    }

    [Fact]
    [Critical]
    public async Task The_timer_says_which_volumes_it_cleans_on_a_pc_where_containers_are_made()
    {
        _world.ContainersChanged = WslcWorld.Ago(0.5);

        (await Timer()).Skip.Should().Contain("where new containers are made").And.Contain("only volumes in wslContainers.writableVolumes");
    }

    // ---- databases ---------------------------------------------------------------------------------------------------

    [Theory]
    [Critical]
    [InlineData("pg/PG_VERSION")]
    [InlineData("x/app.db-wal")]
    [InlineData("shop/orders.ibd")]
    [InlineData("db/MANIFEST-000004")]
    [InlineData("index/segments_2")]
    [InlineData("library.db")]
    [InlineData("INDEX.SQLITE3")]
    public async Task One_file_of_a_database_server_or_one_at_the_top_keeps_the_whole_volume(string name)
    {
        _world.Files["models"].Add(WslcWorld.File(2, name, 1, mb: 0));

        foreach (var trigger in new[] { RunTrigger.Timer, RunTrigger.Manual })
        {
            (await Look(trigger)).Skip.Should().Contain("left alone").And.Contain("recognised as a database").And.Contain(name);
        }
    }

    [Theory]
    [Critical]
    [InlineData("app/cache/index.db")]
    [InlineData("app/cache/x.sqlite-journal")]
    [InlineData("app/cache/_0.si")]
    [InlineData("app/cache/_0_Lucene.tim")]
    public async Task A_file_that_can_be_a_small_database_keeps_its_folder_and_all_below_it(string name)
    {
        _world.Files["models"].AddRange([WslcWorld.File(2, name, 1, mb: 0), WslcWorld.File(3, "app/cache/b.bin", 60), WslcWorld.File(4, "app/cache/deep/c.bin", 60), WslcWorld.File(5, "app/cached.bin", 60)]);

        var preview = await Look(RunTrigger.Manual);

        preview.VolumeFiles!.Files.Select(f => f.Path).Should().BeEquivalentTo("a.bin", "app/cached.bin");
        preview.Basis.Should().Contain("all in app/cache stays").And.Contain(name);
    }

    [Theory]
    [Critical]
    [InlineData("app/index.db", "../blobs/x")]
    [InlineData("app/b.bin", "../blobs/x")]
    public async Task What_a_link_puts_beside_a_small_database_stays_too(string link, string target)
    {
        _world.Files["models"].AddRange([WslcWorld.File(2, "blobs/x", 60), WslcWorld.File(3, "blobs/y", 60), WslcWorld.File(4, "app/other.db", 1, mb: 0)]);
        _world.Links["models"].Add(new WslcLink(link, target));

        (await Look(RunTrigger.Manual)).VolumeFiles!.Files.Select(f => f.Path).Should().BeEquivalentTo("a.bin", "blobs/y");
    }

    [Theory]
    [Critical]
    [InlineData("Thumbs.db")]
    [InlineData("pictures/thumbs.db")]
    [InlineData("pictures/ehthumbs.db")]
    public async Task The_cache_of_a_viewer_is_no_database(string name)
    {
        _world.Files["models"].AddRange([WslcWorld.File(2, name, 1, mb: 0), WslcWorld.File(3, "pictures/b.bin", 60)]);

        (await Look(RunTrigger.Manual)).Count.Should().Be(2);
    }
}
