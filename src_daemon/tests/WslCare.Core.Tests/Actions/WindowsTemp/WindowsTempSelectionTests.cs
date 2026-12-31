using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.WindowsTemp;

namespace WslCare.Core.Tests.Actions.WindowsTemp;

/// <summary>
/// WR-T1 (PLAN_windows_runner.md §3.12, §6): what A23 selects — over an in-memory <c>%TEMP%</c>. Nothing here is the real folder.
/// </summary>
public sealed class WindowsTempSelectionTests : IDisposable
{
    private static readonly DateTimeOffset Old = TempWorld.Now.AddDays(-10);
    private static readonly DateTimeOffset Fresh = TempWorld.Now.AddDays(-1);

    private readonly TempWorld _world = new();

    public void Dispose() => _world.Dispose();

    /// <summary>The action under the product's settings, or with an allow-list the CONFIGURATION would refuse (<c>*</c>) — what proves
    /// a guard does not rest on the key's validation.</summary>
    private static WindowsTempAction Action(Func<TempSettings, TempSettings>? change = null) =>
        new(c => change is null ? TempSettings.From(c.Config) : change(TempSettings.From(c.Config)));

    private async Task<ActionPreview> Preview(WindowsTempAction? action = null, ActionContext? context = null)
    {
        var a = action ?? Action();
        var c = context ?? _world.Context();
        return await a.PreviewAsync(c, _world.Commands(a, c), CancellationToken.None);
    }

    private static long Fact(ActionPreview preview, string name) => preview.Facts.GetValueOrDefault(name);

    [Fact]
    [Critical]
    public async Task Nothing_under_temp_claude_is_ever_selected_whatever_the_allow_list()
    {
        _world.Dir(@"claude\session\deep", Old).File(@"claude\session\deep\log.txt", Old);
        var everything = Action(s => s with { AllowGlobs = ["*"] });
        var context = _world.Context();

        var preview = await everything.PreviewAsync(context, _world.Commands(everything, context), CancellationToken.None);
        var run = await everything.RunAsync(context, preview, _world.Commands(everything, context), CancellationToken.None);

        Fact(preview, TempFacts.Eligible).Should().Be(0, "claude is excluded whatever the allow-list says");
        Fact(preview, TempFacts.Excluded).Should().Be(1);
        run.Count.Should().Be(0);
        _world.Exists(@"claude\session\deep\log.txt").Should().BeTrue();
        _world.DeleteAsked.Should().BeEmpty("not even a delete was asked for");
        _world.Listed.Should().NotContain(p => p.Contains("claude", StringComparison.OrdinalIgnoreCase) && !p.EndsWith("Temp", StringComparison.OrdinalIgnoreCase), "the guard comes before any traversal");
    }

    [Fact]
    [Critical]
    public async Task An_entry_of_another_owner_is_excluded()
    {
        _world.Dir("coai-theirs", Old, owner: TempWorld.OtherSid).File(@"coai-theirs\f", Old, owner: TempWorld.OtherSid);

        var preview = await Preview();

        Fact(preview, TempFacts.Eligible).Should().Be(0);
        Fact(preview, TempFacts.Excluded).Should().Be(1);
    }

    [Fact]
    [Critical]
    public async Task A_tree_holding_a_reparse_point_is_retained_and_never_followed()
    {
        _world.Dir(@"coai-a\sub", Old).File(@"coai-a\sub\f", Old).Link(@"coai-a\sub\junction", Old);

        var preview = await Preview();

        Fact(preview, TempFacts.Eligible).Should().Be(0);
        Fact(preview, TempFacts.Unknown).Should().Be(1, "a tree that holds a reparse point is retained as unknown");
        _world.Listed.Should().NotContain(p => p.EndsWith("junction", StringComparison.OrdinalIgnoreCase), "the walk never enters a reparse point");
    }

    [Fact]
    [Critical]
    public async Task An_old_parent_with_a_fresh_nested_file_is_retained()
    {
        _world.Dir("coai-a", Old).Dir(@"coai-a\sub", Old).File(@"coai-a\sub\fresh.txt", Fresh);

        var preview = await Preview();

        Fact(preview, TempFacts.Eligible).Should().Be(0);
        Fact(preview, TempFacts.Young).Should().Be(1, "the NEWEST descendant decides the age, not the folder's own time");
    }

    [Fact]
    [Critical]
    public async Task A_tree_scanned_past_its_budget_is_unknown_and_retained()
    {
        _world.Dir("coai-big", Old);
        for (var i = 0; i < 10; i++)
        {
            _world.File($@"coai-big\f{i}", Old);
        }

        var preview = await Preview(Action(s => s with { ScanMaxNodes = 5 }));

        Fact(preview, TempFacts.Eligible).Should().Be(0);
        Fact(preview, TempFacts.Unknown).Should().Be(1, "a tree not scanned to its end within the budget is unknown, retained");
    }

    [Fact]
    [Critical]
    public async Task An_old_folder_outside_the_allow_list_is_previewed_as_would_be_eligible_and_never_deleted()
    {
        _world.Dir("sometool-1", Old).File(@"sometool-1\f", Old, 500);
        var action = Action();
        var context = _world.Context();

        var preview = await action.PreviewAsync(context, _world.Commands(action, context), CancellationToken.None);
        var run = await action.RunAsync(context, preview, _world.Commands(action, context), CancellationToken.None);

        Fact(preview, TempFacts.WouldBeEligible).Should().Be(1);
        Fact(preview, TempFacts.Eligible).Should().Be(0);
        preview.Facts.Keys.Should().Contain(k => k.StartsWith(TempFacts.GroupPrefix, StringComparison.Ordinal) && k.Contains("sometool-*", StringComparison.Ordinal));
        run.Count.Should().Be(0);
        _world.Exists("sometool-1").Should().BeTrue();
        _world.DeleteAsked.Should().BeEmpty();
    }

    [Fact]
    [Critical]
    public async Task A_file_with_an_old_write_time_but_a_fresh_creation_time_is_young()
    {
        _world.Dir("coai-a", Old).File(@"coai-a\copied.txt", Old, created: Fresh);
        _world.Dir("coai-b", Old, created: Fresh).File(@"coai-b\f", Old, created: Old);
        _world.Dir("coai-c", Old).Dir(@"coai-c\sub", Old, created: Fresh).File(@"coai-c\sub\f", Old, created: Old);

        var preview = await Preview();

        Fact(preview, TempFacts.Eligible).Should().Be(0, "age is the later of a write time and a creation time, files and folders alike");
        Fact(preview, TempFacts.Young).Should().Be(3);
    }

    [Theory]
    [Critical]
    [InlineData(@"coai-a\sub\.git")]
    [InlineData(@"coai-a\x\y\.GIT")]
    public async Task A_git_marker_at_any_depth_retains_the_tree_whatever_its_case(string marker)
    {
        _world.Dir("coai-a", Old).Dir(marker, Old).File(marker + @"\HEAD", Old);

        var preview = await Preview();

        Fact(preview, TempFacts.Eligible).Should().Be(0);
        Fact(preview, TempFacts.Excluded).Should().Be(1);
        preview.What.Should().Contain("git working folder");
    }
}
