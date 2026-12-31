using System.Globalization;

using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Mcp;
using WslCare.Core.Tests.Collectors;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Mcp;

/// <summary>
/// Plan §15q E7.S2d: the MCP server instances of the AI agents over a synthetic <c>/proc</c> shaped as measured on 2026-10-06 —
/// the VS Code server's <c>node</c> → the Claude Code extension's native <c>claude</c> → <c>coai-mcp</c> — with the server's run
/// logs per the family contract. Names come from the fixture identity (<c>me</c>), never a real account.
/// </summary>
public sealed class McpServerCollectorTests : IDisposable
{
    private const string Coai = "/home/me/.vscode-server/data/User/globalStorage/remsoftdev.connect-other-ais/coai-mcp";
    private const string Claude = "/home/me/.vscode-server/extensions/anthropic.claude-code-2.1.0-linux-x64/resources/native-binary/claude";
    private const string Logs = "/home/me/.local/share/coai-mcp/logs";
    private const int Hz = 100;

    /// <summary>Five minutes past a UTC midnight, so a window of ten minutes reaches back into yesterday's folder.</summary>
    private static readonly DateTimeOffset Now = new(2026, 10, 3, 0, 5, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Boot = DateTimeOffset.FromUnixTimeSeconds(SyntheticProcTree.BootUnixSeconds);

    private readonly SyntheticProcTree _tree = new SyntheticProcTree().MemInfo(1000, 0);

    public void Dispose() => _tree.Dispose();

    private static long StartTicksFor(TimeSpan age) => (long)((Now - Boot - age).TotalSeconds * Hz);

    /// <summary>node → claude → coai-mcp, the measured shape; the server <paramref name="age"/> old with <paramref name="cpuTicks"/> used.</summary>
    private McpServerCollectorTests Session(int claudePid, int serverPid, TimeSpan age, long cpuTicks = 1000)
    {
        _tree.Process(100, 1, "/a", 10, words: ["/home/me/.vscode-server/bin/abc/node", "--dns-result-order=ipv4first"], startTicks: StartTicksFor(TimeSpan.FromHours(9)))
            .Process(claudePid, 100, "/a", 10, words: [Claude, "--output-format", "stream-json"], startTicks: StartTicksFor(TimeSpan.FromHours(2)))
            .Process(serverPid, claudePid, "/a", 30_000, words: [Coai], startTicks: StartTicksFor(age), cpuTicks: cpuTicks);
        return this;
    }

    private ProcessSnapshot Snapshot() => Snapshot(Now);

    private ProcessSnapshot Snapshot(DateTimeOffset at) =>
        new ProcessCollector(_tree.Files, _tree.Paths, new FixedTimeProvider(at))
            .Read(Reading.Of(new KernelFacts(Hz, 4096)), new ContainerSet([]), CancellationToken.None)
            .Should().BeOfType<Reading<ProcessSnapshot>.Available>().Subject.Value;

    /// <summary>The embedded defaults — what the product runs under with no layer.</summary>
    private static EffectiveConfig Defaults() => Configured();

    /// <summary>An unprivileged status's ledger: this account's own state folder in the sandbox (plan E14 S1).</summary>
    private McpCpuLedgerPlace OwnLedger => McpCpuLedgerPlace.ForStatus(_tree.Paths, root: false);

    private McpSample Sample(Func<TimeSpan, CancellationToken, Task>? wait = null, EffectiveConfig? config = null, IFileSystem? files = null, TimeProvider? clock = null, ProcessSnapshot? snapshot = null, McpCpuLedgerPlace? ledger = null)
    {
        var collector = new McpServerCollector(files ?? _tree.Files, _tree.Paths, clock ?? new FixedTimeProvider(Now), wait ?? ((_, _) => Task.CompletedTask), ledger ?? OwnLedger);
        var result = collector.SampleAsync(Reading.Of(snapshot ?? Snapshot()), config ?? Defaults(), CancellationToken.None).GetAwaiter().GetResult();
        return result.Should().BeOfType<Reading<McpSample>.Available>().Subject.Value;
    }

    private void Log(int pid, DateTimeOffset namedAt, DateTimeOffset lastWrite) =>
        _tree.FileAt(string.Create(CultureInfo.InvariantCulture, $"{Logs}/{namedAt:yyyy-MM-dd}/coai-mcp-{namedAt:HH-mm-ss}-{pid}.log"), lastWrite);

    [Fact]
    [Critical]
    public void An_mcp_server_under_another_host_is_not_an_instance_only_counted()
    {
        _tree.Process(400, 1, "/a", 10, words: ["/usr/bin/bash"], startTicks: StartTicksFor(TimeSpan.FromHours(3)))
            .Process(401, 400, "/a", 10, words: [Coai], startTicks: StartTicksFor(TimeSpan.FromHours(1)));

        var sample = Sample();

        sample.Count.Should().Be(0);
        sample.NotUnderAgent.Should().Be(1);
    }

    [Fact]
    [Critical]
    public void A_server_name_as_an_argument_of_another_program_is_not_an_instance()
    {
        Session(200, 300, TimeSpan.FromHours(1));
        _tree.Process(500, 200, "/a", 10, words: ["/usr/bin/printf", "coai-mcp"], startTicks: StartTicksFor(TimeSpan.FromMinutes(1)));

        Sample().Instances.Select(i => i.Process.Pid).Should().Equal(300);
    }

    [Fact]
    [Additional]
    public void An_unwatched_server_is_not_counted()
    {
        Session(200, 300, TimeSpan.FromHours(1));

        Sample(config: Configured(("mcpServers", "{\"watched\": []}"))).Count.Should().Be(0, "mcpServers.watched lists no server");
        Defaults().TextList(ConfigKeys.McpServers.Watched).Should().Equal(McpServerCatalogue.Names, "every catalogued server is watched by default");
        Sample().Count.Should().Be(1);
    }

    [Fact]
    [Additional]
    public void A_server_that_bursts_every_minute_is_measured_busy_over_the_interval_not_idle_in_a_quiet_second()
    {
        // Measured 2026-10-07 19:40Z (research/2026-10-07_evening_overload.md M1-M3): coai-mcp burned in bursts about once a
        // minute — up to 1.69 cores together in a 5 s slice — while daemon 0.2.0's status read every instance 0 % and idle,
        // because its one 1 s window fell between bursts. Here: a whole core for 10 s of every 60 s (16.7 % on average), the
        // bursts at seconds 30-40 of each minute after the first sample; both samples' own 1 s windows fall in quiet seconds.
        Session(200, 300, TimeSpan.FromHours(1), cpuTicks: 1000);
        Log(300, Now - TimeSpan.FromHours(1), Now - TimeSpan.FromMinutes(15));
        var clock = new ManualTimeProvider(Now) { SteppedTimestamps = true };
        var quiet = Advancing(clock);

        var first = Sample(wait: quiet, clock: clock, snapshot: Snapshot(clock.GetUtcNow())).Instances.Single();
        clock.Advance(TimeSpan.FromSeconds(120));
        _tree.Stat(300, 200, "coai-mcp", 0, StartTicksFor(TimeSpan.FromHours(1)), 1000 + (2 * 10 * Hz));
        var second = Sample(wait: quiet, clock: clock, snapshot: Snapshot(clock.GetUtcNow())).Instances.Single();

        first.Kind.Should().Be(McpKind.Idle, "a first sighting has only the window, and its second was quiet");
        second.CpuPercent.Should().Be(Reading.Of(16.7), "2 bursts × 10 s × 100 ticks over the 120 s since the previous sample: 100 × 20 ÷ 120");
        second.Kind.Should().Be(McpKind.BusyWithoutActivity, "a sixth of a core with no log write for 17 minutes is the measured state, not idle");
    }

    /// <summary>A window that moves <paramref name="clock"/> by its length and changes no tick — a quiet second.</summary>
    private static Func<TimeSpan, CancellationToken, Task> Advancing(ManualTimeProvider clock, List<TimeSpan>? waits = null) => (window, _) =>
    {
        waits?.Add(window);
        clock.Advance(window);
        return Task.CompletedTask;
    };

    /// <summary>Plan E14 S1: a stepped clock, and one sample of pid 300 at its current instant with the ticks <paramref name="cpuTicks"/>.</summary>
    private McpInstance SampleAt(ManualTimeProvider clock, long cpuTicks, List<TimeSpan>? waits = null, IFileSystem? files = null)
    {
        _tree.Stat(300, 200, "coai-mcp", 0, StartTicksFor(TimeSpan.FromHours(1)), cpuTicks);
        return Sample(wait: Advancing(clock, waits), clock: clock, snapshot: Snapshot(clock.GetUtcNow()), files: files).Instances.Single(i => i.Process.Pid == 300);
    }

    private string LedgerFile => _tree.Paths.Rules.Join(_tree.Paths.UserStateDirectory, McpCpuLedger.FileName);

    [Theory]
    [Critical]
    [InlineData("boot")]
    [InlineData("pid")]
    [InlineData("older than the maximum")]
    public void A_baseline_of_another_boot_a_reused_pid_or_older_than_the_maximum_is_not_used(string change)
    {
        Session(200, 300, TimeSpan.FromHours(1), cpuTicks: 1000);
        var clock = new ManualTimeProvider(Now) { SteppedTimestamps = true };
        SampleAt(clock, 1000);
        clock.Advance(change == "older than the maximum" ? TimeSpan.FromMinutes(21) : TimeSpan.FromSeconds(121));
        switch (change)
        {
            case "boot":
                _tree.BootId("6d1c1c5e-0000-4000-8000-000000000002");
                break;
            case "pid":
                // The same pid, another process: started 10 s ago.
                _tree.Process(300, 200, "/a", 30_000, words: [Coai], startTicks: StartTicksFor(TimeSpan.FromHours(1)) + (3600 * Hz), cpuTicks: 5000);
                break;
        }

        var instance = Sample(wait: Advancing(clock), clock: clock, snapshot: Snapshot(clock.GetUtcNow())).Instances.Single();

        instance.CpuBasis.Should().Be(McpCpuBasis.Window, $"a point of {change} is no baseline");
    }

    [Theory]
    [Additional]
    [InlineData("{ not json")]
    [InlineData("{\"schemaVersion\": 1, \"bootId\": \"\", \"entries\": []}")]
    // Own code review, finding 1: JSON that parses but has the wrong shape — a null entry, this instance's entry with no points
    // or a null point, another schema — must read as "no baseline", never crash status and the timer for good.
    [InlineData("{\"schemaVersion\": 1, \"bootId\": \"" + SyntheticProcTree.FirstBootId + "\", \"entries\": [null]}")]
    [InlineData("{\"schemaVersion\": 1, \"bootId\": \"" + SyntheticProcTree.FirstBootId + "\", \"entries\": [{\"pid\": 300, \"startTicks\": START}]}")]
    [InlineData("{\"schemaVersion\": 1, \"bootId\": \"" + SyntheticProcTree.FirstBootId + "\", \"entries\": [{\"pid\": 300, \"startTicks\": START, \"points\": [null]}]}")]
    // The cadence consultation (2026-10-08): a point whose monotonic reading is absurd overflowed the age into an exception.
    [InlineData("{\"schemaVersion\": 1, \"bootId\": \"" + SyntheticProcTree.FirstBootId + "\", \"entries\": [{\"pid\": 300, \"startTicks\": START, \"points\": [{\"cpuTicks\": 1, \"wall\": \"2026-10-03T00:00:00+00:00\", \"monotonicMs\": -1000000000000000}]}]}")]
    [InlineData("{\"schemaVersion\": 1, \"bootId\": \"" + SyntheticProcTree.FirstBootId + "\", \"entries\": [{\"pid\": 300, \"startTicks\": START, \"points\": [{\"cpuTicks\": -5, \"wall\": \"2026-10-03T00:00:00+00:00\", \"monotonicMs\": 1}]}]}")]
    public void An_unreadable_or_malformed_ledger_is_no_baseline_never_a_failed_sample(string content)
    {
        Session(200, 300, TimeSpan.FromHours(1));
        Directory.CreateDirectory(Path.GetDirectoryName(LedgerFile)!);
        File.WriteAllText(LedgerFile, content.Replace("START", StartTicksFor(TimeSpan.FromHours(1)).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));

        var sample = Sample(wait: Burn(300));

        sample.Instances.Single().CpuBasis.Should().Be(McpCpuBasis.Window);
        sample.Baseline.Recorded.Should().BeTrue("the ledger is rewritten from this sample");
    }

    [Fact]
    [Critical]
    public void A_ledger_that_is_a_link_is_not_written_through()
    {
        // The cadence consultation (2026-10-08): the read refused a linked ledger, but the atomic writer resolved the link and
        // replaced its target — a sibling file in the same folder passed the scope check.
        Assert.SkipUnless(OperatingSystem.IsLinux(), "a file link needs no privilege on Linux");
        Session(200, 300, TimeSpan.FromHours(1));
        var folder = Path.GetDirectoryName(LedgerFile)!;
        Directory.CreateDirectory(folder);
        var sentinel = Path.Combine(folder, "sentinel.txt");
        File.WriteAllText(sentinel, "keep me");
        File.CreateSymbolicLink(LedgerFile, sentinel);

        var sample = Sample(wait: Burn(300));

        File.ReadAllText(sentinel).Should().Be("keep me", "the ledger's place is a link, and a link is never written through");
        sample.Baseline.Recorded.Should().BeFalse();
        sample.Baseline.Reason.Should().Contain("link");
    }

    [Fact]
    [Additional]
    public void A_write_sweeps_the_ledgers_own_orphaned_temp_files_and_nothing_else()
    {
        // coai plan round finding 3 (2026-10-08): a status killed between the atomic write's temp file and its rename (the
        // extension's 20 s ceiling) left the temp file for ever — a run that dies must leave a state the next one sweeps.
        Session(200, 300, TimeSpan.FromHours(1));
        var folder = Path.GetDirectoryName(LedgerFile)!;
        Directory.CreateDirectory(folder);
        string Planted(string name, TimeSpan age)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllText(path, "{");
            File.SetLastWriteTimeUtc(path, (Now - age).UtcDateTime);
            return path;
        }

        var orphan = Planted($"{McpCpuLedger.FileName}.{new string('a', 32)}.tmp", TimeSpan.FromMinutes(5));
        var inFlight = Planted($"{McpCpuLedger.FileName}.{new string('b', 32)}.tmp", TimeSpan.FromSeconds(1));
        var foreign = Planted($"other.json.{new string('c', 32)}.tmp", TimeSpan.FromHours(5));
        var lookalike = Planted($"{McpCpuLedger.FileName}.not-a-guid.tmp", TimeSpan.FromHours(5));

        Sample(wait: Burn(300)).Baseline.Recorded.Should().BeTrue();

        File.Exists(orphan).Should().BeFalse("a temp of this ledger older than the minimum interval is a write that died");
        File.Exists(inFlight).Should().BeTrue("a young one may be a concurrent writer's, about to be renamed");
        File.Exists(foreign).Should().BeTrue("only the ledger's own temp names are swept");
        File.Exists(lookalike).Should().BeTrue("only the atomic writer's exact temp shape is swept");
    }

    [Fact]
    [Critical]
    public void The_root_timer_records_its_ledger_in_the_state_directory()
    {
        Session(200, 300, TimeSpan.FromHours(1));

        var sample = Sample(wait: Burn(300), ledger: McpCpuLedgerPlace.ForCollect(_tree.Paths, mayRecord: true, "unused"));

        sample.Baseline.Recorded.Should().BeTrue(sample.Baseline.Reason);
        File.Exists(_tree.Paths.Rules.Join(_tree.Paths.StateDirectory, McpCpuLedger.FileName)).Should().BeTrue();
        File.Exists(LedgerFile).Should().BeFalse("root never writes into the user's home");
    }

    [Theory]
    [Critical]
    [InlineData("gone")]
    [InlineData("reused")]
    public void A_pid_reused_or_gone_during_the_window_has_cpu_unavailable_never_zero(string change)
    {
        Session(200, 300, TimeSpan.FromHours(1));

        var sample = Sample(wait: (_, _) =>
        {
            if (change == "gone")
            {
                _tree.Exit(300);
            }
            else
            {
                _tree.Stat(300, 200, "coai-mcp", 0, StartTicksFor(TimeSpan.FromSeconds(1)), 1000);
            }

            return Task.CompletedTask;
        });

        var instance = sample.Instances.Single();
        instance.CpuPercent.IsAvailable.Should().BeFalse();
        instance.Kind.Should().Be(McpKind.Unknown);
        sample.CpuCores.IsAvailable.Should().BeFalse("no instance's CPU was measured: not 0 cores");
    }

    [Fact]
    [Critical]
    public void Busy_without_activity_needs_a_known_log_older_than_the_window()
    {
        Session(200, 300, TimeSpan.FromHours(1));
        Session(210, 310, TimeSpan.FromHours(1));
        Session(220, 320, TimeSpan.FromHours(1));
        Log(300, Now - TimeSpan.FromHours(1), Now - TimeSpan.FromMinutes(15));
        Log(310, Now - TimeSpan.FromHours(1), Now - TimeSpan.FromMinutes(1));

        var sample = Sample(wait: Burn(300, 310, 320));

        Kind(sample, 300).Should().Be(McpKind.BusyWithoutActivity, "busy, and its log was last written 15 minutes ago");
        Kind(sample, 310).Should().Be(McpKind.Busy, "busy with a log written a minute ago");
        Kind(sample, 320).Should().Be(McpKind.Busy, "no log file of its pid: activity unknown, never 'without activity'");
        sample.Instances.Single(i => i.Process.Pid == 320).LastLogWrite.ReasonOrEmpty.Should().Contain("no log file of pid 320");
    }

    /// <summary>A wait during which each pid uses 50 ticks (half a core over the 1 s window).</summary>
    private Func<TimeSpan, CancellationToken, Task> Burn(params int[] pids) => (_, _) =>
    {
        foreach (var pid in pids)
        {
            var stat = File.ReadAllText(_tree.Paths.DistroPath($"/proc/{pid}/stat"));
            var parsed = ProcStat.Parse(stat, "stat").Should().BeOfType<Reading<ProcStat>.Available>().Subject.Value;
            _tree.Stat(pid, pid - 100, "coai-mcp", 0, parsed.StartTicks, parsed.CpuTicks + 50);
        }

        return Task.CompletedTask;
    };

    // ---------- E14 S2b: the busy-without-activity streak in ROOT's ledger (A19's busy evidence) ----------

    /// <summary>Root's file system over the tree: state files trusted as this account's (the sandbox's rule).</summary>
    private PhysicalFileSystem RootFiles => new(_tree.Paths) { TrustedStateOwner = RegularFiles.EffectiveUid(), OwnersAreThisProcess = true };

    /// <summary>One root sample (the timer's or the watch's place, written) of pid 300 at the clock's instant with
    /// <paramref name="cpuTicks"/>.</summary>
    private McpInstance RootSampleAt(ManualTimeProvider clock, long cpuTicks)
    {
        _tree.Stat(300, 200, "coai-mcp", 0, StartTicksFor(TimeSpan.FromHours(1)), cpuTicks);
        return Sample(wait: Advancing(clock), clock: clock, snapshot: Snapshot(clock.GetUtcNow()), files: RootFiles, ledger: McpCpuLedgerPlace.ForCollect(_tree.Paths, mayRecord: true, "unused"))
            .Instances.Single(i => i.Process.Pid == 300);
    }

    /// <summary>Root's ledger entry of pid 300.</summary>
    private McpCpuEntry RootEntry() =>
        McpCpuLedger.Read(RootFiles, McpCpuLedgerPlace.ForStatus(_tree.Paths, root: true), 1 << 20).Entries.Single(e => e.Pid == 300);

    [Fact]
    [Critical]
    public void A_busy_without_activity_streak_over_interval_readings_sets_busy_since_and_any_other_kind_clears_it()
    {
        // Half a core every sample, its log last written 15 minutes before the first: busy without activity once an interval
        // measures it; the first sighting (a window, quiet) is no streak.
        Session(200, 300, TimeSpan.FromHours(1), cpuTicks: 1000);
        Log(300, Now - TimeSpan.FromHours(1), Now - TimeSpan.FromMinutes(15));
        var clock = new ManualTimeProvider(Now) { SteppedTimestamps = true };

        RootSampleAt(clock, 1000);
        var first = RootEntry();
        clock.Advance(TimeSpan.FromMinutes(5));
        var startedAt = clock.GetUtcNow();
        var second = RootSampleAt(clock, 1000 + (150 * Hz));
        var streak = RootEntry();
        clock.Advance(TimeSpan.FromMinutes(5));
        var third = RootSampleAt(clock, 1000 + (300 * Hz));
        var still = RootEntry();
        clock.Advance(TimeSpan.FromMinutes(5));
        var quiet = RootSampleAt(clock, 1000 + (300 * Hz));
        var cleared = RootEntry();

        first.BusySinceMs.Should().Be(0, "a first sighting is measured across the window: no streak");
        (second.Kind, second.CpuBasis).Should().Be((McpKind.BusyWithoutActivity, McpCpuBasis.Interval));
        streak.BusySinceMs.Should().BeGreaterThan(0, "busy without activity over an interval starts the streak");
        streak.BusySinceWall.Should().BeCloseTo(startedAt, TimeSpan.FromSeconds(2));
        third.Kind.Should().Be(McpKind.BusyWithoutActivity);
        (still.BusySinceWall, still.BusySinceMs).Should().Be((streak.BusySinceWall, streak.BusySinceMs), "the streak keeps its start while every interval stays busy without activity");
        quiet.Kind.Should().Be(McpKind.Idle);
        cleared.BusySinceMs.Should().Be(0, "an idle interval ends the streak");
    }

    [Fact]
    [Additional]
    public void A_gap_longer_than_the_interval_maximum_restarts_the_busy_streak()
    {
        Session(200, 300, TimeSpan.FromHours(1), cpuTicks: 1000);
        Log(300, Now - TimeSpan.FromHours(1), Now - TimeSpan.FromMinutes(15));
        var clock = new ManualTimeProvider(Now) { SteppedTimestamps = true };
        RootSampleAt(clock, 1000);
        clock.Advance(TimeSpan.FromMinutes(5));
        RootSampleAt(clock, 1000 + (150 * Hz));
        var before = RootEntry();

        clock.Advance(TimeSpan.FromMinutes(21));
        var afterGap = RootSampleAt(clock, 1000 + (800 * Hz));
        var broken = RootEntry();
        clock.Advance(TimeSpan.FromMinutes(5));
        var restartedAt = clock.GetUtcNow();
        RootSampleAt(clock, 1000 + (950 * Hz));
        var again = RootEntry();

        before.BusySinceMs.Should().BeGreaterThan(0);
        afterGap.CpuBasis.Should().Be(McpCpuBasis.Window, "no point lies within the 20-minute maximum");
        broken.BusySinceMs.Should().Be(0, "a window reading is no link in the chain: one gap clears the streak");
        again.BusySinceWall.Should().BeCloseTo(restartedAt, TimeSpan.FromSeconds(2), "the streak starts again, never resumes across a gap");
    }

    private static McpKind Kind(McpSample sample, int pid) => sample.Instances.Single(i => i.Process.Pid == pid).Kind;

    /// <summary>The effective configuration with a machine layer holding <paramref name="groups"/>.</summary>
    private static EffectiveConfig Configured(params (string Group, string Json)[] groups)
    {
        var json = "{" + string.Join(",", groups.Select(g => $"\"{g.Group}\": {g.Json}")) + "}";
        var loaded = ConfigLoader.Load(
        [
            (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults())),
            (new ConfigLayerFile(ConfigLayer.Machine, "/etc/wsl-care/config.json"), new FileReadResult.Content(System.Text.Encoding.UTF8.GetBytes(json))),
        ]);
        loaded.Errors.Should().BeEmpty();
        return loaded.Config;
    }
}
