using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.WslContainers;
using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Health;
using WslCare.Core.Processes;
using WslCare.Core.Records;
using WslCare.Core.WslContainers;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.WslContainers;

/// <summary>Orders of events after which a file, an image or a first week would look older than it is. Each of them once removed something.</summary>
public sealed class WslcUnseenUseTests : IDisposable
{
    private const string Writable = """{ "wslContainers": { "volumes": ["models"], "writableVolumes": ["models"] } }""";

    private readonly LinuxSandbox _sandbox = new("wslc-unseen");
    private readonly WslcWorld _world = new();

    public void Dispose() => _sandbox.Dispose();

    private Task<ActionPreview> Look(ICleanupAction action, double later = 0, string config = WslcWorld.Options, RunTrigger trigger = RunTrigger.Timer)
    {
        _world.ClockGap = TimeSpan.FromDays(later);
        var context = _world.Context(_sandbox, config, trigger, trigger == RunTrigger.Timer ? $"run-{later}" : string.Empty, WslcWorld.Now.AddDays(later));
        return action.PreviewAsync(context, _world.Commands(action, context), CancellationToken.None);
    }

    private Task<ActionPreview> Files(double later = 0, string config = WslcWorld.Options) => Look(new VolumeFileCleanup(), later, config);

    private async Task<(ActionPreview Preview, ActionRun Run)> Clean(ICleanupAction action, string config = WslcWorld.Options)
    {
        var context = _world.Context(_sandbox, config);
        var commands = _world.Commands(action, context);
        var preview = await action.PreviewAsync(context, commands, CancellationToken.None);
        return (preview, await action.RunAsync(context, preview, commands, CancellationToken.None));
    }

    /// <summary>A volume whose week is over, with one file that was read 60 days ago.</summary>
    private void OldFile(double readDays = 60)
    {
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", readDays));
    }

    private static WslcMount Mounted(bool readOnly) => new("models", "/m", readOnly);

    // ---- a use that nobody saw ---------------------------------------------------------------------------------------

    [Fact]
    [Critical]
    public async Task An_unseen_use_stays_known_when_a_seen_container_of_the_image_takes_its_date_away()
    {
        OldFile();
        _world.Image(1, readDays: 4);
        (await Files()).Count.Should().Be(0);

        _world.Layers["layer1"] = new LayerUse(WslcWorld.Now.AddDays(2), WslcWorld.Ago(400));
        _world.Container(1, -2, image: 1);
        _world.Containers[0] = _world.Containers[0] with { Created = WslcWorld.Now.AddDays(2) };
        var later = await Files(3);

        later.Count.Should().Be(0);
        later.Skip.Should().Contain("example/app-1:1").And.Contain("nobody saw");
    }

    [Fact]
    [Critical]
    public async Task An_unseen_use_stays_known_when_its_image_is_removed()
    {
        OldFile();
        _world.Image(1, readDays: 4);
        (await Files()).Count.Should().Be(0);

        _world.Images.Clear();
        _world.Layers.Clear();

        (await Files(1)).Count.Should().Be(0);
        (await Files(30)).Count.Should().Be(0, "the container can have lasted until the look that noticed it");
    }

    [Fact]
    [Critical]
    public async Task The_cleanup_of_images_does_not_make_the_one_of_files_forget_a_use_in_the_same_run()
    {
        const string Short = """{ "dryRun": false, "wslContainers": { "volumes": ["models"], "unusedDays": 7, "unreadDays": 30 } }""";
        WslcWorld.WeekOver(_sandbox, "A26", "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        _world.Image(1, readDays: 20);
        _world.Noticed(_sandbox);

        (await Clean(new WslcImageRemoval(), Short)).Run.Count.Should().Be(1);
        _world.Images.Should().BeEmpty();

        (await Files(config: Short)).Count.Should().Be(0);
    }

    [Fact]
    [Critical]
    public async Task A_date_that_was_not_there_at_the_last_look_counts_from_this_look_on_however_old_it_is()
    {
        OldFile();
        _world.Image(1, readDays: 45);

        (await Files()).Count.Should().Be(0, "the container that was made then can have read the files until now");
        (await Files(30)).Count.Should().Be(0);
        (await Files(32)).Count.Should().Be(1);
    }

    [Fact]
    [Critical]
    public async Task A_container_that_went_with_its_image_between_two_looks_is_told_by_the_folder_of_the_containers()
    {
        OldFile();
        (await Files()).Count.Should().Be(1, "nothing changed there since the last look");
        _world.ContainersChanged = WslcWorld.Now.AddDays(2);

        var later = await Files(3);

        later.Count.Should().Be(0);
        later.Skip.Should().Contain("a container that nobody saw may have run after " + WslcWorld.Now.ToString("yyyy-MM-dd"));
    }

    [Fact]
    [Critical]
    public async Task A_seen_container_that_came_or_went_does_not_hide_an_unseen_one_before_it_unless_the_events_tell_of_all()
    {
        OldFile();
        _world.Container(1, 40);
        await Files();

        // One came and went on day 1 with its image; on day 2 the known container is removed, and the folder keeps only that date.
        _world.Containers.Clear();
        _world.ContainersChanged = WslcWorld.Now.AddDays(2);
        _world.Events.Add(new WslcEventContainer(WslcWorld.Id(1), "example/app-1:1", WslcWorld.Ago(41), WslcWorld.Now.AddDays(2), []));
        (await Files(3)).Count.Should().Be(1, "the events reach back before the last look and tell of no other");

        _world.Events.Clear();
        _world.Container(2, -4);
        _world.ContainersChanged = _world.Containers[0].Created;
        (await Files(5)).Count.Should().Be(0, "without them nobody knows what came before the new one");
    }

    [Fact]
    [Critical]
    public async Task A_container_whose_mounts_no_event_tells_any_more_counts_as_unseen()
    {
        OldFile();
        _world.Events.Add(new WslcEventContainer(WslcWorld.Id(7), "example/app-1:1", null, WslcWorld.Ago(0.5), []));
        _world.ContainersChanged = WslcWorld.Ago(0.5);

        (await Files()).Count.Should().Be(0);
    }

    [Fact]
    [Critical]
    public async Task The_removal_of_an_old_container_is_no_use_of_its_image_and_its_volume()
    {
        WslcWorld.WeekOver(_sandbox, "A25", "A26", "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        _world.Image(1, 91, writtenDays: 91);
        _world.Container(1, 90, image: 1, mounts: [Mounted(true)]);

        (await Clean(new WslcContainerRemoval())).Run.Count.Should().Be(1);
        _world.Events.Add(new WslcEventContainer(WslcWorld.Id(1), "example/app-1:1", null, WslcWorld.Now, []));

        (await Look(new WslcImageRemoval())).Count.Should().Be(1);
        (await Files()).Count.Should().Be(1);
    }

    [Fact]
    [Critical]
    public async Task What_a_person_was_shown_before_the_containers_went_still_fits_after_it_and_after_the_images_went()
    {
        WslcWorld.WeekOver(_sandbox, "A25", "A26", "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60), WslcWorld.File(2, "b.bin", 70));
        _world.Image(1, 91, writtenDays: 91);
        _world.Image(2, 60);
        _world.Image(3, 50);
        _world.Container(1, 90, image: 1, mounts: [Mounted(true)]);
        _world.Container(2, 80, image: 1, mounts: [Mounted(false)]);
        var images = (await Look(new WslcImageRemoval(), trigger: RunTrigger.Manual)).Targets.Select(t => t.Key).ToList();
        var files = (await Look(new VolumeFileCleanup(), trigger: RunTrigger.Manual)).Targets.Select(t => t.Key).ToList();

        (await Clean(new WslcContainerRemoval())).Run.Count.Should().Be(2);
        _world.Events.AddRange(Enumerable.Range(1, 2).Select(n => new WslcEventContainer(WslcWorld.Id(n), "example/app-1:1", null, WslcWorld.Now, [])));
        var removed = await Chosen(new WslcImageRemoval(), images);
        var gone = await Chosen(new VolumeFileCleanup(), files);

        (images.Count, files.Count).Should().Be((2, 2));
        (removed.Count, gone.Count).Should().Be((2, 2), "our own removals are no use of what was shown");
    }

    /// <summary>A run of a person with the keys that an earlier look showed.</summary>
    private async Task<ActionRun> Chosen(ICleanupAction action, IEnumerable<string> keys)
    {
        var context = _world.Context(_sandbox, trigger: RunTrigger.Manual) with { ShownVolumes = ShownList.Of(keys) };
        var commands = _world.Commands(action, context);
        return await action.RunAsync(context, await action.PreviewAsync(context, commands, CancellationToken.None), commands, CancellationToken.None);
    }

    [Fact]
    [Critical]
    public async Task A_container_that_came_or_went_between_the_look_and_the_removal_of_another_one_stays_a_use()
    {
        WslcWorld.WeekOver(_sandbox, "A25", "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        _world.Container(1, 90);
        var (action, context) = (new WslcContainerRemoval(), _world.Context(_sandbox));
        var commands = _world.Commands(action, context);
        var preview = await action.PreviewAsync(context, commands, CancellationToken.None);
        _world.ContainersChanged = WslcWorld.Now.AddMinutes(-1);

        (await action.RunAsync(context, preview, commands, CancellationToken.None)).Count.Should().Be(1);

        // The machine stopped, and its events went with it.
        _world.Events.Clear();
        (await Files()).Count.Should().Be(0);
    }

    // ---- what was never watched --------------------------------------------------------------------------------------

    [Fact]
    [Critical]
    public async Task Without_notes_from_before_nothing_is_called_unused_until_the_days_are_over()
    {
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        _world.Image(1, 60, writtenDays: 60);

        var files = await Files(config: Writable);
        var images = await Look(new WslcImageRemoval());

        files.Skip.Should().Contain("was not watched").And.Contain(WslcWorld.Now.AddDays(38).ToString("yyyy-MM-dd"), "the age, and then the first week");
        images.Skip.Should().Contain("1 not watched for long enough");
        WslcWorld.State(_sandbox).ForgottenUntil.Should().Be(WslcWorld.Now);
        (await Files(30, Writable)).Count.Should().Be(0);
        (await Files(32, Writable)).Count.Should().Be(1);
    }

    [Fact]
    [Critical]
    public async Task A_person_may_choose_files_on_the_first_day_and_the_yes_holds_until_the_run()
    {
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        var shown = await Look(new VolumeFileCleanup(), trigger: RunTrigger.Manual);
        shown.VolumeFiles!.Volumes.Single().Warning.Should().Contain("was not watched");

        _world.ClockGap = TimeSpan.FromMinutes(20);
        var context = _world.Context(_sandbox, trigger: RunTrigger.Manual, now: WslcWorld.Now.AddMinutes(20)) with { ShownVolumes = ShownList.Of(shown.Targets.Select(t => t.Key)) };

        (await new VolumeFileCleanup().PreviewAsync(context, _world.Commands(new VolumeFileCleanup(), context), CancellationToken.None)).Count.Should().Be(1);
    }

    [Fact]
    [Critical]
    public async Task The_start_of_the_machine_written_into_a_damaged_file_does_not_make_it_a_clean_one()
    {
        _sandbox.Write("/var/lib/wsl-care/" + WslcStateStore.FileName, "{ broken");
        _world.MachineRuns = false;
        _world.Broken["wslc-clock"] = RecordingCommandRunner.Exited(1);

        await Look(new WslcContainerRemoval());

        WslcWorld.State(_sandbox).Should().Match<WslcState>(s => s.Wake != null && s.ForgottenUntil == WslcWorld.Now);
    }

    [Fact]
    [Critical]
    public void A_file_of_notes_that_is_not_there_is_no_proof_that_nothing_was_seen() =>
        new WslcStateStore(_sandbox.Paths, _sandbox.Files).Read().Known(WslcWorld.Now).ForgottenUntil.Should().Be(WslcWorld.Now);

    [Fact]
    [Critical]
    public void More_unseen_uses_than_the_notes_hold_are_forgotten_openly()
    {
        var many = Enumerable.Range(1, WslcMemory.MaxEntries + 1).Select(n => new WslcUnseenUse($"layer{n}", "x", WslcWorld.Ago(n), WslcWorld.Ago(n / 100.0), WslcWorld.Ago(n))).ToList();

        var state = (WslcWorld.Watched with { Unseen = many }).Observe(new WslcSight([], [], [], _world.Layers, _world.ContainersChanged), WslcWorld.Now, TimeSpan.FromDays(31));

        state.Unseen.Should().HaveCount(WslcMemory.MaxEntries);
        state.ForgottenUntil.Should().Be(many[^1].Until);
    }

    [Fact]
    [Critical]
    public void Where_the_layers_leave_no_dates_an_unseen_use_cannot_be_ruled_out()
    {
        var mounts = MountTable.Parse("30 22 8:16 / /var/lib/docker rw,relatime - ext4 /dev/sdb rw\n31 30 8:17 / /var/lib/docker/overlay2 rw,noatime - ext4 /dev/sdc rw\n");
        var look = new WslcLook(WslcWorld.Now, WslcWorld.Session, [], [], _world.Layers, _world.Space, mounts, WslcWorld.Watched);

        WslcRules.Reads("models", look, 30, writable: false).Known.Should().Be(ReadsKnown.No);
        WslcRules.Reads("models", look with { Mounts = [mounts[0]] }, 30, writable: false).Known.Should().Be(ReadsKnown.Yes);
    }

    [Fact]
    [Critical]
    public async Task The_notes_of_another_disk_count_for_nothing_but_the_last_start()
    {
        OldFile();
        _world.Engine = "another";

        (await Files(config: Writable)).Count.Should().Be(0);

        WslcWorld.State(_sandbox).Should().Match<WslcState>(s => s.Engine == "another" && s.ForgottenUntil == WslcWorld.Now && s.FirstLooks.Count == 0);
    }

    [Fact]
    [Critical]
    public async Task Images_are_kept_where_reads_leave_no_date()
    {
        WslcWorld.WeekOver(_sandbox, "A26");
        _world.Image(1, 60);
        _world.Noticed(_sandbox);
        (await Look(new WslcImageRemoval())).Count.Should().Be(1);

        _world.MountOptions = "rw,noatime";

        (await Look(new WslcImageRemoval())).Skip.Should().Contain("the dates of reads are not recorded there");
    }

    // ---- a file that is held open ------------------------------------------------------------------------------------

    [Theory]
    [Critical]
    [InlineData(40, 0, "mapped right after the start")]
    [InlineData(40.9, 0, "relatime kept the date of a read within the day before")]
    [InlineData(42, 1, "the container did not read it at all")]
    public async Task A_file_that_a_service_read_after_its_start_is_used_until_the_service_ends(double readDays, int goes, string why)
    {
        OldFile(readDays);
        _world.Container(1, 0.04, mounts: [Mounted(false)]);
        _world.Containers[0] = _world.Containers[0] with { Created = WslcWorld.Ago(40), Started = WslcWorld.Ago(40) };

        foreach (var trigger in new[] { RunTrigger.Timer, RunTrigger.Manual })
        {
            var preview = await Look(new VolumeFileCleanup(), trigger: trigger);

            preview.Count.Should().Be(goes, why);
            preview.Basis.Contains("was open in a container").Should().Be(goes == 0);
        }
    }

    [Fact]
    [Critical]
    public async Task A_file_that_was_read_before_the_last_start_was_held_only_until_that_start()
    {
        OldFile(readDays: 80);
        _world.Container(1, 0.04, mounts: [Mounted(false)]);
        _world.Containers[0] = _world.Containers[0] with { Created = WslcWorld.Ago(100), Started = WslcWorld.Ago(50) };
        (await Files()).Count.Should().Be(1);

        _world.Containers[0] = _world.Containers[0] with { Started = WslcWorld.Ago(20) };
        (await Files()).Count.Should().Be(1, "the earlier start is known: what ran at the read had ended by it");

        WslcWorld.WeekOver(_sandbox, "A27:models");
        (await Files()).Count.Should().Be(0, "the earlier start is not known");
    }

    [Fact]
    [Critical]
    public async Task A_container_that_the_last_look_saw_at_work_did_not_end_before_that_look()
    {
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        _world.Container(1, 50, "running", mounts: [Mounted(true)]);
        await Files();

        // The machine stopped hard, and Docker gives the container its old date.
        _world.Containers[0] = _world.Containers[0] with { State = "exited" };

        (await Files(20)).Skip.Should().Contain("opened it read-only");
        (await Files(50)).Count.Should().Be(0, "it can have lasted until the look of day 20");
        (await Files(52)).Count.Should().Be(1);
    }

    // ---- a use between the look and the removal ----------------------------------------------------------------------

    [Theory]
    [Critical]
    [InlineData(true, "used the volume since the look")]
    [InlineData(false, "made or removed since the look")]
    public async Task A_short_read_only_run_after_the_look_keeps_the_files(bool there, string words)
    {
        OldFile();
        _world.Container(1, 90, mounts: [Mounted(true)]);
        var (action, context) = (new VolumeFileCleanup(), _world.Context(_sandbox));
        var commands = _world.Commands(action, context);
        var preview = await action.PreviewAsync(context, commands, CancellationToken.None);
        if (there)
        {
            _world.Containers[0] = _world.Containers[0] with { LastChange = WslcWorld.Now.AddMinutes(1), Started = WslcWorld.Now.AddMinutes(1) };
        }
        else
        {
            _world.ContainersChanged = WslcWorld.Now.AddMinutes(1);
        }

        var run = await action.RunAsync(context, preview, commands, CancellationToken.None);

        _world.Files["models"].Should().HaveCount(1);
        run.NotRemoved.Single().Note.Should().Contain(words);
    }

    [Theory]
    [Critical]
    [InlineData("/var/lib/docker/volumes/models/_data", "models")]
    [InlineData("/var/lib/docker/volumes/models/_data/sub", "models")]
    [InlineData("/var/lib/docker/volumes", "*")]
    [InlineData("/var/lib", "*")]
    [InlineData("/", "*")]
    [InlineData("/mnt/c/work", null)]
    [InlineData("/var/lib/docker/volumes-old/models", null)]
    public void A_folder_of_a_volume_that_is_mounted_by_its_path_is_a_mount_of_the_volume(string source, string? volume) =>
        WslcPlaces.VolumeBehind(source).Should().Be(volume);

    [Fact]
    [Critical]
    public async Task A_container_that_has_the_folder_of_all_volumes_counts_for_each()
    {
        OldFile();
        _world.Container(1, 2, mounts: [new WslcMount(WslcMount.Every, string.Empty, true)]);

        (await Files()).Skip.Should().Contain("opened it read-only");
    }

    [Fact]
    [Critical]
    public async Task A_container_that_nobody_saw_may_have_held_a_file_of_a_writable_volume()
    {
        OldFile(readDays: 40);
        _world.Image(1, readDays: 40);
        (await Files(config: Writable)).Skip.Should().Contain("may have been");

        _world.Files["models"][0] = WslcWorld.File(1, "a.bin", 60);
        (await Files(config: Writable)).Count.Should().Be(1, "it was not read after that container began");
    }

    // ---- links and databases -----------------------------------------------------------------------------------------

    [Theory]
    [Critical]
    [InlineData("mine", true)]
    [InlineData("hub/snapshots/*/mine-7b.bin", true)]
    [InlineData("other", false)]
    public async Task A_pattern_keeps_the_file_behind_a_link_whose_name_it_matches(string pattern, bool keeps)
    {
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", WslcWorld.File(1, "hub/blobs/0a1b", 60));
        _world.Links["models"].Add(new WslcLink("hub/snapshots/r1/mine-7b.bin", "../../blobs/0a1b"));
        _world.Links["models"].Add(new WslcLink("mine", "hub/snapshots/r1"));

        var preview = await Files(config: $$"""{ "wslContainers": { "volumes": ["models"], "keepFiles": ["{{pattern}}"] } }""");

        preview.Count.Should().Be(keeps ? 0 : 1);
        preview.What.Should().Contain("a link to it").And.Contain("is not covered");
    }

    [Fact]
    [Critical]
    public async Task A_file_that_a_link_puts_into_the_folder_of_an_agent_stays()
    {
        OldFile();
        _world.Links["models"].Add(new WslcLink(".claude", "."));

        (await Files()).Skip.Should().Contain("AI agent");
    }

    [Fact]
    [Critical]
    public async Task A_link_with_the_name_of_a_database_is_enough()
    {
        OldFile();
        _world.Links["models"].Add(new WslcLink("current/PG_VERSION", "../blobs/0a1b"));

        (await Files()).Skip.Should().Contain("recognised as a database");
    }

    // ---- the first week ----------------------------------------------------------------------------------------------

    [Fact]
    [Critical]
    public async Task The_week_of_a_volume_begins_when_its_files_are_first_shown()
    {
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        WslcWorld.WeekOver(_sandbox);
        _world.Container(1, 0, "running", mounts: [Mounted(false)]);
        await Files();
        WslcWorld.State(_sandbox).FirstLooks.Should().BeEmpty();

        _world.Containers.Clear();

        (await Files(8)).OwnDryWeek.Should().Contain("first week");
        _world.Container(1, -9, "running", mounts: [Mounted(false)]);
        await Files(9);
        WslcWorld.State(_sandbox).FirstLooks.Should().ContainSingle("a week that began goes on while a container uses the volume");
    }

    [Fact]
    [Critical]
    public async Task The_week_of_containers_begins_when_there_is_one_to_show()
    {
        _world.Container(1, 20);
        await Look(new WslcContainerRemoval());

        (await Look(new WslcContainerRemoval(), 12)).Should().Match<ActionPreview>(p => p.Count == 1 && p.OwnDryWeek.Length > 0);
    }

    [Fact]
    [Critical]
    public async Task A_volume_in_its_first_week_is_shown_with_its_files_beside_one_that_is_cleaned()
    {
        const string Two = """{ "wslContainers": { "volumes": ["models", "cache"] } }""";
        OldFile();
        _world.Volume("cache", WslcWorld.File(1, "b.bin", 60, mb: 2_500), WslcWorld.File(2, "c.bin", 60));

        (await Files(config: Two)).Should().Match<ActionPreview>(p => p.Count == 1 && p.Basis.Contains("2 file(s), 3.0 GB: b.bin (2.5 GB), c.bin (500 MB)"));
    }

    [Fact]
    [Critical]
    public async Task After_a_long_pause_of_the_timer_the_first_week_begins_again()
    {
        _world.Container(1, 90);
        await Look(new WslcContainerRemoval());

        (await Look(new WslcContainerRemoval(), 120)).OwnDryWeek.Should().NotBeEmpty();
        (await Look(new WslcContainerRemoval(), 128)).OwnDryWeek.Should().BeEmpty();
    }

    [Fact]
    [Critical]
    public async Task A_week_goes_on_while_the_timer_asks_at_a_machine_that_is_off()
    {
        const string NoStart = """{ "wslContainers": { "startMachine": false } }""";
        _world.Container(1, 90);
        await Look(new WslcContainerRemoval(), config: NoStart);
        _world.MachineRuns = false;
        await Look(new WslcContainerRemoval(), 10, NoStart);
        await Look(new WslcContainerRemoval(), 20, NoStart);
        _world.MachineRuns = true;

        (await Look(new WslcContainerRemoval(), 30, NoStart)).OwnDryWeek.Should().BeEmpty();
    }

    [Theory]
    [Critical]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task A_full_run_ends_the_first_week_of_a_cleanup_that_is_switched_off(bool on, int weeks)
    {
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _sandbox.Write("/home/me/.config/wsl-care/config.json", $$"""{ "auto": { "A27": {{(on ? "true" : "false")}} } }""");

        await WslcInside.ReadAsync(
            _world.Runner, _sandbox.Paths, _sandbox.Files, new FixedTimeProvider(WslcWorld.Now), Reading.Of(new WslcMachines(0, 0)), true, ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config, CancellationToken.None);

        WslcWorld.State(_sandbox).FirstLooks.Should().HaveCount(weeks);
    }

    // ---- the yes of a person, and a removal in doubt -----------------------------------------------------------------

    [Fact]
    [Critical]
    public void What_a_yes_is_bound_to_holds_the_unseen_uses_beside_a_read_only_mount()
    {
        _world.Container(1, 3, mounts: [Mounted(true)]);
        var before = Mark();
        _world.Image(2, readDays: 4);

        Mark().Should().NotBe(before);

        string Mark() => WslcRules.Reads("models", new WslcLook(WslcWorld.Now, WslcWorld.Session, _world.Containers, _world.Images, _world.Layers, _world.Space, [],
            WslcWorld.Watched.Observe(new WslcSight(_world.Containers, [], _world.Images, _world.Layers, _world.ContainersChanged), WslcWorld.Now, TimeSpan.FromDays(31))), 30, false).Mark;
    }

    [Fact]
    [Critical]
    public async Task After_a_removal_of_files_that_ended_with_an_error_no_more_is_tried()
    {
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", [.. Enumerable.Range(1, 250).Select(n => WslcWorld.File(n, $"f{n:000}.bin", 60))]);
        _world.Broken["wslc-volume-file-remove"] = RecordingCommandRunner.Exited(1, "1|500000000|f001.bin\0", "the pipe is broken");

        var (_, run) = await Clean(new VolumeFileCleanup());

        _world.Asked.Count(n => n == "wslc-volume-file-remove").Should().Be(1);
        run.Should().Match<ActionRun>(r => r.Count == 1 && r.Failure.Contains("the pipe is broken"));
        run.NotRemoved[0].Note.Should().Contain("not known whether it went");
        run.NotRemoved[^1].Note.Should().Contain("not attempted");
    }
}
