using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.WslContainers;
using WslCare.Core.Records;
using WslCare.Core.WslContainers;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.WslContainers;

/// <summary>A26 and a person: an image whose later uses are not known is theirs to choose, and the timer's to keep.</summary>
public sealed class WslcImageChoiceTests : IDisposable
{
    private readonly LinuxSandbox _sandbox = new("wslc-images");
    private readonly WslcWorld _world = new();
    private readonly WslcImageRemoval _action = new();

    public void Dispose() => _sandbox.Dispose();

    private Task<ActionPreview> Shown(string config = WslcWorld.Options) => Look(_world.Context(_sandbox, config, RunTrigger.Manual, runId: string.Empty));

    private Task<ActionPreview> Look(ActionContext context) => _action.PreviewAsync(context, _world.Commands(_action, context), CancellationToken.None);

    /// <summary>A run with <paramref name="keys"/>, of a person unless it is the timer's.</summary>
    private async Task<(ActionPreview Preview, ActionRun Run)> Clean(IEnumerable<string>? keys, RunTrigger trigger = RunTrigger.Manual, Action? between = null)
    {
        var context = _world.Context(_sandbox, trigger: trigger) with { ShownVolumes = keys is null ? ShownList.None : ShownList.Of(keys) };
        var commands = _world.Commands(_action, context);
        var preview = await _action.PreviewAsync(context, commands, CancellationToken.None);
        between?.Invoke();
        return (preview, await _action.RunAsync(context, preview, commands, CancellationToken.None));
    }

    [Theory]
    [Critical]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_timer_leaves_an_image_that_was_not_watched_for_long_enough(bool unseenUse)
    {
        if (unseenUse)
        {
            WslcWorld.WeekOver(_sandbox, "A26");
        }

        _world.Image(1, 60);

        (await Clean(null, RunTrigger.Timer)).Preview.Skip.Should().Contain("1 not watched for long enough");
        _world.Images.Should().HaveCount(1);
    }

    [Fact]
    [Critical]
    public async Task A_person_is_told_what_is_not_known_and_removes_exactly_the_images_of_the_list()
    {
        _world.Image(1, 60);
        _world.Image(2, 70);

        var shown = await Shown();
        var (_, run) = await Clean([shown.Images!.Images.Single(i => i.Name == "example/app-1:1").Key]);

        shown.Images.Images.Select(i => (i.Name, i.Bytes, i.LastKnownUse, i.Watched)).Should().Equal(
            ("example/app-2:1", 2_000_000_000L, WslcWorld.Ago(70), false), ("example/app-1:1", 1_000_000_000L, WslcWorld.Ago(60), false));
        shown.Images.Warning.Should().Contain("does not know whether 2 of these 2 image(s) were used in the last 30 days").And.Contain("must be downloaded again");
        shown.Targets[0].Note.Should().Contain("not known whether it was used after");
        _world.Images.Select(i => i.Names[0]).Should().Equal("example/app-2:1");
        run.Count.Should().Be(1);
        run.Notes.Should().ContainSingle().Which.Should().Contain("chosen by a person");
    }

    [Fact]
    [Critical]
    public async Task A_person_without_the_list_removes_no_image_also_none_that_is_known_to_be_unused()
    {
        WslcWorld.WeekOver(_sandbox, "A26");
        _world.Image(1, 60);
        _world.Noticed(_sandbox);
        (await Shown()).Images!.Should().Match<ImageList>(l => l.Warning.Length == 0 && l.Images.Single().Watched);

        (await Clean(null)).Preview.Refusal.Should().Be(WslcImageRemoval.NeedsShownList);

        _world.Images.Should().HaveCount(1);
        _world.Asked.Should().NotContain("wslc-image-remove");
    }

    [Theory]
    [Critical]
    [InlineData("read", true)]
    [InlineData("read", false)]
    [InlineData("older date", true)]
    [InlineData("older date", false)]
    [InlineData("container", true)]
    [InlineData("container", false)]
    [InlineData("name", true)]
    public async Task A_change_after_the_page_was_shown_makes_the_yes_void(string what, bool beforeTheRun)
    {
        _world.Image(1, 60);
        var keys = (await Shown()).Targets.Select(t => t.Key).ToList();
        void Change()
        {
            switch (what)
            {
                case "read": _world.Layers["layer1"] = new LayerUse(WslcWorld.Now, WslcWorld.Ago(400)); break;
                // Still older than the limit: the image may go, but not by this yes.
                case "older date": _world.Layers["layer1"] = new LayerUse(WslcWorld.Ago(50), WslcWorld.Ago(400)); break;
                case "container": _world.Container(1, 0, image: 1); break;
                default: _world.LastImage(i => i with { Names = ["example/app-1:2"] }); break;
            }
        }

        if (beforeTheRun)
        {
            Change();
        }

        var (preview, run) = await Clean(keys, between: beforeTheRun ? null : Change);

        _world.Images.Should().HaveCount(1);
        run.Count.Should().Be(0);
        if (beforeTheRun)
        {
            preview.Facts[WslcAction.ShownNotCandidatesFact].Should().Be(1);
        }
    }

    [Fact]
    [Critical]
    public async Task A_yes_to_an_image_that_was_known_to_be_unused_is_none_to_one_of_which_that_is_not_known_any_more()
    {
        WslcWorld.WeekOver(_sandbox, "A26");
        _world.Image(1, 60);
        _world.Noticed(_sandbox);
        var keys = (await Shown()).Targets.Select(t => t.Key).ToList();
        File.Delete(new WslcStateStore(_sandbox.Paths, _sandbox.Files).File);

        (await Clean(keys)).Run.Count.Should().Be(0);

        _world.Images.Should().HaveCount(1);
    }

    [Fact]
    [Critical]
    public async Task What_blocks_an_image_for_the_timer_for_another_reason_blocks_it_for_a_person_too()
    {
        _world.Image(1, 60);
        _world.LastImage(i => i with { Digests = [] });
        _world.Image(2, 60);
        _world.Container(1, 90, image: 2);
        _world.Image(3, 60);
        _world.LastImage(i => i with { Labels = new Dictionary<string, string> { ["wsl-care.keep"] = "true" } });
        _world.Image(4, 60);
        _world.Layers.Remove("layer4");

        (await Shown()).Count.Should().Be(0);
        (await Shown("""{ "wslContainers": { "removeLocalImages": true } }""")).Count.Should().Be(0, "one that was built here cannot be downloaded again");
    }
}
