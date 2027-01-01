using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Json;
using WslCare.Core.History;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.History;

/// <summary>
/// <c>logs</c> / <c>runs</c> (E3.S3, plan §7.4) over a SEEDED history: UTC day boundaries (23:59:59 belongs to yesterday,
/// 00:00:00 to today), sums per action and in total, runs with and without a cleanup, dry runs apart with what they would
/// have freed, timer / button / terminal counts, the run that freed the most and the least, each metric's max and min with
/// its time, every cleanup with the objects its detail lists (an <c>act</c> detail and a full run's timer pass), a lost
/// detail, an unparseable line, and the period parser.
/// </summary>
public sealed class RunLogsTests : IDisposable
{
    private static readonly DateTimeOffset Now = FixedTimeProvider.DefaultNow;
    private static readonly DateTimeOffset Today = new(2026, 10, 2, 0, 0, 0, TimeSpan.Zero);

    private readonly SandboxHost _sandbox = new("logs");

    public RunLogsTests()
    {
        // Yesterday's last second: a button's A4, three volumes, its act detail.
        Act(Today.AddSeconds(-1), RunTrigger.Manual, Removed("A4", 3_000, ("volume", "aaa", 1_000L), ("volume", "bbb", 1_000L), ("volume", "ccc", 1_000L)));

        // Today 00:00:00 — the timer, in its dry-run week: A10 would free 500.
        Line(Today, RunTrigger.Timer, dryRun: true, memAvailable: 20.0, swap: 1_000, actions: [new ActionRecord("A10", 4, 0) { Status = ActionStatus.DryRun, WouldFreeBytes = 500 }, new ActionRecord("A5", 0, 0) { Status = ActionStatus.Skipped }]);

        // 04:00 — the timer ran A10 (a full run with its timer pass in the detail).
        TimerPassRun(Today.AddHours(4), memAvailable: 35.5, swap: 3_000, Removed("A10", 200, ("journal file", "/var/log/journal/x/system@1.journal", 120L), ("journal file", "/var/log/journal/x/system@2.journal", 80L)));

        // 08:00 — a terminal's A5 that found nothing: a run WITHOUT a cleanup.
        Line(Today.AddHours(8), RunTrigger.Cli, dryRun: false, actions: [new ActionRecord("A5", 0, 0) { Status = ActionStatus.Ran }]);

        // 10:00 — a button's A4 whose detail is gone.
        Line(Today.AddHours(10), RunTrigger.Manual, dryRun: false, detail: "runs/2026-10-02/20261002T100000Z-5.json", actions: [new ActionRecord("A4", 1, 9_000) { Status = ActionStatus.Ran }]);

        // Two weeks ago.
        Line(new DateTimeOffset(2026, 9, 20, 6, 0, 0, TimeSpan.Zero), RunTrigger.Timer, dryRun: false, memAvailable: 50, actions: [new ActionRecord("A7", 1, 70_000) { Status = ActionStatus.Ran }]);
    }

    public void Dispose() => _sandbox.Dispose();

    private static LogPeriod Period(string text) => ((PeriodParse.Parsed)LogPeriod.Parse(text, Now)).Period;

    private static ActionOutcome Removed(string id, long freed, params (string Kind, string Name, long Bytes)[] items) =>
        new(id, $"{id} summary", ActionStatus.Ran, "ran", null, new ActionRun(items.Length, freed, "measured", null, null, [.. items.Select(i => new ActionItem(i.Kind, i.Name, i.Bytes))], [], string.Empty)
        {
            NotRemoved = [new ActionItem("volume", "ddd", 5, "in use since the preview")],
            Notes = ["a note"],
        });

    private void Line(DateTimeOffset at, RunTrigger trigger, bool dryRun, IReadOnlyList<ActionRecord> actions, double? memAvailable = null, long? swap = null, string? detail = null) =>
        new RunRecordWriter(_sandbox.Paths, _sandbox.Files).Append(new RunRecord(1, RunId.New(at, 5), trigger, at, at.AddMinutes(1), RunOutcome.Completed, actions, null)
        {
            DryRun = dryRun,
            Detail = detail,
            Metrics = memAvailable is null ? null : new RunMetrics(memAvailable, null, null, swap, 13.0, null, null),
        });

    private void Act(DateTimeOffset at, RunTrigger trigger, ActionOutcome outcome)
    {
        var id = RunId.New(at, 5);
        var detail = new ActRunDetail(1, id, trigger, at, at, false, "act", RunOutcome.Completed, "wsl", "a button never dry-runs", new TargetUserReport(true, "me", "/home/me", "test"), [outcome], []);
        RunDetailStore.Write(_sandbox.Paths, _sandbox.Files, id, JsonSerializer.SerializeToUtf8Bytes(detail, WslCareJsonContext.Default.ActRunDetail));
        Line(at, trigger, dryRun: false, detail: RunDetailStore.RelativePath(id), actions: [ActionRecords.Of(outcome)]);
    }

    private void TimerPassRun(DateTimeOffset at, double memAvailable, long swap, ActionOutcome outcome)
    {
        var id = RunId.New(at, 5);
        var pass = new TimerPass(true, string.Empty, false, "the week has passed", null, [outcome], [], RunOutcome.Completed);
        RunDetailStore.Write(_sandbox.Paths, _sandbox.Files, id, JsonSerializer.SerializeToUtf8Bytes(new TimerPassView(pass), WslCareJsonContext.Default.TimerPassView));
        Line(at, RunTrigger.Timer, dryRun: false, memAvailable: memAvailable, swap: swap, detail: RunDetailStore.RelativePath(id), actions: [ActionRecords.Of(outcome)]);
    }

    [Fact]
    [Additional]
    public void Today_counts_from_00_00_00_utc_and_sums_runs_with_and_without_a_cleanup_dry_runs_apart()
    {
        var logs = RunLogs.Logs(new LocalRunRecords(_sandbox.Paths, _sandbox.Files), Period("today"), action: null);

        logs.Period.Should().Be(new PeriodReport("today", "2026-10-02", "2026-10-02"));
        logs.Runs.Should().Be(new RunCounts(Total: 4, WithCleanup: 2, WithoutCleanup: 2, DryRun: 1, WouldFreeBytes: 500, Timer: 2, Manual: 1, Cli: 1, Failed: 0, Interrupted: 0));
        logs.FreedBytes.Should().Be(9_200);
        logs.ObjectsRemoved.Should().Be(3, "A10 removed 2, A4 1, A5 none");
        logs.PerAction.Select(t => $"{t.Id}:{t.Runs}:{t.Count}:{t.FreedBytes}:{t.DryRuns}:{t.WouldFreeBytes}").Should().Equal("A5:1:0:0:0:0", "A4:1:1:9000:0:0", "A10:1:2:200:1:500");
        logs.MostFreed.Should().Be(new RunExtreme(RunId.New(Today.AddHours(10), 5).Text, Today.AddHours(10), 9_000));
        logs.LeastFreed.Should().Be(new RunExtreme(RunId.New(Today.AddHours(4), 5).Text, Today.AddHours(4), 200));
    }

    [Fact]
    [Critical]
    public void Each_cleanup_lists_what_its_detail_says_was_removed_and_a_lost_detail_says_so()
    {
        var cleanups = RunLogs.Logs(new LocalRunRecords(_sandbox.Paths, _sandbox.Files), Period("today"), action: null, detail: true).Cleanups;

        cleanups.Select(c => $"{c.Action}:{c.DetailState}").Should().Equal("A10:present", "A4:lost");
        cleanups[0].Removed.Select(r => r.Name).Should().Equal("/var/log/journal/x/system@1.journal", "/var/log/journal/x/system@2.journal");
        cleanups[0].NotRemoved.Should().ContainSingle(n => n.Note == "in use since the preview");
        cleanups[0].FreedBasis.Should().Be("measured");
        cleanups[1].Should().Match<CleanupDetail>(c => c.Count == 1 && c.FreedBytes == 9_000 && c.Removed.Count == 0, "the history line still counts it");
    }

    [Fact]
    [Critical]
    public void A_failed_actions_real_deletions_are_counted_and_its_failure_is_shown_beside_the_figures()
    {
        // A4 removed 386 of 387 volumes and could not confirm one: the action FAILED, and the 386 are gone all the same.
        var at = new DateTimeOffset(2026, 9, 26, 9, 0, 0, TimeSpan.Zero);
        const string failure = "eeee: \"something Docker said\"";
        var outcome = new ActionOutcome("A4", "A4 summary", ActionStatus.Failed, failure, null, new ActionRun(386, 59_000_000_000, "measured", null, null, [new ActionItem("volume", "aaaa", 59_000_000_000)], [], failure)
        {
            NotRemoved = [new ActionItem("volume", "eeee", 1, "not confirmed: something Docker said")],
        });
        Act(at, RunTrigger.Manual, outcome);

        var logs = RunLogs.Logs(new LocalRunRecords(_sandbox.Paths, _sandbox.Files), Period("2026-09-26"), action: null, detail: true);

        logs.FreedBytes.Should().Be(59_000_000_000, "what a failed action measurably removed was removed");
        logs.ObjectsRemoved.Should().Be(386);
        logs.Runs.WithCleanup.Should().Be(1);
        logs.PerAction.Single().Should().Match<ActionTotal>(t => t.Count == 386 && t.FreedBytes == 59_000_000_000 && t.Failed == 1);
        logs.Cleanups.Single().Should().Match<CleanupDetail>(c => c.Status == ActionStatus.Failed && c.Count == 386 && c.Failure == failure);
        RunLogs.Runs(new LocalRunRecords(_sandbox.Paths, _sandbox.Files), Period("2026-09-26")).Runs.Single().Actions.Single().Failure.Should().Be(failure);
    }

    // ---------- E6.S0: the instant range (§15j M7) and RunLine.metrics ----------

    private static LogPeriod Instants(string from, string to) => LogPeriod.ParseInstants(from, to).Should().BeOfType<PeriodParse.Parsed>().Subject.Period;

    /// <summary>The LOCAL day 2026-10-02 at UTC+03:00 runs from 2026-10-01T21:00Z to 2026-10-02T21:00Z — it crosses UTC
    /// midnight, so it holds yesterday's 23:59:59 button run and today's runs up to 08:00, and none of the UTC-day answers can
    /// say that.</summary>
    [Fact]
    [Additional]
    public void A_local_day_sent_as_two_instants_crosses_utc_midnight_and_holds_exactly_the_runs_that_started_inside_it()
    {
        var period = Instants("2026-10-02T00:00:00+03:00", "2026-10-03T00:00:00+03:00");

        var runs = RunLogs.Runs(new LocalRunRecords(_sandbox.Paths, _sandbox.Files), period);

        runs.Runs.Select(r => r.StartedAt).Should().Equal(Today.AddSeconds(-1), Today, Today.AddHours(4), Today.AddHours(8), Today.AddHours(10));
        runs.Period.Label.Should().Be(LogPeriod.InstantsLabel);
        runs.Period.FromInstant.Should().Be(new DateTimeOffset(2026, 10, 1, 21, 0, 0, TimeSpan.Zero));
        runs.Period.ToInstant.Should().Be(new DateTimeOffset(2026, 10, 2, 21, 0, 0, TimeSpan.Zero));
        runs.Period.FromInstant!.Value.Offset.Should().Be(TimeSpan.Zero, "every instant the answer names is UTC");
        (runs.Period.From, runs.Period.To).Should().Be(("2026-10-01", "2026-10-02"), "the UTC days the instants touch");
        RunLogs.Logs(new LocalRunRecords(_sandbox.Paths, _sandbox.Files), period, action: null).Runs.Total.Should().Be(5);
    }
}
