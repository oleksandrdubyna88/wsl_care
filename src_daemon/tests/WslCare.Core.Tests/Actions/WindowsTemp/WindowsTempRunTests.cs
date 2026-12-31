using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.WindowsTemp;

namespace WslCare.Core.Tests.Actions.WindowsTemp;

/// <summary>
/// WR-T1 (PLAN_windows_runner.md §3.12, §6): what A23 does with what it selected — the re-validated delete, the walk that never
/// follows a link, the cursor, and recovery after a kill. Over an in-memory <c>%TEMP%</c>.
/// </summary>
public sealed class WindowsTempRunTests : IDisposable
{
    private static readonly DateTimeOffset Old = TempWorld.Now.AddDays(-10);
    private static readonly DateTimeOffset Fresh = TempWorld.Now.AddDays(-1);

    private readonly TempWorld _world = new();

    public void Dispose() => _world.Dispose();

    private static WindowsTempAction Action(Func<TempSettings, TempSettings>? change = null) =>
        new(c => change is null ? TempSettings.From(c.Config) : change(TempSettings.From(c.Config)));

    private async Task<(ActionPreview Preview, ActionRun Run)> Both(WindowsTempAction? action = null, Action<ActionPreview>? between = null)
    {
        var a = action ?? Action();
        var context = _world.Context();
        var preview = await a.PreviewAsync(context, _world.Commands(a, context), TestContext.Current.CancellationToken);
        between?.Invoke(preview);
        var run = await a.RunAsync(context, preview, _world.Commands(a, context), TestContext.Current.CancellationToken);
        return (preview, run);
    }

    [Fact]
    [Critical]
    public async Task An_eligible_tree_is_deleted_through_the_policy_and_counted()
    {
        _world.Dir(@"coai-a\sub", Old).File(@"coai-a\sub\f", Old, 300).File(@"coai-a\g", Old, 200);
        _world.Dir("coai-young", Fresh).File(@"coai-young\f", Fresh);

        var (_, run) = await Both();

        run.Succeeded.Should().BeTrue();
        run.Count.Should().Be(1);
        run.FreedBytes.Should().Be(500);
        _world.Exists("coai-a").Should().BeFalse();
        _world.Exists("coai-young").Should().BeTrue();
        run.Removed.Select(r => r.Name).Should().Equal(_world.Full("coai-a"));
    }

    [Fact]
    [Critical]
    public async Task The_candidate_is_revalidated_just_before_the_delete()
    {
        _world.Dir("coai-a", Old).File(@"coai-a\f", Old);

        var (preview, run) = await Both(between: _ => _world.File(@"coai-a\written-since.txt", Fresh));

        preview.Count.Should().Be(1, "it was eligible when previewed");
        run.Count.Should().Be(0);
        _world.Exists("coai-a").Should().BeTrue();
        _world.DeleteAsked.Should().BeEmpty("the re-validation came before the first delete");
        run.NotRemoved.Should().ContainSingle().Which.Note.Should().Contain("changed");
    }

    [Fact]
    [Critical]
    public async Task A_link_that_appears_during_the_delete_walk_stops_the_candidate()
    {
        _world.Dir("coai-a", Old).File(@"coai-a\a-first.txt", Old).Dir(@"coai-a\sub", Old).File(@"coai-a\sub\inner.txt", Old);
        _world.AfterDelete = deleted =>
        {
            if (deleted.EndsWith("a-first.txt", StringComparison.OrdinalIgnoreCase))
            {
                _world.BecomeLink(@"coai-a\sub");
            }
        };

        var (_, run) = await Both();

        run.Count.Should().Be(0);
        run.NotRemoved.Should().ContainSingle().Which.Note.Should().Contain("a link appeared");
        _world.DeleteAsked.Should().NotContain(p => p.EndsWith("inner.txt", StringComparison.OrdinalIgnoreCase), "nothing beyond the link is touched");
        _world.Exists("coai-a").Should().BeTrue();
    }

    // ---------- the Fable own review ----------

    [Fact]
    [Critical]
    public async Task A_file_that_appears_after_the_last_delete_survives_and_the_folder_is_kept_not_empty()
    {
        _world.Dir("coai-a", Old).File(@"coai-a\f", Old);
        _world.AfterDelete = deleted =>
        {
            if (deleted.EndsWith(@"\f", StringComparison.OrdinalIgnoreCase))
            {
                _world.File(@"coai-a\fresh.txt", Fresh);
            }
        };

        var (_, run) = await Both();

        run.Count.Should().Be(0, "the folder was not empty when it came to be removed");
        _world.Exists(@"coai-a\fresh.txt").Should().BeTrue("the removal is never recursive: what appeared after the listing is not deleted unjudged");
        _world.Exists("coai-a").Should().BeTrue();
        run.Notes.Should().Contain(n => n.Contains("kept in use 1", StringComparison.Ordinal));
    }

    // ---------- recovery after a kill ----------

    private void InProgress(string name, DateTimeOffset newestFile, DateTimeOffset checkpointAt) =>
        _world.WriteCursor(TempCursor.Fresh with { InProgress = new TempCheckpoint(name, newestFile, checkpointAt, TempWorld.Sid) });

    [Fact]
    [Additional]
    public async Task A_file_newer_than_the_checkpoint_retains_the_interrupted_candidate()
    {
        _world.Dir("coai-half", Fresh, created: Old).File(@"coai-half\new.txt", Fresh);
        InProgress("coai-half", Old, TempWorld.Now.AddHours(-1));

        var (preview, run) = await Both();

        preview.Count.Should().Be(0);
        run.Count.Should().Be(0);
        _world.Exists("coai-half").Should().BeTrue();
        _world.Cursor().InProgress.IsNone.Should().BeTrue("the marker is cleared once the candidate is decided");
    }
}
