using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.WslContainers;
using WslCare.Core.Files;
using WslCare.Core.Records;
using WslCare.Core.WslContainers;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.WslContainers;

/// <summary>Months of looks at one PC, with the virtual machine off between them, so that Docker's events are gone each time. What is not used
/// must go at some time, and what may have been used must not.</summary>
public sealed class WslcLongWatchTests : IDisposable
{
    private const string Writable = ", \"writableVolumes\": [\"models\"]";

    private readonly LinuxSandbox _sandbox = new("wslc-long");
    private readonly WslcWorld _world = new();

    public void Dispose() => _sandbox.Dispose();

    private static DateTimeOffset Day(double day) => WslcWorld.Now.AddDays(day);

    private static WslcMount Mounted(bool readOnly = false) => new("models", "/m", readOnly);

    private static string Settings(int days, string more = "") =>
        $$"""{ "dryRun": false, "wslContainers": { "volumes": ["models"], "unusedDays": {{days}}, "unreadDays": {{days}}{{more}} } }""";

    /// <summary>One run of the timer on <paramref name="day"/>.</summary>
    private async Task<ActionRun?> Run(ICleanupAction action, string config, double day)
    {
        _world.ClockGap = TimeSpan.FromDays(day);
        var context = _world.Context(_sandbox, config, RunTrigger.Timer, $"run-{day}", Day(day));
        var commands = _world.Commands(action, context);
        var preview = await action.PreviewAsync(context, commands, CancellationToken.None);
        preview.Available.Should().BeTrue(preview.Reason);
        new FileInfo(new WslcStateStore(_sandbox.Paths, _sandbox.Files).File).Length.Should().BeLessThanOrEqualTo(RootFileCaps.State, "a larger file reads as damaged");
        return preview.Count == 0 || preview.OwnDryWeek.Length > 0 ? null : await action.RunAsync(context, preview, commands, CancellationToken.None);
    }

    /// <summary>The first day on which the timer removed something; <c>null</c> when it did not in <paramref name="days"/> days.</summary>
    private async Task<double?> FirstCleaning(ICleanupAction action, string config, double days, Action<double> before, double step = 1)
    {
        for (var day = 0.0; day <= days; day += step)
        {
            _world.Events.Clear();
            before(day);
            if (await Run(action, config, day) is { Count: > 0 })
            {
                return day;
            }
        }

        return null;
    }

    private void Unused()
    {
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
        _world.Image(1, 60);
        _world.Container(500, 60, image: 90);
    }

    public static TheoryData<ICleanupAction> Actions => [new WslcContainerRemoval(), new WslcImageRemoval(), new VolumeFileCleanup()];

    [Theory]
    [Critical]
    [MemberData(nameof(Actions))]
    public async Task Nothing_runs_and_all_that_is_old_goes(ICleanupAction action)
    {
        Unused();

        (await FirstCleaning(action, Settings(30), 60, static _ => { })).Should().BeInRange(7, 40);
    }

    [Theory]
    [Critical]
    [MemberData(nameof(Actions))]
    public async Task A_container_that_works_each_day_with_the_volume_does_not_hold_what_it_does_not_use(ICleanupAction action)
    {
        Unused();
        _world.Image(2, 60);
        _world.Container(1, 60, image: 2, mounts: [Mounted()]);

        (await FirstCleaning(action, Settings(30), 60, day => _world.Containers[1] = _world.Containers[1] with { Started = Day(day - 0.2), LastChange = Day(day - 0.1) })).Should().BeInRange(7, 42);
        _world.Containers.Should().Contain(c => c.Id == WslcWorld.Id(1));
    }

    [Theory]
    [Critical]
    [MemberData(nameof(Actions))]
    public async Task A_short_container_each_day_that_no_look_sees_does_not_hold_what_it_does_not_use(ICleanupAction action)
    {
        Unused();
        _world.Image(2, 1);

        (await FirstCleaning(action, Settings(30, Writable), 60, Unseen)).Should().BeInRange(7, 42);
        _world.Images.Should().Contain(i => i.Id == WslcWorld.ImageId(2));

        void Unseen(double day)
        {
            _world.ContainersChanged = Day(day - 0.1);
            _world.Layers["layer2"] = new LayerUse(Day(day - 0.1), WslcWorld.Ago(400));
        }
    }

    [Theory]
    [Critical]
    [InlineData("A25", 30)]
    [InlineData("A26", 30)]
    [InlineData("A27", 30)]
    [InlineData("A26", 180)]
    [InlineData("A27", 180)]
    public async Task Twenty_containers_a_day_do_not_hold_what_they_do_not_use(string id, int days)
    {
        Unused();
        _world.Files["models"][0] = WslcWorld.File(1, "a.bin", 300);
        _world.Layers["layer1"] = new LayerUse(WslcWorld.Ago(300), WslcWorld.Ago(400));
        _world.Containers.Clear();
        _world.Container(500, 300, image: 90);
        ICleanupAction action = id switch { "A25" => new WslcContainerRemoval(), "A26" => new WslcImageRemoval(), _ => new VolumeFileCleanup() };

        (await FirstCleaning(action, Settings(days, Writable), days + 30, Twenty)).Should().BeInRange(7, days + 12);

        void Twenty(double day)
        {
            _world.ContainersChanged = Day(day - 0.1);
            _world.Containers.RemoveRange(1, _world.Containers.Count - 1);
            for (var n = 0; n < 20; n++)
            {
                _world.Container(1000 + ((int)day * 20) + n, 0, image: 90, mounts: [Mounted(), new WslcMount("cache", "/c", false), new WslcMount(WslcWorld.Id(n), "/t", false)]);
                _world.Containers[^1] = _world.Containers[^1] with { Created = Day(day - 0.3), Started = Day(day - 0.3), LastChange = Day(day - 0.2) };
            }
        }
    }

    [Fact]
    [Critical]
    public async Task A_volume_that_is_not_known_to_be_writable_waits_for_as_long_as_containers_run_unseen()
    {
        Unused();

        (await FirstCleaning(new VolumeFileCleanup(), Settings(30), 120, day => _world.ContainersChanged = Day(day - 0.1))).Should().BeNull();
    }

    [Fact]
    [Critical]
    public async Task A_container_that_starts_again_and_again_does_not_hold_what_it_read_before()
    {
        _world.Volume("models", WslcWorld.File(1, "a.bin", -1));
        _world.Container(1, 60, mounts: [Mounted()]);
        _world.Containers[0] = _world.Containers[0] with { Created = WslcWorld.Ago(60) };

        // Six looks a day, as the timer makes them.
        (await FirstCleaning(new VolumeFileCleanup(), Settings(30), 60, day => _world.Containers[0] = _world.Containers[0] with { Started = Day(day - 0.1), LastChange = Day(day - 0.05) }, 1.0 / 6)).Should().BeInRange(32, 42);
    }

    [Fact]
    [Critical]
    public async Task A_file_that_a_daily_container_read_stays_for_all_the_days()
    {
        _world.Volume("models", WslcWorld.File(1, "a.bin", -20));
        _world.Container(1, 60, mounts: [Mounted()]);
        _world.Containers[0] = _world.Containers[0] with { Created = WslcWorld.Ago(60) };

        // The run of day 20 lasts until day 25: it can have read the file until then without a date.
        (await FirstCleaning(new VolumeFileCleanup(), Settings(30), 80, day =>
        {
            var start = day is >= 20 and < 25 ? 19.9 : day;
            _world.Containers[0] = _world.Containers[0] with { State = start < day ? "running" : "exited", Started = Day(start - 0.1), LastChange = Day(start - 0.05) };
        })).Should().BeInRange(55, 65);
    }

    [Fact]
    [Critical]
    public async Task A_folder_that_a_container_had_below_a_home_stays_protected_among_a_thousand_other_places()
    {
        _world.Volume("models", WslcWorld.File(1, "git/app/b.bin", 60), WslcWorld.File(2, "a.bin", 60));
        _world.Container(1, 0, mounts: [new WslcMount("models", "/root", false)]);

        // 130 containers a day, each with the other volume in a folder of its own.
        await FirstCleaning(new VolumeFileCleanup(), Settings(7, Writable), 30, day =>
        {
            if (day > 0)
            {
                _world.Containers.Clear();
            }

            for (var n = 0; n < 130; n++)
            {
                _world.Container(1000 + ((int)day * 130) + n, -day, mounts: [new WslcMount("cache", $"/build/{day}-{n}", false)]);
            }
        });

        _world.Files["models"].Select(f => f.Path).Should().Equal("git/app/b.bin");
    }

    // ---- one look and the next ---------------------------------------------------------------------------------------

    private void OldFile()
    {
        WslcWorld.WeekOver(_sandbox, "A25", "A26", "A27:models");
        _world.Volume("models", WslcWorld.File(1, "a.bin", 60));
    }

    /// <summary>Calls <paramref name="change"/> once, before the question <paramref name="name"/>.</summary>
    private void Meanwhile(string name, Action change)
    {
        var done = false;
        _world.Before = asked =>
        {
            if (asked == name && !done)
            {
                done = true;
                change();
            }
        };
    }

    [Theory]
    [Critical]
    [InlineData("wslc-containers")]
    [InlineData("wslc-images")]
    public async Task A_service_that_ends_during_a_look_while_our_clock_is_behind_was_in_use_until_then(string question)
    {
        OldFile();
        _world.Container(1, 90, "running", mounts: [Mounted()]);
        _world.Containers[0] = _world.Containers[0] with { Created = WslcWorld.Ago(90) };
        (await Run(new VolumeFileCleanup(), Settings(30), 0)).Should().BeNull();
        Meanwhile(question, () =>
        {
            _world.Elapsed = TimeSpan.FromMinutes(1);
            _world.Containers.Clear();
            _world.Events.Add(new WslcEventContainer(WslcWorld.Id(1), "example/app-90:1", WslcWorld.Ago(90), _world.Inside, [Mounted()]));
        });

        _world.ClockGap = TimeSpan.FromDays(3);
        var context = _world.Context(_sandbox, Settings(30), now: Day(3).AddMinutes(-4));
        var action = new VolumeFileCleanup();
        (await action.PreviewAsync(context, _world.Commands(action, context), CancellationToken.None)).Count.Should().Be(0);

        _world.Events.Clear();
        foreach (var day in new[] { 10, 20, 30 })
        {
            (await Run(action, Settings(30), day)).Should().BeNull("it ended on day 3");
        }

        (await Run(action, Settings(30), 42))!.Count.Should().Be(1);
    }

    [Theory]
    [Critical]
    [InlineData("wslc-containers-changed")]
    [InlineData("wslc-containers")]
    [InlineData("wslc-events")]
    [InlineData("wslc-images")]
    public async Task A_short_run_during_a_look_is_not_lost_when_the_events_explain_all_before_it(string question)
    {
        OldFile();
        _world.Events.Add(new WslcEventContainer(WslcWorld.Id(7), "example/app-7:1", WslcWorld.Ago(2), WslcWorld.Ago(2), []));
        Meanwhile(question, () =>
        {
            _world.Elapsed = TimeSpan.FromMinutes(1);
            _world.ContainersChanged = _world.Inside;
            _world.Events.Add(new WslcEventContainer(WslcWorld.Id(8), "example/app-8:1", _world.Inside, _world.Inside, [Mounted(readOnly: true)]));
        });
        var (action, context) = (new VolumeFileCleanup(), _world.Context(_sandbox, Settings(30)));
        await action.PreviewAsync(context, _world.Commands(action, context), CancellationToken.None);

        _world.Events.Clear();
        (await Run(action, Settings(30), 1)).Should().BeNull("a container that mounted the volume read-only can have read the file");
    }

    [Theory]
    [Critical]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task A_short_run_between_two_removals_of_containers_is_not_taken_for_one_of_them(bool other, bool eventsLost)
    {
        OldFile();
        _world.Container(1, 90);
        _world.Container(2, 80);
        var removals = 0;
        _world.Before = name =>
        {
            if (name == "wslc-container-remove" && ++removals == 2 && other)
            {
                _world.Events.Add(new WslcEventContainer(WslcWorld.Id(9), "example/app-9:1", _world.Inside, _world.Inside, [Mounted(readOnly: true)]));
            }

            if (name == "wslc-events" && removals == 2 && eventsLost)
            {
                _world.Events.Clear();
            }
        };

        (await Run(new WslcContainerRemoval(), Settings(30), 0))!.Count.Should().Be(2);

        // The machine stopped, and its events went with it.
        _world.Events.Clear();
        ((await Run(new VolumeFileCleanup(), Settings(30), 1)) is null).Should().Be(other);
    }

    [Theory]
    [Critical]
    [InlineData(40.5, 0, "relatime kept the date of a container that was made within a day after it")]
    [InlineData(60, 1, "a container made from it would have given it a later date")]
    public async Task An_image_is_kept_when_its_date_can_hide_a_container_that_nobody_saw(double readDays, int goes, string why)
    {
        OldFile();
        _world.Image(1, readDays);
        _world.Noticed(_sandbox);
        var store = new WslcStateStore(_sandbox.Paths, _sandbox.Files);
        store.Write(store.Read().State with { LookedAt = WslcWorld.Ago(40) });
        _world.ContainersChanged = WslcWorld.Ago(1);

        ((await Run(new WslcImageRemoval(), Settings(30), 0))?.Count ?? 0).Should().Be(goes, why);
    }
}
