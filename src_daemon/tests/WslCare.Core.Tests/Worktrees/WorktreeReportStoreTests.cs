using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Worktrees;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Worktrees;

/// <summary>
/// E19.S3 (PLAN_disk_hygiene_windows.md §3.3 "The report"): <c>worktrees.json</c> under the state directory — written atomically through
/// the deletion policy's scope (a reader sees the old file or the new, never half), read back with a reason when it cannot be, and the
/// temp file a killed scan left beside it removed at the next start — that file only, and only a stale one.
/// </summary>
public sealed class WorktreeReportStoreTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly ToDeleteRoot _root = new("report-store");

    private readonly IHostPaths _paths;

    private readonly PhysicalFileSystem _files;

    public WorktreeReportStoreTests()
    {
        _paths = HostPaths.ForThisMachine(_root.Path);
        _files = new PhysicalFileSystem(_paths) { TrustedStateOwner = RegularFiles.EffectiveUid(), OwnersAreThisProcess = true };
    }

    public void Dispose() => _root.Dispose();

    private WorktreeReportStore Store() => new(_paths, _files);

    private string Temp(string suffix) => Path.Combine(_paths.StateDirectory, $"worktrees.json.{suffix}.tmp");

    /// <summary>E19.S3 Fable review, recommended 4: a file that parses but lacks what the status reads (a hand-made or damaged one) is
    /// unreadable with a reason — it must not make status throw.</summary>
    [Theory]
    [Critical]
    [InlineData("""{"schemaVersion":1}""")]
    [InlineData("""{"schemaVersion":1,"roots":[null],"top":[],"reclaimable":{"available":false,"reason":"x"}}""")]
    [InlineData("""{"schemaVersion":1,"roots":[{"path":"D:\\w"}],"top":[],"reclaimable":{"available":false,"reason":"x"}}""")]
    [InlineData("""{"schemaVersion":1,"roots":[],"reclaimable":null}""")]
    public void A_report_missing_what_the_status_reads_is_unreadable_not_a_crash(string json)
    {
        Directory.CreateDirectory(_paths.StateDirectory);
        File.WriteAllText(Path.Combine(_paths.StateDirectory, "worktrees.json"), json);

        var read = Store().Read();

        read.Should().BeOfType<Reading<WorktreeReport>.Unavailable>().Which.Reason.Should().Contain("not a worktree report");
    }

    [Fact]
    [Additional]
    public void A_killed_scans_temp_file_is_removed_at_the_next_start()
    {
        Directory.CreateDirectory(_paths.StateDirectory);
        var stale = Temp(new string('a', 32));
        var young = Temp(new string('b', 32));
        var notOurs = Temp("not-a-guid");
        var other = Path.Combine(_paths.StateDirectory, "volume-seen.json." + new string('c', 32) + ".tmp");
        var report = Path.Combine(_paths.StateDirectory, "worktrees.json");
        foreach (var path in new[] { stale, young, notOurs, other, report })
        {
            File.WriteAllText(path, "x");
        }

        File.SetLastWriteTimeUtc(stale, (Now - TimeSpan.FromHours(3)).UtcDateTime);
        File.SetLastWriteTimeUtc(young, (Now - TimeSpan.FromSeconds(5)).UtcDateTime);
        File.SetLastWriteTimeUtc(notOurs, (Now - TimeSpan.FromHours(3)).UtcDateTime);
        File.SetLastWriteTimeUtc(other, (Now - TimeSpan.FromHours(3)).UtcDateTime);

        var removed = Store().SweepStaleTemp(Now, TimeSpan.FromHours(1));

        removed.Should().Be(1);
        File.Exists(stale).Should().BeFalse();
        File.Exists(young).Should().BeTrue("a scan that is writing right now owns it");
        File.Exists(notOurs).Should().BeTrue("only the temp name the atomic write makes: worktrees.json.<32 hex>.tmp");
        File.Exists(other).Should().BeTrue("another file's temp is not ours");
        File.Exists(report).Should().BeTrue("the report itself is never touched");
    }
}
