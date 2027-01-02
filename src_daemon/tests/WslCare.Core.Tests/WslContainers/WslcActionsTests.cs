using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Actions.WslContainers;
using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Records;
using WslCare.Core.WslContainers;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.WslContainers;

/// <summary>A25, A26 and A27 against a PC that is held in memory (<see cref="WslcWorld"/>), under the product's own command policy.</summary>
public sealed class WslcActionsTests : IDisposable
{
    private readonly LinuxSandbox _sandbox = new("wslc-actions");
    private readonly WslcWorld _world = new();

    public void Dispose() => _sandbox.Dispose();

    private async Task<ActionPreview> Look(ICleanupAction action, ActionContext context) => await action.PreviewAsync(context, _world.Commands(action, context), CancellationToken.None);

    private async Task<(ActionPreview Preview, ActionRun Run)> Clean(ICleanupAction action, ActionContext context, Action? between = null)
    {
        var commands = _world.Commands(action, context);
        var preview = await action.PreviewAsync(context, commands, CancellationToken.None);
        between?.Invoke();
        return (preview, await action.RunAsync(context, preview, commands, CancellationToken.None));
    }

    private ActionContext Person(ShownList shown, string config = WslcWorld.Options) => _world.Context(_sandbox, config, RunTrigger.Manual) with { ShownVolumes = shown };

    // ---- the way in --------------------------------------------------------------------------------------------------

    [Fact]
    [Critical]
    public async Task The_timer_asks_nothing_of_a_machine_that_was_started_this_week_and_starts_it_again_after_it()
    {
        _world.MachineRuns = false;
        var action = new WslcContainerRemoval();

        (await Look(action, _world.Context(_sandbox))).Skip.Should().NotContain("does not run", "the first start of a week is allowed");
        WslcWorld.State(_sandbox).Wake.Should().Be(new WslcWake(WslcWorld.Now, "run-1"));
        (await Look(new WslcImageRemoval(), _world.Context(_sandbox))).Skip.Should().NotContain("does not run", "the three actions of one run share one start");
        var asked = _world.Runner.Requests.Count;

        var next = await Look(action, _world.Context(_sandbox, runId: "run-2", now: WslcWorld.Now.AddDays(6)));

        next.Skip.Should().Contain("does not run").And.Contain("wslContainers.everyDays");
        _world.Asked.Skip(asked).Should().Equal([WslcHostCommands.Name], "a question to wslc would start the machine");

        // The next run of the day comes some minutes earlier than a week after the last.
        (await Look(action, _world.Context(_sandbox, runId: "run-3", now: WslcWorld.Now.AddDays(7).AddMinutes(-20)))).Skip.Should().NotContain("does not run");
    }

    [Fact]
    [Critical]
    public async Task With_the_start_switched_off_the_timer_never_starts_the_machine_but_looks_at_one_that_runs()
    {
        const string Off = """{ "wslContainers": { "startMachine": false } }""";
        _world.MachineRuns = false;

        (await Look(new WslcContainerRemoval(), _world.Context(_sandbox, Off))).Skip.Should().Contain("wslContainers.startMachine");
        _world.Asked.Should().Equal(WslcHostCommands.Name);

        _world.MachineRuns = true;
        (await Look(new WslcContainerRemoval(), _world.Context(_sandbox, Off))).Skip.Should().Contain("nothing to remove");
    }

    [Fact]
    [Critical]
    public async Task Another_session_an_elevated_caller_and_a_different_clock_remove_nothing()
    {
        WslcWorld.WeekOver(_sandbox, "A25");
        _world.Container(1, 90);
        _world.Elevated = true;
        (await Look(new WslcContainerRemoval(), _world.Context(_sandbox))).Reason.Should().Contain("elevated");

        _world.Elevated = false;
        _world.ClockGap = TimeSpan.FromMinutes(-6);
        (await Look(new WslcContainerRemoval(), _world.Context(_sandbox))).Reason.Should().Contain("clock");

        _world.ClockGap = TimeSpan.Zero;
        _world.Sessions.Clear();
        _world.Broken["wslc-open-default"] = RecordingCommandRunner.Exited(0);
        (await Look(new WslcContainerRemoval(), _world.Context(_sandbox))).Reason.Should().Contain("not found");
        _world.Asked.Should().NotContain("wslc-container-remove");
    }

    [Fact]
    [Additional]
    public async Task Without_wsl_containers_there_is_nothing_to_do_and_wslc_is_not_started()
    {
        _world.Installed = false;

        (await Look(new WslcContainerRemoval(), _world.Context(_sandbox))).Skip.Should().Contain("not installed");

        _world.Asked.Should().Equal(WslcHostCommands.Name);
    }

    [Theory]
    [Critical]
    [InlineData("wslc-container-inspect")]
    [InlineData("wslc-events")]
    [InlineData("wslc-layer-uses")]
    public async Task One_answer_that_cannot_be_read_removes_nothing_and_no_more_is_asked(string broken)
    {
        WslcWorld.WeekOver(_sandbox, "A25");
        _world.Container(1, 90);
        _world.Broken[broken] = RecordingCommandRunner.Exited(0, "{ cut");

        (await Look(new WslcContainerRemoval(), _world.Context(_sandbox))).Reason.Should().NotBeNullOrEmpty();

        _world.Asked[^1].Should().Be(broken);
    }

    [Fact]
    [Critical]
    public async Task A_state_that_cannot_be_written_removes_nothing()
    {
        _world.Container(1, 90);
        _sandbox.Write("/var/lib/wsl-care/x", string.Empty);
        Directory.CreateDirectory(Path.Combine(_sandbox.Paths.StateDirectory, WslcStateStore.FileName));

        (await Look(new WslcContainerRemoval(), _world.Context(_sandbox))).Reason.Should().Contain("could not be written down");
    }

    // ---- the first week ----------------------------------------------------------------------------------------------

    [Fact]
    [Critical]
    public async Task For_a_week_after_its_first_look_the_timer_only_records_what_it_would_remove()
    {
        _world.Container(1, 90);

        var first = await Look(new WslcContainerRemoval(), _world.Context(_sandbox));
        var late = await Look(new WslcContainerRemoval(), _world.Context(_sandbox, runId: "run-2", now: WslcWorld.Now.AddMinutes(1)));
        WslcWorld.WeekOver(_sandbox, "A25");
        var after = await Look(new WslcContainerRemoval(), _world.Context(_sandbox, runId: "run-3"));

        first.Count.Should().Be(1);
        first.OwnDryWeek.Should().Contain("first week");
        late.OwnDryWeek.Should().Be(first.OwnDryWeek, "the week starts with the first look, not with each");
        after.OwnDryWeek.Should().BeEmpty();
    }

    [Fact]
    [Critical]
    public async Task The_engine_removes_nothing_in_the_first_week_and_removes_after_it()
    {
        _sandbox.Load(0.1, 0.1, 0.1, cpus: 4);
        _world.Container(1, 90);
        _sandbox.Write("/home/me/.config/wsl-care/config.json", """{ "dryRun": false, "auto": { "A25": true } }""");
        // The week of the whole product is over long ago: only the action's own one is asked here.
        await RunOfTimer(TimeSpan.Zero, "A10");
        await RunOfTimer(TimeSpan.FromDays(8), "A25");

        _world.Containers.Should().HaveCount(1, "the first week of A25 only records");

        (await RunOfTimer(TimeSpan.FromDays(15), "A25")).Status.Should().Be("ran");
        _world.Containers.Should().BeEmpty();

        async Task<ActionOutcome> RunOfTimer(TimeSpan later, string id)
        {
            _world.ClockGap = later;
            var clock = new FixedTimeProvider(WslcWorld.Now + later);
            var engine = new ActionEngine(new EngineContext(_sandbox.Paths, _sandbox.Files, _world.Runner, clock, new LinuxProbe(_sandbox.Files, _sandbox.Paths, clock),
                ConfigLoader.Load(_sandbox.Paths, _sandbox.Files), new FakeProcessTable().Alive(4242, clock.GetUtcNow()), 4242, ActionRegistry.Product));
            var result = await engine.ExecuteAsync(new ActRequest([ActionId.Find(id)!], RunTrigger.Timer, Execute: true), CancellationToken.None);
            return result.Should().BeOfType<ActResult.Done>().Subject.Detail.Actions.Single();
        }
    }

    // ---- A25 ---------------------------------------------------------------------------------------------------------

    [Fact]
    [Critical]
    public async Task A25_removes_an_old_stopped_container_by_its_id_and_leaves_every_other()
    {
        WslcWorld.WeekOver(_sandbox, "A25");
        _world.Container(1, 90, mounts: [new WslcMount("data", "/data", false)]);
        _world.Container(2, 29);
        _world.Container(3, 90, state: "running");
        _world.Container(4, 90, state: "paused");
        Labelled(5, "wsl-care.keep", "true");
        Labelled(6, "com.docker.compose.project", "shop");
        _world.Container(7, 31, state: "created");

        var (preview, run) = await Clean(new WslcContainerRemoval(), _world.Context(_sandbox));

        preview.Targets.Select(t => t.Name).Should().Equal("box-1", "box-7");
        preview.What.Should().Contain("files that exist only inside them are lost");
        preview.Basis.Should().Contain("2 not stopped").And.Contain("1 volume(s) of them stay");
        _world.Containers.Select(c => c.Name).Should().Equal("box-2", "box-3", "box-4", "box-5", "box-6");
        run.Should().Match<ActionRun>(r => r.Count == 2 && r.FreedBytes == 20 && r.Failure.Length == 0);
        _world.Runner.Requests.Where(r => r.Argv.Contains("remove")).Select(r => r.Argv).Should().AllSatisfy(a => a.Should().Equal("wslc.exe", "--session", WslcWorld.Session, "container", "remove", a[^1]));

        void Labelled(int n, string label, string value)
        {
            var container = _world.Container(n, 90);
            _world.Containers[^1] = container with { Labels = new Dictionary<string, string> { [label] = value } };
        }
    }

    [Fact]
    [Critical]
    public async Task A25_keeps_a_container_that_was_started_after_the_look()
    {
        WslcWorld.WeekOver(_sandbox, "A25");
        _world.Container(1, 90);
        _world.Container(2, 80);

        var (_, run) = await Clean(new WslcContainerRemoval(), _world.Context(_sandbox), () => _world.Containers[0] = _world.Containers[0] with { LastChange = WslcWorld.Now });

        _world.Containers.Select(c => c.Name).Should().Equal("box-1");
        run.NotRemoved.Should().ContainSingle().Which.Note.Should().Contain("used since the look");
    }

    [Fact]
    [Critical]
    public async Task After_a_removal_without_an_answer_no_more_is_tried()
    {
        WslcWorld.WeekOver(_sandbox, "A25");
        _world.Container(1, 90);
        _world.Container(2, 80);
        _world.Broken["wslc-container-remove"] = new CommandOutcome.TimedOut(CapturedText.Empty, CapturedText.Empty, TimeSpan.FromSeconds(300));

        var (_, run) = await Clean(new WslcContainerRemoval(), _world.Context(_sandbox));

        _world.Asked.Count(a => a == "wslc-container-remove").Should().Be(1);
        run.Failure.Should().Contain("did not end");
        run.NotRemoved.Select(t => t.Note).Should().SatisfyRespectively(n => n.Should().Contain("not known"), n => n.Should().Contain("not attempted"));
    }

    // ---- A26 ---------------------------------------------------------------------------------------------------------

    [Fact]
    [Critical]
    public async Task A26_removes_an_unused_image_and_keeps_what_was_used_built_here_or_has_two_names()
    {
        WslcWorld.WeekOver(_sandbox, "A26");
        _world.Image(1, 60);
        _world.Image(2, 20);
        _world.Image(3, 60);
        _world.Container(1, 90, image: 3);
        _world.Image(4, 60);
        _world.LastImage(i => i with { Digests = [] });
        _world.Image(5, 60);
        _world.LastImage(i => i with { Names = ["example/app:1", "example/app:2"] });
        _world.Image(6, 60);
        _world.Events.Add(new WslcEventContainer(WslcWorld.Id(50), "example/app-6:1", WslcWorld.Ago(3), WslcWorld.Ago(3), []));
        _world.Noticed(_sandbox);

        var (preview, run) = await Clean(new WslcImageRemoval(), _world.Context(_sandbox));

        preview.Targets.Select(t => t.Name).Should().Equal("example/app-1:1");
        preview.Basis.Should().Contain("built here").And.Contain("more than one name");
        _world.Images.Select(i => i.Id).Should().NotContain(WslcWorld.ImageId(1)).And.HaveCount(5);
        run.Count.Should().Be(1);
        _world.Runner.Requests.Single(r => r.Argv.Contains("remove")).Argv.Should().Equal("wslc.exe", "--session", WslcWorld.Session, "image", "remove", "--no-prune", WslcWorld.ImageId(1));
    }

    [Fact]
    [Critical]
    public async Task A26_remembers_the_container_of_an_image_after_it_is_gone()
    {
        WslcWorld.WeekOver(_sandbox, "A26");
        _world.Image(1, 60);
        _world.Container(1, 0, state: "running", image: 1);
        _world.Noticed(_sandbox);
        await Look(new WslcImageRemoval(), _world.Context(_sandbox));

        _world.Containers.Clear();
        var (preview, _) = await Clean(new WslcImageRemoval(), _world.Context(_sandbox, runId: "run-2"));

        preview.Count.Should().Be(0, "the last look saw a container of it at work");
    }

    [Fact]
    [Critical]
    public async Task A26_removes_images_that_were_built_here_only_when_the_setting_says_so()
    {
        WslcWorld.WeekOver(_sandbox, "A26");
        _world.Image(4, 60);
        _world.LastImage(i => i with { Digests = [] });
        _world.Noticed(_sandbox);

        (await Look(new WslcImageRemoval(), _world.Context(_sandbox))).Count.Should().Be(0);
        (await Look(new WslcImageRemoval(), _world.Context(_sandbox, """{ "wslContainers": { "removeLocalImages": true } }"""))).Count.Should().Be(1);
    }

    // ---- A27 ---------------------------------------------------------------------------------------------------------

    [Fact]
    [Critical]
    public async Task A27_asks_nothing_when_no_volume_is_named()
    {
        (await Look(new VolumeFileCleanup(), _world.Context(_sandbox, "{}"))).Skip.Should().Contain("wslContainers.volumes");

        _world.Runner.Requests.Should().BeEmpty();
    }

    [Fact]
    [Critical]
    public async Task A27_removes_only_old_large_files_of_a_named_volume()
    {
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a/old.bin", 60), WslcWorld.File(2, "a/read.bin", 5), WslcWorld.File(3, "a/small.bin", 60, mb: 99), WslcWorld.File(4, "mine/tuned.bin", 60), WslcWorld.File(5, "b [x]*.bin", 40),
            WslcWorld.File(6, "a/linked.bin", 60) with { Links = 2 });
        _world.Volume("cache", WslcWorld.File(1, "other.bin", 300));
        const string Keep = """{ "wslContainers": { "volumes": ["models"], "keepFiles": ["mine"] } }""";

        var (preview, run) = await Clean(new VolumeFileCleanup(), _world.Context(_sandbox, Keep));

        preview.Targets.Select(t => t.Name).Should().Equal("models: a/old.bin", "models: b [x]*.bin");
        _world.Files["models"].Select(f => f.Path).Should().Equal("a/read.bin", "a/small.bin", "mine/tuned.bin", "a/linked.bin");
        _world.Files["cache"].Should().HaveCount(1, "a volume that is not named is never touched");
        run.Should().Match<ActionRun>(r => r.Count == 2 && r.FreedBytes == 1_000_000_000 && r.Failure.Length == 0);
        run.FreedBasis.Should().Contain("compacted");
    }

    [Fact]
    [Critical]
    public async Task A27_keeps_a_file_that_was_read_or_changed_after_the_look()
    {
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60), WslcWorld.File(2, "b.bin", 60), WslcWorld.File(3, "c.bin", 60));

        var (_, run) = await Clean(new VolumeFileCleanup(), _world.Context(_sandbox), () =>
        {
            _world.Files["models"][0] = WslcWorld.File(1, "a.bin", 0);
            _world.Files["models"][1] = WslcWorld.File(20, "b.bin", 60);
        });

        _world.Files["models"].Select(f => f.Path).Should().Equal("a.bin", "b.bin");
        run.NotRemoved.Should().HaveCount(2).And.OnlyContain(t => t.Note.Contains("not what it was"));
    }

    [Theory]
    [Critical]
    [InlineData("running", "a running container uses it")]
    [InlineData("database", "a database")]
    [InlineData("noatime", "not recorded")]
    [InlineData("agent", "AI agent")]
    [InlineData("keep", "wsl-care.keep")]
    [InlineData("remote", "another disk")]
    public async Task A27_leaves_a_whole_volume_alone_for_the_timer_and_for_a_person(string why, string words)
    {
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        switch (why)
        {
            case "running": _world.Container(1, 90, state: "running", mounts: [new WslcMount("models", "/m", false)]); break;
            case "database": _world.Files["models"].Add(WslcWorld.File(9, "pg/PG_VERSION", 1, mb: 0)); break;
            case "noatime": _world.MountOptions = "rw,noatime"; break;
            case "agent": _world.Container(1, 90, mounts: [new WslcMount("models", "/root/.claude", false)]); break;
            case "keep": _world.Volumes[0] = _world.Volumes[0] with { Labels = new Dictionary<string, string> { ["wsl-care.keep"] = "true" } }; break;
            default: _world.Volumes[0] = _world.Volumes[0] with { HasOptions = true }; break;
        }

        foreach (var trigger in new[] { RunTrigger.Timer, RunTrigger.Cli })
        {
            var preview = await Look(new VolumeFileCleanup(), _world.Context(_sandbox, trigger: trigger, runId: trigger == RunTrigger.Timer ? "run-1" : string.Empty));

            preview.Count.Should().Be(0, "{0}", trigger);
            preview.Skip.Should().Contain(words);
        }
    }

    [Theory]
    [Critical]
    [InlineData(true, "seenReadOnly", "read-only")]
    [InlineData(false, "unknown", "cannot tell")]
    public async Task A27_leaves_a_volume_to_the_person_when_a_read_may_have_left_no_date(bool seen, string reads, string warning)
    {
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        if (seen)
        {
            _world.Container(1, 3, mounts: [new WslcMount("models", "/m", true)]);
        }
        else
        {
            _world.Image(1, readDays: 4);
        }

        var timer = await Look(new VolumeFileCleanup(), _world.Context(_sandbox));
        var shown = await Look(new VolumeFileCleanup(), _world.Context(_sandbox, trigger: RunTrigger.Manual, runId: string.Empty));
        var (_, run) = await Clean(new VolumeFileCleanup(), Person(ShownList.Of(shown.Targets.Select(t => t.Key))));

        timer.Count.Should().Be(0);
        timer.Skip.Should().Contain("yourself");
        shown.VolumeFiles!.Volumes.Should().ContainSingle().Which.Should().Match<ListedVolume>(v => v.Reads == reads && v.Warning.Contains(warning) && v.Warning.EndsWith("Delete only files that you know you do not need."));
        run.Count.Should().Be(1);
        run.Notes.Should().ContainSingle().Which.Should().Contain("chosen by a person");
    }

    [Fact]
    [Critical]
    public async Task A_volume_that_the_person_says_is_never_mounted_read_only_is_cleaned_by_the_timer_until_a_read_only_mount_is_seen()
    {
        const string Writable = """{ "wslContainers": { "volumes": ["models"], "writableVolumes": ["models"] } }""";
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        _world.Image(1, readDays: 4);

        (await Look(new VolumeFileCleanup(), _world.Context(_sandbox, Writable))).Count.Should().Be(1);

        _world.Container(1, 3, mounts: [new WslcMount("models", "/m", true)]);
        (await Look(new VolumeFileCleanup(), _world.Context(_sandbox, Writable))).Count.Should().Be(0);
    }

    [Fact]
    [Critical]
    public async Task A_person_removes_only_the_files_that_were_shown_and_none_without_a_list()
    {
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60), WslcWorld.File(2, "b.bin", 60));
        var shown = await Look(new VolumeFileCleanup(), _world.Context(_sandbox, trigger: RunTrigger.Manual, runId: string.Empty));

        (await Look(new VolumeFileCleanup(), Person(ShownList.None))).Refusal.Should().Be(VolumeFileCleanup.NeedsShownList);

        // The second file is written between the page and the yes: its key is another one now.
        _world.Files["models"][1] = _world.Files["models"][1] with { Written = WslcWorld.Ago(50) };
        var (preview, run) = await Clean(new VolumeFileCleanup(), Person(ShownList.Of(shown.VolumeFiles!.Files.Select(f => f.Key))));

        preview.Facts[VolumeFileCleanup.ShownNotCandidatesFact].Should().Be(1);
        run.Removed.Select(r => r.Name).Should().Equal("models: a.bin");
        _world.Files["models"].Select(f => f.Path).Should().Equal("b.bin");
    }

    [Fact]
    [Critical]
    public async Task A_read_only_mount_that_appears_after_the_page_was_shown_makes_every_yes_to_it_void()
    {
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        var shown = await Look(new VolumeFileCleanup(), _world.Context(_sandbox, trigger: RunTrigger.Manual, runId: string.Empty));
        _world.Container(1, 0.1, mounts: [new WslcMount("models", "/m", true)]);

        (await Look(new VolumeFileCleanup(), Person(ShownList.Of(shown.VolumeFiles!.Files.Select(f => f.Key))))).Count.Should().Be(0);
    }

    [Fact]
    [Critical]
    public async Task A_volume_named_later_has_a_first_week_of_its_own_and_holds_no_other_back()
    {
        const string Two = """{ "wslContainers": { "volumes": ["models", "cache"] } }""";
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        _world.Volume("cache", WslcWorld.File(1, "b.bin", 60));

        var preview = await Look(new VolumeFileCleanup(), _world.Context(_sandbox, Two));

        preview.OwnDryWeek.Should().BeEmpty();
        preview.Targets.Select(t => t.Name).Should().Equal("models: a.bin");
        preview.Basis.Should().Contain("volume cache: the first week");
    }

    [Fact]
    [Critical]
    public async Task A_container_that_starts_during_the_cleanup_keeps_the_rest_of_its_volume()
    {
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", [.. Enumerable.Range(1, 250).Select(n => WslcWorld.File(n, $"f{n:000}.bin", 60))]);
        var batches = 0;
        _world.Before = name =>
        {
            if (name == "wslc-volume-file-remove" && ++batches == 1)
            {
                _world.Container(1, 0, state: "running", mounts: [new WslcMount("models", "/m", false)]);
            }
        };

        var (_, run) = await Clean(new VolumeFileCleanup(), _world.Context(_sandbox));

        batches.Should().Be(1);
        run.Count.Should().BeInRange(1, VolumeFileRemoval.MaxFiles);
        run.NotRemoved.Should().HaveCount(250 - run.Count).And.OnlyContain(t => t.Note.Contains("runs now"));
    }

    [Fact]
    [Critical]
    public async Task One_run_removes_at_most_as_many_files_as_the_setting_says_the_largest_first()
    {
        WslcWorld.WeekOver(_sandbox, "A27:models");
        _world.Volume("models", [.. Enumerable.Range(1, 12).Select(n => WslcWorld.File(n, $"f{n:00}.bin", 60, mb: 100 + n))]);

        var (_, run) = await Clean(new VolumeFileCleanup(), _world.Context(_sandbox, """{ "wslContainers": { "volumes": ["models"], "maxFiles": 10 } }"""));

        _world.Files["models"].Select(f => f.Path).Should().Equal("f01.bin", "f02.bin");
        run.Notes.Should().ContainSingle().Which.Should().Contain("2 file(s) left");
    }

    [Fact]
    [Critical]
    public async Task A_preview_of_a_person_writes_nothing_down()
    {
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));

        await Look(new VolumeFileCleanup(), _world.Context(_sandbox, trigger: RunTrigger.Manual, runId: string.Empty));

        File.Exists(Path.Combine(_sandbox.Paths.StateDirectory, WslcStateStore.FileName)).Should().BeFalse();
    }
}
