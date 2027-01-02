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

    private async Task<IEnumerable<string>> Chosen() => (await Look(RunTrigger.Manual)).VolumeFiles!.Files.Select(f => f.Path);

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
    public async Task No_date_is_named_where_the_uses_of_images_leave_none()
    {
        State(s => s with { ForgottenUntil = WslcWorld.Ago(10) });
        _world.MountOptions = "rw,relatime - ext4 /dev/sdb rw\n31 30 8:17 / /var/lib/docker/overlay2 rw,noatime";

        (await Timer()).Skip.Should().Contain("there is no date").And.NotContain("if no container");
    }

    [Theory]
    [Critical]
    [InlineData(false)]
    [InlineData(true)]
    public async Task For_a_volume_that_is_named_as_writable_the_reason_is_the_time_before_and_the_date_holds(bool first)
    {
        State(s => s with { ForgottenUntil = WslcWorld.Ago(10) });
        _world.ContainersChanged = WslcWorld.Ago(0.5);
        if (first)
        {
            State(s => s with { FirstLooks = [] });
        }

        (await Timer(Writable)).Skip.Should().Contain($"what used it before {Date(10)} is not known").And.Contain($"from {Date(first ? -28 : -21)} on")
            .And.NotContain("wslContainers.writableVolumes").And.NotContain("there is no date").And.NotContain("if no container").And.NotContain("may have run");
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
    [InlineData("gitea/gitea.db")]
    [InlineData("app/deep/x.sqlite3")]
    public async Task The_timer_leaves_a_volume_whole_for_a_file_that_can_be_a_database_anywhere_and_names_it(string name)
    {
        _world.Files["models"].Add(WslcWorld.File(2, name, 1, mb: 0));

        (await Timer()).Should().Match<ActionPreview>(p => p.Count == 0 && p.Skip.Contains("recognised as a database, by " + name));
        (await Chosen()).Should().Equal("a.bin");
    }

    [Fact]
    [Critical]
    public async Task A_person_is_told_that_files_elsewhere_can_belong_to_a_small_database()
    {
        (await Person()).Warning.Should().BeEmpty();
        var key = (await Look(RunTrigger.Manual)).VolumeFiles!.Files.Single().Key;

        _world.Files["models"].Add(WslcWorld.File(2, "app/index.db", 1, mb: 0));

        var volume = await Person();
        volume.Reads.Should().Be("known");
        volume.Warning.Should().Contain("elsewhere in volume models can belong to").And.Contain("app/index.db");
        (await Look(RunTrigger.Manual)).VolumeFiles!.Files.Single().Key.Should().NotBe(key, "the yes was given without that warning");
    }

    [Theory]
    [Critical]
    [InlineData("overlay2/l/ABC", "overlay2/0a/diff/b.bin")]
    [InlineData("docker/overlay2/0a/link", "docker/image/b.bin")]
    [InlineData("io.containerd.metadata.v1.bolt/meta.db", "io.containerd.content.v1.content/blobs/b.bin")]
    [InlineData("network/files/local-kv.db", "vfs/dir/0a/b.bin")]
    [InlineData("docker/registry/v2/repositories/app/link", "docker/registry/v2/blobs/b.bin")]
    public async Task A_store_of_containers_stays_whole_for_everybody(string marker, string large)
    {
        _world.Files["models"].AddRange([WslcWorld.File(2, marker, 1, mb: 0), WslcWorld.File(3, large, 60)]);

        foreach (var trigger in new[] { RunTrigger.Timer, RunTrigger.Manual })
        {
            (await Look(trigger)).Should().Match<ActionPreview>(p => p.Count == 0 && p.Skip.Contains("left alone"));
        }
    }

    [Theory]
    [Critical]
    [InlineData("")]
    [InlineData("git/repositories/me/app.git/")]
    public async Task The_files_of_a_git_repository_are_never_removed(string folder)
    {
        _world.Files["models"].AddRange(
        [
            WslcWorld.File(2, folder + "HEAD", 1, mb: 0), WslcWorld.File(3, folder + "refs/heads/main", 1, mb: 0),
            WslcWorld.File(4, folder + "objects/pack/a.pack", 60), WslcWorld.File(5, folder + "lfs/objects/b", 60),
        ]);

        foreach (var trigger in new[] { RunTrigger.Timer, RunTrigger.Manual })
        {
            var preview = await Look(trigger);
            preview.VolumeFiles!.Files.Select(f => f.Path).Should().BeEquivalentTo(folder.Length == 0 ? Array.Empty<string>() : ["a.bin"]);
            preview.Basis.Should().Contain("in a git repository");
        }
    }

    [Fact]
    [Critical]
    public async Task A_folder_named_objects_alone_is_no_repository()
    {
        _world.Files["models"].AddRange([WslcWorld.File(2, "x/HEAD", 1, mb: 0), WslcWorld.File(3, "x/objects/b.bin", 60)]);

        (await Timer()).Count.Should().Be(2);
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
