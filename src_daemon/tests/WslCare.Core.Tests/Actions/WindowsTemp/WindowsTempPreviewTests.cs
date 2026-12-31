using FluentAssertions;

using WslCare.Core.Actions.Engine;
using WslCare.Core.Actions.WindowsTemp;
using WslCare.Core.Records;

namespace WslCare.Core.Tests.Actions.WindowsTemp;

/// <summary>
/// WR-T2 (PLAN_windows_runner.md §3.12 "In the panel", the coai plan round 4663beda finding 3): <c>tasks preview cleanup</c>'s report built
/// from the SAME plan as the engine's preview, over an in-memory <c>%TEMP%</c> - it asks for no delete, leaves the cursor where it was,
/// writes nothing, goes through the same guards and bounds the exact paths it lists.
/// </summary>
public sealed class WindowsTempPreviewTests : IDisposable
{
    private static readonly DateTimeOffset Old = TempWorld.Now.AddDays(-10);

    private static readonly DryRunPeek NotStarted = new(true, true, DryWeek.NotStarted, null, "a test says so");

    private readonly TempWorld _world = new();

    public void Dispose() => _world.Dispose();

    private TempPreviewReport Report(string userConfig = "{}", RunTrigger trigger = RunTrigger.Cli)
    {
        var context = _world.Context(userConfig, trigger: trigger);
        return TempPreviews.Report(context, TempSettings.From(context.Config), NotStarted, TestContext.Current.CancellationToken);
    }

    [Fact]
    [Additional]
    public void The_preview_asks_for_no_delete_and_leaves_the_cursor_where_it_was()
    {
        _world.Dir("coai-a", Old).File(@"coai-a\f", Old).Dir("coai-b", Old).File(@"coai-b\f", Old).Dir("sometool-old", Old).File(@"sometool-old\f", Old).Dir("claude", Old).File(@"claude\log", Old);
        var planted = TempCursor.Fresh with { Last = "coai-a", PassStarted = Old, PassDecided = 4 };
        _world.WriteCursor(planted);
        var writes = _world.Writes.Count;

        var report = Report();

        _world.DeleteAsked.Should().BeEmpty("a preview deletes nothing");
        _world.Cursor().Should().Be(planted, "and moves nothing");
        report.Pass.Last.Should().Be("coai-a", "the cursor is said, not moved");
        _world.Writes.Count.Should().Be(writes, "a preview writes no cursor, no stamp, no state directory");
        report.Counts.Eligible.Should().Be(2, "coai-b is after the cursor, and coai-a is reached after the wrap");
    }
}
