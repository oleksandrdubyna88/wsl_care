using FluentAssertions;

using WslCare.Core.Files;
using WslCare.Core.WslContainers;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.WslContainers;

/// <summary>The rules of A25 to A27 at their edges, and the state that they rest on. Pure: no command runs.</summary>
public sealed class WslcRulesTests
{
    private const int Days = 30;
    private static readonly TimeSpan Keep = TimeSpan.FromDays(31);
    private static readonly KeepPatterns NoPatterns = new([]);

    private readonly WslcWorld _world = new();

    private WslcLook Look(WslcState? state = null) =>
        new(WslcWorld.Now, WslcWorld.Session, _world.Containers, _world.Images, _world.Layers, _world.Space, Mounts("rw,relatime"), (state ?? WslcWorld.Watched).Observe(Sight(), WslcWorld.Now, Keep));

    private WslcSight Sight() => new(_world.Containers, _world.Events, _world.Images, _world.Layers, _world.ContainersChanged);

    private static WslcSight Only(params WslcContainer[] containers) => new(containers, [], [], new Dictionary<string, LayerUse>(), WslcWorld.Ago(300));

    private static IReadOnlyList<MountEntry> Mounts(string options) =>
        MountTable.Parse($"22 1 8:0 / / rw,relatime - ext4 /dev/sda rw\n30 22 8:16 / /var/lib/docker {options} - ext4 /dev/sdb rw\n");

    private static string File(WslcFile file, KeepPatterns? keep = null, WslcState? state = null) => WslcRules.File(file, new WslcRules.VolumeFacts("models", VolumeLinks.None, state ?? WslcState.Empty, [], [], []), WslcWorld.Now, Days, 100_000_000, keep ?? NoPatterns).Kept;

    [Theory]
    [Critical]
    [InlineData(30.0, false)]
    [InlineData(30.1, true)]
    public void A_container_goes_only_after_more_days_than_the_setting(double days, bool goes) =>
        WslcRules.Container(_world.Container(1, days), WslcWorld.Now, Days).Goes.Should().Be(goes);

    [Theory]
    [Critical]
    [InlineData(30.9, WslcRules.Why.Recent)]
    [InlineData(31.1, "")]
    public void A_date_of_a_read_may_be_a_day_old_so_a_file_waits_one_more_day(double days, string kept) => File(WslcWorld.File(1, "a.bin", days)).Should().Be(kept);

    [Fact]
    [Critical]
    public void Every_sign_of_use_keeps_a_file()
    {
        var old = WslcWorld.File(1, "a.bin", 90);

        File(old).Should().BeEmpty();
        File(old with { Written = WslcWorld.Ago(2) }).Should().Be(WslcRules.Why.Recent);
        File(old with { Changed = WslcWorld.Ago(2) }).Should().Be(WslcRules.Why.Recent, "a file that was moved or made by a copy is new here");
        File(old with { Read = DateTimeOffset.UnixEpoch }).Should().Be(WslcRules.Why.NoTimes);
        File(old with { Links = 2 }).Should().Be(WslcRules.Why.LinkedTwice);
        File(old with { Bytes = 99_999_999 }).Should().Be(WslcRules.Why.TooSmall);
        File(old with { Path = "a\"b.bin" }).Should().Be(WslcRules.Why.Unnameable);
        File(old with { Path = "x/.claude/projects/big.bin" }).Should().Be(WslcRules.Why.AgentFolder);
    }

    [Fact]
    [Critical]
    public void A_file_in_the_folder_of_an_agent_as_a_container_sees_it_stays()
    {
        _world.Container(1, 90, mounts: [new WslcMount("models", "/root", false)]);
        var state = Look().State;

        File(WslcWorld.File(1, ".codex/big.bin", 90), state: state).Should().Be(WslcRules.Why.AgentFolder);
        File(WslcWorld.File(1, "models/big.bin", 90), state: state).Should().BeEmpty();
    }

    [Theory]
    [Critical]
    [InlineData("mine", "hub/mine/a.bin", true)]
    [InlineData("MINE*", "hub/mine-2/a.bin", true)]
    [InlineData("mine", "hub/mine-2/a.bin", false)]
    [InlineData("hub/mine", "hub/mine/deep/a.bin", true)]
    [InlineData("hub/mine", "x/hub/mine/a.bin", false)]
    [InlineData("/hub/mine/", "hub/mine/a.bin", true)]
    [InlineData("*.lora.bin", "x/y.lora.bin", true)]
    [InlineData("a?c", "abc", true)]
    public void A_pattern_keeps_a_file_by_its_name_by_a_folder_above_it_or_by_its_path(string pattern, string path, bool keeps) =>
        new KeepPatterns([pattern]).Keep(path).Should().Be(keeps);

    [Theory]
    [Critical]
    [InlineData("rw,relatime", "")]
    [InlineData("rw,strictatime", "")]
    [InlineData("rw,noatime", "recorded")]
    [InlineData("ro,relatime", "recorded")]
    [InlineData("rw", "recorded")]
    public void A_volume_is_looked_at_only_where_reads_leave_a_date(string options, string words)
    {
        _world.Volume("models");

        var kept = WslcRules.Volume(_world.Volumes[0], Mounts(options), [], WslcState.Empty);

        (words.Length == 0 ? kept.Length == 0 : kept.Contains(words)).Should().BeTrue(kept);
    }

    [Fact]
    [Critical]
    public void A_download_of_an_image_is_no_unseen_use_and_a_container_that_was_seen_explains_one()
    {
        _world.Image(1, readDays: 4, writtenDays: 4);
        WslcRules.Reads("models", Look(), Days, writable: false).Known.Should().Be(ReadsKnown.Yes, "a download writes the file and nobody read it after");

        _world.Images.Clear();
        _world.Image(2, readDays: 4);
        WslcRules.Reads("models", Look(), Days, writable: false).Should().Match<VolumeReads>(r => r.Known == ReadsKnown.No && r.Images.Single() == "example/app-2:1");

        _world.Container(1, 3, image: 2);
        WslcRules.Reads("models", Look(), Days, writable: false).Known.Should().Be(ReadsKnown.Yes, "the container was made in the minute of that read, and it does not have the volume");
    }

    [Fact]
    [Critical]
    public void Without_the_date_of_a_layer_nothing_is_known_about_an_image()
    {
        _world.Image(1, 90);
        _world.Layers.Clear();

        WslcRules.Image(_world.Images[0], Look(), Days, removeLocal: true).Kept.Should().Be(WslcRules.Why.NoLastUse);
        WslcRules.Reads("models", Look(), Days, writable: false).Known.Should().Be(ReadsKnown.Yes, "a container made from it changes the folder of the containers");
    }

    [Fact]
    [Critical]
    public void The_key_of_a_file_changes_with_the_file_and_with_what_is_known_of_its_volume()
    {
        var file = WslcWorld.File(1, "a.bin", 90);
        var known = new VolumeReads(ReadsKnown.Yes, string.Empty);
        string[] keys =
        [
            WslcRules.Key("models", file, known),
            WslcRules.Key("cache", file, known),
            WslcRules.Key("models", file with { Path = "b.bin" }, known),
            WslcRules.Key("models", file with { Inode = 2 }, known),
            WslcRules.Key("models", file with { Bytes = 1 }, known),
            WslcRules.Key("models", file with { Read = WslcWorld.Ago(80) }, known),
            WslcRules.Key("models", file with { Written = WslcWorld.Ago(80) }, known),
            WslcRules.Key("models", file with { Changed = WslcWorld.Ago(80) }, known),
            WslcRules.Key("models", file, known with { Known = ReadsKnown.No }),
            WslcRules.Key("models", file, known with { Mark = "x" }),
        ];

        keys.Should().OnlyHaveUniqueItems().And.AllSatisfy(k => k.Should().MatchRegex("^[0-9a-f]{64}$"));
        WslcRules.Key("models", file, known).Should().Be(keys[0]);
    }

    // ---- the state ---------------------------------------------------------------------------------------------------

    [Fact]
    [Critical]
    public void A_container_that_is_gone_was_in_use_until_the_look_that_missed_it()
    {
        var seen = WslcState.Empty.Observe(Only(_world.Container(1, 90, mounts: [new WslcMount("models", "/m", true)])), WslcWorld.Ago(5), Keep);

        var later = seen.Observe(Only(), WslcWorld.Now, Keep);

        later.Containers.Should().BeEmpty("Docker tells nothing of it any more");
        later.Runs.Last().Should().Match<WslcRun>(r => r.Until == WslcWorld.Now && r.Sign == WslcWorld.Ago(90));
        later.Observe(Only(), WslcWorld.Now.AddDays(3), Keep).Runs.Last().Until.Should().Be(WslcWorld.Now, "it is not missed a second time");
    }

    [Theory]
    [Critical]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void The_events_tell_of_a_container_that_no_look_saw_with_its_read_only_volume(bool removed, double until)
    {
        _world.Image(1, 90);
        var gone = new WslcEventContainer(WslcWorld.Id(7), "example/app-1:1", WslcWorld.Ago(2), WslcWorld.Ago(1), [new WslcMount("models", "/m", true)]) { Removed = removed };

        var state = WslcState.Empty.Observe(Only() with { Events = [gone], Images = _world.Images, Layers = _world.Layers }, WslcWorld.Now, Keep);

        state.Containers.Single().Should().Match<SeenContainer>(c => c.Gone == removed && c.Image == WslcWorld.ImageId(1) && c.LastUse == WslcWorld.Ago(until) && c.Mounts.Single().ReadOnly);
        state.Observe(Only() with { Images = _world.Images }, WslcWorld.Now.AddDays(2), Keep).ImageUses.Single().LastUse.Should().Be(removed ? WslcWorld.Ago(1) : WslcWorld.Now.AddDays(2), "without its removal it may have gone on");
    }

    [Fact]
    [Critical]
    public void A_last_use_never_goes_back()
    {
        var service = _world.Container(1, 90, "running");
        var seen = WslcState.Empty.Observe(Only(service), WslcWorld.Ago(1), Keep);
        var gone = new WslcEventContainer(service.Id, "example/app-90:1", WslcWorld.Ago(90), WslcWorld.Ago(90), []) { Removed = true };

        seen.Observe(Only() with { Events = [gone] }, WslcWorld.Now, Keep).Containers.Single().LastUse.Should().Be(WslcWorld.Ago(1), "the last look saw it at work");
    }

    [Fact]
    [Critical]
    public void The_runs_of_one_day_are_one()
    {
        var day = WslcState.Empty with { Runs = [.. Enumerable.Range(0, 50).Select(n => new WslcRun("models", false, WslcWorld.Ago(3 + (n / 60.0)), WslcWorld.Ago(3 + (n / 60.0) - 0.01), WslcWorld.Ago(3)))] };

        WslcMemory.Thinned(day, WslcMemory.MaxEntries).Runs.Should().ContainSingle().Which.Made.Should().Be(WslcWorld.Ago(3 + (49 / 60.0)));
    }

    [Fact]
    [Critical]
    public void More_containers_than_the_state_holds_are_forgotten_openly()
    {
        var many = Enumerable.Range(1, WslcMemory.MaxEntries + 1).Select(n => _world.Container(n, n / 100.0)).ToList();

        var state = WslcState.Empty.Observe(Only([.. many]), WslcWorld.Now, Keep);

        state.Containers.Should().HaveCount(WslcMemory.MaxEntries);
        state.ForgottenUntil.Should().Be(WslcWorld.Now);
        WslcRules.Reads("models", Look(state) with { Containers = [], State = state }, Days, writable: true).Known.Should().Be(ReadsKnown.No);
    }

    [Fact]
    [Critical]
    public void More_runs_of_one_volume_than_the_state_holds_are_joined_and_none_is_forgotten()
    {
        var all = Enumerable.Range(0, 3_000).Select(n => new WslcRun("models", n % 7 == 0, WslcWorld.Ago((n * 1.3) + 2), WslcWorld.Ago(n * 1.3), WslcWorld.Ago(n * 1.3))).ToList();

        var thin = WslcMemory.Thinned(WslcState.Empty with { Runs = all }, WslcMemory.MaxEntries);

        thin.Runs.Should().HaveCountLessThanOrEqualTo(WslcMemory.MaxEntries).And.HaveCountGreaterThan(WslcMemory.MaxEntries / 2);
        thin.ForgottenUntil.Should().BeNull();
        all.Should().AllSatisfy(r => thin.Runs.Should().Contain(t => t.ReadOnly == r.ReadOnly && t.Made <= r.Made && t.Until >= r.Until && t.Sign >= r.Sign));
    }

    [Fact]
    [Critical]
    public void What_is_older_than_every_age_in_the_settings_is_left_out_and_a_longer_age_waits_for_it()
    {
        var old = WslcWorld.Watched with
        {
            Runs = [new WslcRun("models", true, WslcWorld.Ago(42), WslcWorld.Ago(40), WslcWorld.Ago(40))],
            Places = [.. new[] { "/root/.claude", "/root", "/home", "/home/me", "/tmp", "/data" }.Select(d => new WslcPlace("models", d, WslcWorld.Ago(40))), new WslcPlace("models", "/young", WslcWorld.Ago(20))],
            Held = [new WslcHeldVolume("cache", WslcWorld.Ago(40)), new WslcHeldVolume("old", WslcWorld.Ago(20))],
        };

        var state = old.Observe(Sight(), WslcWorld.Now, Keep);

        state.Should().Match<WslcState>(s => s.Runs.Count == 0 && s.ForgottenUntil == WslcWorld.Ago(40));
        WslcRules.Reads("models", Look(state), Days, writable: false).Known.Should().Be(ReadsKnown.Yes);
        WslcRules.Reads("models", Look(state), 60, writable: false).Known.Should().Be(ReadsKnown.No);
        WslcRules.Destinations(state, "models").Should().BeEquivalentTo("/root/.claude", "/root", "/home", "/home/me", "/tmp", "/young");
        state.Held.Select(h => h.Volume).Should().Equal("old");
    }

    [Fact]
    [Critical]
    public void A_volume_with_too_many_places_is_held_back_and_pushes_out_no_other()
    {
        var many = Enumerable.Range(0, WslcMemory.MaxEntries + 5).Select(n => new WslcPlace("cache", $"/build/{n}", WslcWorld.Ago(n / 100.0))).ToList();
        var notes = WslcState.Empty with { Places = [new WslcPlace("models", "/data", WslcWorld.Ago(25)), .. many, new WslcPlace("models", "/root", WslcWorld.Ago(400))] };

        var thin = WslcMemory.Thinned(notes, WslcMemory.MaxEntries);

        thin.Places.Should().HaveCount(WslcMemory.MaxEntries);
        WslcRules.Destinations(thin, "models").Should().BeEquivalentTo("/root", "/data");
        thin.Held.Should().Equal(new WslcHeldVolume("cache", many[WslcMemory.MaxEntries - 2].LastUse));
        Why("cache").Should().Be(WslcRules.Why.ManyPlaces);
        Why("models").Should().BeEmpty();
        WslcMemory.Thinned(notes with { Places = [.. many.Select((p, n) => p with { Destination = $"/home/u{n}" })] }, 1).Held.Single().Until.Should().Be(DateTimeOffset.MaxValue, "a protected one was left out");
        Why("any", WslcMemory.Thinned(notes with { Places = [.. Enumerable.Range(0, 9).Select(n => new WslcPlace($"v{n}", "/data", WslcWorld.Now))] }, 3)).Should().Be(WslcRules.Why.ManyPlaces, "too many volumes to name");

        string Why(string volume, WslcState? state = null) => WslcRules.Volume(new WslcVolume(volume, "local", WslcPlaces.FolderOf(volume), false, new Dictionary<string, string>()), Mounts("rw,relatime"), [], state ?? thin);
    }

    [Fact]
    [Critical]
    public void Notes_that_would_be_too_large_to_be_read_again_are_made_shorter()
    {
        using var sandbox = new LinuxSandbox("wslc-state");
        var store = new WslcStateStore(sandbox.Paths, sandbox.Files);
        var (name, at) = (new string('v', 200), WslcWorld.Now);
        var state = WslcWorld.Watched with
        {
            Runs = [.. Enumerable.Range(0, 950).Select(n => new WslcRun(name, false, WslcWorld.Ago((n * 2) + 1), WslcWorld.Ago(n * 2), at))],
            Unseen = [.. Enumerable.Range(0, 950).Select(n => new WslcUnseenUse("layer", name + name, WslcWorld.Ago((n * 2) + 1), WslcWorld.Ago(n * 2), at))],
            Containers = [.. Enumerable.Range(0, 950).Select(n => new SeenContainer(WslcWorld.Id(n), WslcWorld.ImageId(1), at, at, at, at, true, [new WslcMount(name, "/" + name, false)]))],
        };

        store.Write(state).Should().BeEmpty();

        new FileInfo(store.File).Length.Should().BeInRange(RootFileCaps.State / 4, RootFileCaps.State);
        store.Read().Should().Match<WslcStateLoad>(l => l.Problem.Length == 0 && l.State.ForgottenUntil == null && l.State.Runs.Any(r => r.Made <= WslcWorld.Ago(1_899)));
    }

    [Theory]
    [Critical]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""{"schemaVersion":1,"firstLooks":[],"containers":[{"id":"x"}]}""")]
    public void A_state_that_is_not_whole_is_a_problem_and_never_nothing_seen(string text)
    {
        using var sandbox = new LinuxSandbox("wslc-state");
        sandbox.Write("/var/lib/wsl-care/" + WslcStateStore.FileName, text);

        new WslcStateStore(sandbox.Paths, sandbox.Files).Read().Problem.Should().NotBeEmpty();
    }

    [Fact]
    [Critical]
    public void The_state_survives_its_file()
    {
        using var sandbox = new LinuxSandbox("wslc-state");
        var store = new WslcStateStore(sandbox.Paths, sandbox.Files);
        var state = WslcState.Empty.Observe(Only(_world.Container(1, 3, mounts: [new WslcMount("models", "/m", true)])) with { Images = [_world.Image(2, 4)], Layers = _world.Layers }, WslcWorld.Now, Keep)
            .WithFirstLooks(["A27:models"], ["A27:models"], "A27:", WslcWorld.Now) with
        { Wake = new WslcWake(WslcWorld.Now, "run-1"), Disk = new WslcDiskSample(WslcWorld.Now, 10, 1, 2, [new WslcVolumeSize("models", 5)]) };

        store.Write(state).Should().BeEmpty();

        store.Read().State.Should().BeEquivalentTo(state);
    }

    [Fact]
    [Critical]
    public void A_volume_that_leaves_the_list_and_comes_back_starts_its_week_again()
    {
        string[] both = ["A27:models", "A27:cache"];
        var first = WslcState.Empty.WithFirstLooks(both, both, "A27:", WslcWorld.Ago(20));
        var without = first.WithFirstLooks([], ["A27:cache"], "A27:", WslcWorld.Ago(10));
        var back = without.WithFirstLooks(both, both, "A27:", WslcWorld.Now);

        back.FirstLook("A27:cache", WslcWorld.Now).Should().Be(WslcWorld.Ago(20));
        back.FirstLook("A27:models", WslcWorld.Now).Should().Be(WslcWorld.Now);
    }
}
