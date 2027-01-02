using System.Globalization;
using System.Text;
using System.Text.Json;

using WslCare.Core.Collect;
using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Events;
using WslCare.Core.Health;
using WslCare.Core.Hosting;
using WslCare.Core.Json;
using WslCare.Core.Mcp;
using WslCare.Core.Records;
using WslCare.Core.Status;
using WslCare.Core.Thresholds;
using WslCare.Core.Watch;
using WslCare.Core.Worktrees;

namespace WslCare.Cli.Commands;

/// <summary>
/// <c>status [--json]</c> (plan §6): the fast snapshot of this binary's side, plus the slow parts from
/// the last full run with their age. It reads files and asks the OS for counters; it starts no process
/// (plan §15b #5) — it is handed the probe and the history, never the command runner.
/// </summary>
internal static class StatusCommand
{
    public static int Run(Request.Status request, CliHost host, ConfigLoadResult loaded, TextWriter stdout, CancellationToken cancellationToken)
    {
        var sample = host.Probe.Sample(cancellationToken);
        // A console program has no synchronisation context; the MCP servers' CPU window is the one wait status has (plan §15q E7.S2d),
        // and only for an instance its own CPU ledger has no baseline of (plan E14 S1) — the one file status writes, in this account's
        // own state folder; as root it writes nothing (review finding 1).
        var ledger = McpCpuLedgerPlace.ForStatus(host.Paths, host.Privilege.IsRoot);
        var mcp = McpSampling.SampleAsync(host.Paths, host.Files, host.Clock, host.Wait, ledger, sample, loaded.Config, cancellationToken).GetAwaiter().GetResult();
        var now = host.Clock.GetUtcNow();
        var history = RunHistory.Read(host.Paths, host.Files);
        var last = LastFullRun.From(history, now);
        // One detail file read: the newest full run's verdicts AND its disk section (E15.S2).
        var fullRun = FullRunVerdicts.Read(host.Paths, host.Files, history);
        // E15.S5: the Windows binary reads .wslconfig for its vmmem advice AND its host.vmmem verdict — one read, one input.
        var hostWslConfig = HostWslConfig(host);
        var kind = HostKinds.Of(host.Paths, host.Files);
        var report = StatusReports.From(sample, last, loaded) with
        {
            HostKind = HostKinds.Word(host.Paths, kind),
            // The follower's summary, never the raw day files: status's cost must not grow with the starts recorded (gate finding #8).
            ContainerStarts = new ContainerStartsStore(host.Paths, host.Files).ReadSummary(now),
            Folders = FoldersReports.From(last.Folders, last.PreviousFolders, measuredThisRun: false),
            Verdicts = [.. StatusVerdicts.From(sample, fullRun, loaded.Config, now, hostWslConfig).Applying(kind), .. StatusVerdicts.Sampled(McpVerdicts.From(mcp, loaded.Config), sample.SampledAt)],
            ProductVersion = Program.VersionText,
            Actions = ThisSidesActions(host),
            TimerSkips = TimerSkips.From(host.Paths, host.Files, host.Actions),
            Capabilities = Capabilities.All,
            // Read-only: judged, never swept — status is unprivileged (plan §15b #3, §15j M3).
            Running = RunningReports.Read(host.Paths, host.Files, host.Processes, now, Core.Actions.Engine.RunningReadRetry.Default, history),
            LastCleanup = LastCleanups.From(history),
            Source = SourceIdentity.Report(SourceIdentity.Read(host.Paths, host.Files).Id, host.Processes.Boot()),
            Limits = StatusLimits.From(loaded.Config),
            McpServers = McpServersReport.From(mcp),
            InteropRelays = kind == HostKind.Wsl && host.Paths is LinuxHostPaths ? InteropRelaysReport.From(sample.Vm.Bind(vm => vm.Processes), host.Paths, host.Files, loaded.Config) : null,
            Update = host.Paths is LinuxHostPaths machine ? Core.Updates.UpdateReport.From(new(machine), host.Files, loaded.Config) : null,
            Disk = host.Paths is LinuxHostPaths ? StatusDisk.From(fullRun, now) : StatusDisk.OnWindows,
        };
        report = report.Update is { } update ? report with { Verdicts = [.. (report.Verdicts ?? []).Select(v => UpdateVerdict.Since(v, update))] } : report;
        report = WithWindowsSide(report, host, sample, hostWslConfig, loaded.Config, cancellationToken);
        return Output.Answer(stdout, request.Json ? JsonSerializer.Serialize(report, WslCareJsonContext.Default.StatusReport) : StatusText.Render(report));
    }

    /// <summary>E14 S7a, the Windows binary only: its own side's MCP servers (read-only — a Toolhelp snapshot and query-only handles,
    /// across the same CPU window) and, when vmmemWSL holds more than <c>wslConfig.vmmemAdviceGb</c>, the reclaim advice (text, never
    /// acted on). The distro's binary carries neither.</summary>
    private static StatusReport WithWindowsSide(StatusReport report, CliHost host, ProbeSample sample, Reading<WslConfigAudit> wslConfig, EffectiveConfig config, CancellationToken cancellationToken)
    {
        if (host.Paths is not WindowsHostPaths windows)
        {
            return report;
        }

        // E14 S7b.1: S1's ledger on the Windows side — this user's own file; an elevated status reads it and writes nothing.
        var ledger = new WindowsCpuLedger.Kept(host.Files, McpCpuLedgerPlace.ForWindowsStatus(windows, host.Privilege.IsRoot), host.WindowsBoot);
        var mcp = new WindowsMcpCollector(host.WindowsProcesses, host.Clock, host.Wait, ledger).SampleAsync(config, cancellationToken).GetAwaiter().GetResult();
        var advice = VmmemAdvice.For(sample.Host.Bind(h => h.VmmemWorkingSetBytes), sample.Host.Bind(h => h.Memory), wslConfig, config.Int(ConfigKeys.WslConfig.VmmemAdviceGb));
        var (worktrees, worktreesVerdict) = WorktreesStatus.From(config.TextList(ConfigKeys.Worktrees.Roots), new WorktreeReportStore(windows, host.Files).Read(), WorktreeSettings.From(config), host.Clock.GetUtcNow());
        // #239: replaces the carried full-run verdict of the same id, which on this side is only "not read".
        var volumes = StatusVolumes.From(new VolumeSampleStore(windows, host.Files), host.WindowsVolumes, config, host.Clock.GetUtcNow(), cancellationToken);
        return report with
        {
            WindowsMcpServers = WindowsMcpServersReport.From(mcp),
            Host = advice.Length == 0 ? report.Host : report.Host with { VmmemAdvice = advice },
            Worktrees = worktrees,
            Disk = volumes.Disk,
            Verdicts = [.. StatusVerdicts.Replaced(report.Verdicts ?? [], [volumes.Verdict]), worktreesVerdict],
        };
    }

    /// <summary>The Windows binary's <c>.wslconfig</c> audit (a file read, no process); the distro's binary says the full run reads it.</summary>
    private static Reading<WslConfigAudit> HostWslConfig(CliHost host) => host.Paths is WindowsHostPaths windows
        ? Reading.Of(HealthCollector.AuditWslConfig(host.Files, windows.WslConfigFile))
        : Reading.Missing<WslConfigAudit>(StatusVerdicts.WslConfigReadByFullRun);

    /// <summary>The ids this binary's registry holds for its own side, in the order a run takes them (plan §15f #3).</summary>
    private static IReadOnlyList<string> ThisSidesActions(CliHost host) =>
        [.. Core.Actions.ActionId.ExecutionOrder.Where(id => host.Actions.Find(id)?.Sides.Contains(host.Paths.Side) == true).Select(id => id.Text)];
}

/// <summary>The human form: a few lines a person reads at a terminal. The extension reads the JSON.</summary>
internal static class StatusText
{
    private const double BytesPerGibibyte = 1024d * 1024 * 1024;
    private const int TopShown = 5;

    public static string Render(StatusReport report)
    {
        var text = new StringBuilder()
            .AppendLine(Invariant($"wsl-care status ({report.HostKind ?? report.Side}), sampled {report.SampledAt.UtcDateTime:yyyy-MM-dd HH:mm:ss}Z in {report.SampleMilliseconds} ms"));
        if (report.ObserveOnly)
        {
            text.AppendLine("observe-only: a configuration layer is invalid (\"wsl-care config get\" names it)");
        }

        AppendVm(text, report.Vm);
        var hasWindows = report.HostKind != "linux";
        if (hasWindows)
        {
            AppendHost(text, report.Host);
        }

        text.AppendLine($"docker stats: {Slow(report.Slow.ContainerStats)}");
        if (hasWindows)
        {
            text.AppendLine($"windows clock: {Slow(report.Slow.WindowsClock)}");
        }

        text.AppendLine(McpServers(report.McpServers));
        if (report.WindowsMcpServers is { } windows)
        {
            text.AppendLine(WindowsMcpServers(windows));
        }

        if (report.Worktrees is { } worktrees)
        {
            text.AppendLine(Worktrees(worktrees));
        }

        if (report.InteropRelays is { } relays)
        {
            text.AppendLine(InteropRelays(relays));
        }

        if (report.TimerSkips is { } skips)
        {
            text.AppendLine($"the timer does not run {string.Join(", ", skips.Actions)}: {Core.Processes.Redaction.ShownText.Printable(skips.Reason)}");
        }

        text.AppendLine(Verdicts(report.Verdicts ?? []));
        text.AppendLine(Running(report.Running));
        text.AppendLine(LastCleanup(report.LastCleanup));
        text.Append(Starts(report.ContainerStarts));
        return text.ToString();
    }

    /// <summary>One line (plan §15q E7.S2d): <c>mcp servers: 7 (0 idle, 7 busy without a log write), 2.60 cores, 0.40 GiB; starts
    /// coai-mcp 34 in 10 min</c>.</summary>
    private static string McpServers(McpServersReport? mcp) => mcp switch
    {
        null => "mcp servers: not read",
        { Available: true } => Invariant($"mcp servers: {mcp.Count} ({(mcp.Listed < mcp.Count ? Invariant($"of the {mcp.Listed} listed: ") : string.Empty)}{mcp.IdleCount} idle, {mcp.BusyWithoutActivityCount} busy without a log write), {Number(mcp.CpuCores!)} cores{CpuBases((mcp.Instances ?? []).Select(i => i.CpuBasis), mcp.WindowMilliseconds)}, {mcp.HeldBytes / BytesPerGibibyte:0.00} GiB; starts ") + string.Join(", ", mcp.Servers!.Select(s => Invariant($"{s.Name} {(s.Starts.Available ? Invariant($"{s.Starts.Value:0}") : "?")} in {s.StartsWindowMinutes} min"))),
        _ => $"mcp servers: unavailable ({mcp.Reason})",
    };

    /// <summary>One line (E14 S7a, the Windows binary): <c>windows mcp servers: 42 (42 idle, 0 orphaned), 0.0 cores, 0.7 GiB private
    /// (42 read); 36 under wsl.exe (pid 38052), 2 under claude.exe (pid 27852)</c>.</summary>
    private static string WindowsMcpServers(WindowsMcpServersReport mcp) => mcp switch
    {
        { Available: true } => Invariant($"windows mcp servers: {mcp.Count} ({mcp.IdleCount} idle, {mcp.OrphanedCount} orphaned), {Number(mcp.CpuCores!)} cores{CpuBases((mcp.Instances ?? []).Select(i => i.CpuBasis), mcp.WindowMilliseconds)}, {Gib(mcp.Held!)} private ({mcp.MemoryRead} read)")
            + string.Concat((mcp.Owners ?? []).Take(TopShown).Select((o, i) => Invariant($"{(i == 0 ? "; " : ", ")}{o.Count} under {o.Parent}"))),
        _ => $"windows mcp servers: unavailable ({mcp.Reason})",
    };

    /// <summary>One line (E19.S3, the Windows binary): <c>worktrees: 5 worktrees (1 locked), 1 orphan, 4 build-output folders (3.0 GiB present), scanned 2 h ago</c>
    /// — or why there is no scan to read.</summary>
    private static string Worktrees(WorktreesSection section) => section switch
    {
        { Available: true } => Invariant($"worktrees: scanned {section.Basis.ScannedAt:yyyy-MM-dd HH:mm}Z, {TimeSpan.FromSeconds(section.Basis.AgeSeconds ?? 0).TotalHours:0.0} h ago{(section.Stale ? ", STALE" : string.Empty)}; {section.Report!.Roots.Sum(r => r.Worktrees)} worktrees, {section.Report.Roots.Sum(r => r.Orphans)} orphans"),
        _ => WslCare.Core.Processes.Redaction.ShownText.Printable($"worktrees: {section.Reason}").Replace("—", "-"),
    };

    /// <summary>One line (E14 S7b.2, the distro): <c>windows mcp relays: 3 (1 re-parented); the timer stops client-gone relays: on (wsl-care
    /// config set auto.A21 false)</c>.</summary>
    private static string InteropRelays(InteropRelaysReport relays) => relays switch
    {
        { Available: true } => Invariant($"windows mcp relays: {relays.Count} ({relays.Reparented} re-parented); the timer stops client-gone relays: {(relays.AutoStop ? "on" : "off")} ({relays.Command})"),
        _ => $"windows mcp relays: unavailable ({relays.Reason}); the timer stops client-gone relays: {(relays.AutoStop ? "on" : "off")} ({relays.Command})",
    };

    /// <summary>What the CPU figures were measured over (plan E14 S1; the Windows line since S7b.1): <c> (3 over their last interval, 1
    /// over a 1000 ms window)</c>; empty when nothing was measured.</summary>
    private static string CpuBases(IEnumerable<string> bases, int? windowMilliseconds)
    {
        var listed = bases.ToList();
        var interval = listed.Count(b => b == McpInstanceReport.BasisName(McpCpuBasis.Interval));
        var window = listed.Count(b => b == McpInstanceReport.BasisName(McpCpuBasis.Window));
        return interval + window == 0 ? string.Empty : Invariant($" ({interval} over their last interval, {window} over a {windowMilliseconds} ms window)");
    }

    /// <summary><c>running: none</c>, or the state and what it means (<c>running: wedged - run … is wedged: …</c>).</summary>
    private static string Running(RunningReport? running) => running switch
    {
        null => "running: not read",
        { Reason: null } => $"running: {running.State}",
        _ => $"running: {running.State} - {running.Reason}",
    };

    private static string LastCleanup(LastCleanupReport? last) => last switch
    {
        null => "last cleanup: not read",
        { Available: true } => Invariant($"last cleanup: run {last.RunId} ({last.Trigger}), {last.Count} removed, freed {last.FreedBytes / BytesPerGibibyte:0.00} GiB"),
        { Reason: LastCleanups.NoneYet } => "last cleanup: none yet",
        _ => $"last cleanup: unavailable ({last.Reason})",
    };

    /// <summary>One line: how many verdicts stand at each level, worst first, naming the ones that need a look
    /// (<c>verdicts: 1 critical (memory.fragmentation), 2 warn (…), 12 ok, 8 unknown</c>).</summary>
    private static string Verdicts(IReadOnlyList<Core.Thresholds.Verdict> verdicts)
    {
        Core.Thresholds.Level[] order = [Core.Thresholds.Level.Critical, Core.Thresholds.Level.Warn, Core.Thresholds.Level.Ok, Core.Thresholds.Level.Unknown];
        var groups = order
            .Select(level => (Level: level, Ids: verdicts.Where(v => v.Level == level).Select(v => v.Id).ToList()))
            .Where(g => g.Ids.Count > 0)
            .Select(g => VerdictGroup(g.Level, g.Ids));
        return $"verdicts: {(verdicts.Count == 0 ? "none" : string.Join(", ", groups))}";
    }

    private static string VerdictGroup(Core.Thresholds.Level level, IReadOnlyList<string> ids) => level switch
    {
        Core.Thresholds.Level.Critical => Invariant($"{ids.Count} critical ({string.Join(", ", ids)})"),
        Core.Thresholds.Level.Warn => Invariant($"{ids.Count} warn ({string.Join(", ", ids)})"),
        Core.Thresholds.Level.Ok => Invariant($"{ids.Count} ok"),
        _ => Invariant($"{ids.Count} unknown"),
    };

    private static void AppendVm(StringBuilder text, VmReport vm)
    {
        if (!vm.Available)
        {
            text.AppendLine($"vm: unavailable ({vm.Reason})");
            return;
        }

        text.AppendLine($"memory: {Memory(vm.Memory!)}");
        text.AppendLine($"disk /: {Volume(vm.Disk!)}");
        text.AppendLine($"processes: {Processes(vm.Processes!)}");
        text.AppendLine($"containers: {Containers(vm.Containers!)}");
        text.AppendLine($"unattributed: {Unattributed(vm.Unattributed!)}");
    }

    private static void AppendHost(StringBuilder text, HostReport host)
    {
        if (!host.Available)
        {
            text.AppendLine($"host: unavailable ({host.Reason})");
            return;
        }

        text.AppendLine($"host memory: {HostMemory(host.Memory!)}");
        text.AppendLine($"host system drive: {Volume(host.SystemDrive!)}");
        text.AppendLine($"vmmemWSL working set: {Gib(host.VmmemWorkingSet!)}");
        if (host.VmmemAdvice is { Length: > 0 } advice)
        {
            text.AppendLine($"vmmem advice: {advice}");
        }
    }

    private static string Memory(MemoryReport m) =>
        m.Available
            ? $"{Gib(m.MemAvailable!)} available of {Gib(m.Total!)} ({Number(m.AvailablePercent!)} %); page cache {Gib(m.PageCache!)}; anon {Gib(m.AnonPages!)} (inactive {Gib(m.InactiveAnon!)}); swap {Gib(m.SwapUsed!)} of {Gib(m.SwapTotal!)}"
            : $"unavailable ({m.Reason})";

    private static string Volume(VolumeReport v) =>
        v.Available ? Invariant($"{v.UsedBytes / BytesPerGibibyte:0.0} GiB used of {v.TotalBytes / BytesPerGibibyte:0.0} GiB ({v.UsedPercent:0.0} %)") : $"unavailable ({v.Reason})";

    private static string Processes(ProcessesReport p) =>
        p.Available
            ? Invariant($"{p.Count} counted, {p.ContainerProcesses} in containers; top: ") + string.Join(", ", p.Top!.Take(TopShown).Select(e => Invariant($"{e.Name} {e.Pid} {e.HeldBytes / BytesPerGibibyte:0.00} GiB")))
            : $"unavailable ({p.Reason})";

    private static string Containers(ContainersReport c) =>
        c.Available ? Invariant($"{c.Count}, {c.AnonShmemTotal / BytesPerGibibyte:0.00} GiB anon+shmem ({c.MemoryCurrentTotal / BytesPerGibibyte:0.00} GiB memory.current)") : $"unavailable ({c.Reason})";

    private static string Unattributed(UnattributedReport u) => u.State switch
    {
        "remainder" => Invariant($"{u.Bytes / BytesPerGibibyte:0.00} GiB"),
        "inconsistentSample" => $"inconsistent sample ({u.Reason})",
        _ => $"unavailable ({u.Reason})",
    };

    private static string HostMemory(HostMemoryReport m) =>
        m.Available ? Invariant($"{m.AvailableBytes / BytesPerGibibyte:0.0} GiB available of {m.TotalBytes / BytesPerGibibyte:0.0} GiB") : $"unavailable ({m.Reason})";

    private static string Starts(Core.Events.StartsWindow? starts) => starts switch
    {
        null => "container starts, last 24 h: not read",
        { Complete: true } s => Invariant($"container starts, last 24 h: {s.Starts} ({s.Testcontainers} Testcontainers)"),
        var s => Invariant($"container starts, last 24 h: {s.Starts}, partial: {string.Join("; ", s.Gaps.Select(g => Invariant($"{g.From.UtcDateTime:MM-dd HH:mm}Z..{g.To.UtcDateTime:MM-dd HH:mm}Z {g.Reason}")))}"),
    };

    private static string Slow(SlowPartReport part) =>
        part.Available ? Invariant($"from run {part.RunId}, {part.AgeSeconds:0} s old") : $"unavailable ({part.Reason})";

    private static string Gib(ByteFigure figure) =>
        figure.Available ? Invariant($"{figure.Bytes / BytesPerGibibyte:0.0} GiB") : "unavailable";

    private static string Number(NumberFigure figure) =>
        figure.Available ? Invariant($"{figure.Value:0.0}") : "?";

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
