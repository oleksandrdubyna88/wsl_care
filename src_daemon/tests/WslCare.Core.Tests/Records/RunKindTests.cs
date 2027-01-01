using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Actions.Engine;
using WslCare.Core.History;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Records;

/// <summary>
/// Plan §15o: a run's <c>kind</c> on the history line and in <c>running.json</c> — written by every writer that knows it, read
/// back by one rule — and <c>actions</c> holding per-action results only. The wire of every full-check ending is
/// <c>Cli.Tests/FullCheckLineTests</c>; these are the act's half, the older files, the reading side and <c>logs</c>.
/// </summary>
public sealed class RunKindTests : IDisposable
{
    private static readonly DateTimeOffset Now = FixedTimeProvider.DefaultNow;

    private readonly SandboxHost _sandbox = new("run-kind");

    public void Dispose() => _sandbox.Dispose();

    private IReadOnlyList<RunRecord> History() => RunHistory.Read(_sandbox.Paths, _sandbox.Files).Records;

    private static RunningFile Running(IReadOnlyList<string> actions, string current, RunTrigger trigger, RunKind? kind, int pid = 4321) =>
        new(1, RunId.New(Now.AddMinutes(-9), pid), trigger, actions, current, pid, Now.AddMinutes(-10), Now.AddMinutes(-9), Now.AddMinutes(-5), kind);

    // ---------- the sweep of a dead holder ----------

    public static TheoryData<string, string[], string, RunTrigger, RunKind?, RunKind?, string[]> DeadHolders => new()
    {
        { "a full check measuring", ["collect"], "collect", RunTrigger.Manual, RunKind.Collect, RunKind.Collect, [] },
        { "the timer's pass", ["A5", "A10"], "A10", RunTrigger.Timer, RunKind.Collect, RunKind.Collect, ["A5", "A10"] },
        { "an act --timer of the same ids", ["A5", "A10"], "A10", RunTrigger.Timer, RunKind.Act, RunKind.Act, ["A5", "A10"] },
        { "an older full check measuring", ["collect"], "collect", RunTrigger.Manual, null, RunKind.Collect, [] },
        { "an older act", ["A10"], "A10", RunTrigger.Manual, null, null, ["A10"] },
    };

    [Theory]
    [Additional]
    [MemberData(nameof(DeadHolders))]
    public void A_dead_holder_s_line_takes_its_kind_and_lists_only_actions(string what, string[] actions, string current, RunTrigger trigger, RunKind? kind, RunKind? expected, string[] rows)
    {
        var dead = Running(actions, current, trigger, kind);
        Directory.CreateDirectory(_sandbox.Paths.StateDirectory);
        File.WriteAllText(RunningState.File(_sandbox.Paths), JsonSerializer.Serialize(dead, WslCareJsonContext.Default.RunningFile));

        RunningSweep.Apply(_sandbox.Paths, _sandbox.Files, new FakeProcessTable(), Now, RunningReadRetry.Default, RunId.New(Now, 1), 1).Should().BeOfType<RunningSweep.Clear>(what);

        var line = History().Should().ContainSingle(what).Subject;
        line.Kind.Should().Be((RecordedKind)expected, what);
        line.Actions.Select(a => a.Id).Should().Equal(rows, what);
        line.Actions.Select(a => a.Status).Should().AllBe(ActionStatus.Interrupted, what);
    }

    // The reconcile's reading of a detail's kind (§15o review G1, PR #16 retro G0) is RunKindDowngradeTests', over raw fixtures:
    // a typed RunDetailHead cannot write an explicit null, an integer or a missing member on purpose.

    // ---------- reading ----------

    [Fact]
    [Critical]
    public void A_line_written_before_kind_still_parses_and_answers_no_kind()
    {
        Append("""{"schemaVersion":1,"runId":"20261002T120000Z-5","trigger":"manual","startedAt":"2026-10-02T12:00:00+00:00","endedAt":"2026-10-02T12:01:00+00:00","outcome":"completed","actions":[]}""");

        var read = RunHistory.Read(_sandbox.Paths, _sandbox.Files);

        read.Unparseable.Should().Be(0);
        read.Records.Single().Kind.IsAbsent.Should().BeTrue();
        RunLogs.Runs(new LocalRunRecords(_sandbox.Paths, _sandbox.Files), Period()).Runs.Single().Kind.Should().BeNull("absent, never guessed");
    }

    private void Append(string json)
    {
        Directory.CreateDirectory(_sandbox.Paths.StateDirectory);
        File.AppendAllText(RunRecordWriter.HistoryFileIn(_sandbox.Paths), json + "\n");
    }

    private static LogPeriod Period() => ((PeriodParse.Parsed)LogPeriod.Parse("2026-10-02", Now)).Period;
}
