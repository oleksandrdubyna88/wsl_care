
using WslCare.Core.Collectors;
using WslCare.Core.Files;
using WslCare.Core.Hosting;

namespace WslCare.Core.Records;

/// <summary>One container's line of <c>docker stats --no-stream</c> (plan §4.2), as a full run stores it.</summary>
public sealed record ContainerStat(string Id, string Name, long MemoryBytes, double CpuPercent);

/// <summary><c>docker stats</c> as one full run sampled it — or why it could not.</summary>
/// <param name="Unavailable">Empty when sampled; otherwise the reason (daemon stopped, socket refused,
/// timeout — plan §15b #7).</param>
public sealed record ContainerStatsSample(DateTimeOffset SampledAt, IReadOnlyList<ContainerStat> Containers, string Unavailable);

/// <summary>The distro clock against Windows' (plan §4.5, §15b #5): the measured offset with the
/// launch latency of the probe already subtracted, and that latency.</summary>
public sealed record WindowsClockSample(DateTimeOffset SampledAt, double OffsetSeconds, double LaunchLatencySeconds, string Unavailable)
{
    /// <summary>The Windows user profile the probe printed (<c>C:\Users\…</c>); empty when unknown or on a line
    /// written before E2.S3 (which reads as <c>null</c> under the source generator — read through
    /// <see cref="Profile"/>).</summary>
    public string? WindowsProfile { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string Profile => WindowsProfile ?? string.Empty;

    /// <summary>The Windows Time service the probe printed (PLAN_windows_time_guard.md D1); absent when it printed none, on an
    /// unmeasured observation, and on every line written before it.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Health.WindowsTimeService? TimeService { get; init; }

    /// <summary>The service as a reading: the reason when there is none.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Collectors.Reading<Health.WindowsTimeService> TimeServiceReading =>
        TimeService is { } service ? Collectors.Reading.Of(service)
        : Collectors.Reading.Missing<Health.WindowsTimeService>(Measured ? "the Windows clock probe printed no w32time line" : $"the Windows clock was not observed: {Unavailable}");

    /// <summary>Whether this is a measured observation (and not the reason there is none).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Measured => string.IsNullOrEmpty(Unavailable);

    /// <summary>What the probe said about the MSI PowerShell 7 (E15.S1b, <see cref="Health.PwshProbe"/>), or why not — judged by
    /// <c>PwshEngine</c> in the same full run and NOT written to the history line: the run detail records the engine chosen.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Collectors.Reading<Health.PwshProbe> Pwsh { get; init; } =
        Collectors.Reading.Missing<Health.PwshProbe>(string.IsNullOrEmpty(Unavailable) ? Health.WindowsClockAnswer.NoPwshLine : $"the Windows clock was not observed: {Unavailable}");
}

/// <summary>One folder a full run measured (plan §4.4 and the A8 / A9 rows of §4.3) — or why not.</summary>
/// <param name="Id">Stable: <c>npm-cache</c>, <c>apt-cache</c>, <c>snap-disabled</c>, <c>git-worktrees</c>,
/// <c>nuget-packages</c>, <c>user-cache</c>, <c>vscode-server</c>, <c>git-build-output</c>, and <c>git-build-output:&lt;folder&gt;</c> for
/// each folder of <c>walk.repositoryFolders</c>.</param>
/// <param name="Complete">The walk reached its end; <c>false</c> when a limit stopped it (a lower bound).</param>
/// <param name="Unavailable">Empty when measured; otherwise the reason (missing, unreadable, a link).</param>
public sealed record FolderSize(string Id, string Path, long Bytes, long Files, bool Complete, string Unavailable)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Measured => string.IsNullOrEmpty(Unavailable);

    /// <summary><c>git-worktrees</c> only: the part of <see cref="Bytes"/> in <c>bin</c> and <c>obj</c> folders.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? BuildBytes { get; init; }

    /// <summary>The walk left out a folder that has a row of its own: <c>git-build-output</c> the worktrees folder (#219). Absent on a line
    /// written before that, whose size holds the worktrees' part. A named folder's row has it when its walk left out <c>~/git</c> (#256).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? WithoutWorktrees { get; init; }

    /// <summary>The measured folder that this one lies in (#256), so it is not walked again: its bytes are in that row, or are missing there when
    /// that walk did not reach its end. <see cref="Unavailable"/> says which.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CountedIn { get; init; }

    /// <summary>How many folders in it could not be opened, so the size is a lower bound; only a walk that counts them says it (#256).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Denied { get; init; }

    /// <summary>There is no such folder: nothing is left to measure, so the answer is complete without a size.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool DoesNotExist => !Measured && Complete && CountedIn is null;
}

/// <summary>The daily folder sizes of plan §4.4, as one full run measured them.</summary>
public sealed record FolderSizesSample(DateTimeOffset SampledAt, IReadOnlyList<FolderSize> Folders)
{
    /// <summary>The folder of that id, or <c>null</c> — a legitimate "not measured".</summary>
    public FolderSize? Find(string id) => (Folders ?? []).FirstOrDefault(f => f?.Id == id);
}

/// <summary>
/// The parts of a sample that need a SLOW process — <c>docker stats</c> and <c>powershell.exe
/// Get-Date</c> — and so are taken only by <c>collect</c> (plan §15b #5). A full run's
/// <c>history.jsonl</c> line carries them; <c>status</c> reads them back with their age.
/// </summary>
/// <remarks>E2.S1 fixes the shape and the reader; <c>collect</c> (E2.S3) and the Docker collector
/// (E2.S2) are the writers. Either member is absent from a run that did not sample it, and a missing
/// member reads as <c>null</c> under the source generator whatever the declaration says (C# doctrine
/// §4a), so every read goes through <see cref="LastFullRun"/>, which treats both the same.</remarks>
public sealed record SlowParts
{
    public ContainerStatsSample? ContainerStats { get; init; }

    public WindowsClockSample? WindowsClock { get; init; }

    /// <summary>The daily folder sizes (plan §4.4) — present only on the run that measured them (once a day).</summary>
    public FolderSizesSample? Folders { get; init; }

    /// <summary>The AI agents' data folders (plan §4.6, §15q D1) — totals, counts and dates only, never a session's name; present
    /// only on the run that walked them (with the folders, once a day).</summary>
    public Agents.AgentsSample? Agents { get; init; }

    /// <summary>E15.S2: the virtual disks' measured sizes — present on every run whose Windows disk script answered; what the next
    /// run's growth per day is measured against (two measured sizes, never one).</summary>
    public Health.VirtualDiskSizes? VirtualDisks { get; init; }
}

/// <summary>A slow part as <c>status</c> reports it: the value, the run it came from, when it was
/// sampled and how old it is — or why there is none.</summary>
public sealed record AgedPart<T>(T Value, RunId RunId, DateTimeOffset SampledAt, TimeSpan Age);

/// <summary>The slow parts of the newest full run that sampled each one.</summary>
public sealed record LastSlowParts(Reading<AgedPart<ContainerStatsSample>> ContainerStats, Reading<AgedPart<WindowsClockSample>> WindowsClock)
{
    /// <summary>The folder sizes of the newest run that measured them; unavailable before the first.</summary>
    public Reading<AgedPart<FolderSizesSample>> Folders { get; init; } = Reading.Missing<AgedPart<FolderSizesSample>>(LastFullRun.NoFullRunYet);

    /// <summary>The sample before <see cref="Folders"/> — what "grew since yesterday" (plan §4.5) is measured against.</summary>
    public Reading<FolderSizesSample> PreviousFolders { get; init; } = Reading.Missing<FolderSizesSample>("no earlier folder sample is recorded");

    /// <summary>The agents' folders of the newest run that walked them (plan §4.6); unavailable before the first.</summary>
    public Reading<AgedPart<Agents.AgentsSample>> Agents { get; init; } = Reading.Missing<AgedPart<Agents.AgentsSample>>(LastFullRun.NoFullRunYet);

    /// <summary>The agents' sample before <see cref="Agents"/> — what an agent's growth is measured against.</summary>
    public Reading<Agents.AgentsSample> PreviousAgents { get; init; } = Reading.Missing<Agents.AgentsSample>("no earlier agent sample is recorded");

    /// <summary>E15.S2: the virtual disks' sizes of the newest run that measured them; unavailable before the first.</summary>
    public Reading<AgedPart<Health.VirtualDiskSizes>> VirtualDisks { get; init; } = Reading.Missing<AgedPart<Health.VirtualDiskSizes>>(LastFullRun.NoFullRunYet);
}

/// <summary>
/// Reads the slow parts back from <c>history.jsonl</c>: for each part, the newest line that carries it.
/// A line that does not parse is skipped (plan §6: a torn last line is the residual of the locked
/// append); a missing history is the ordinary state before the first full run.
/// </summary>
public static class LastFullRun
{
    public const string NoFullRunYet = "no full run has been recorded yet; \"wsl-care collect\" (run as root, or by the timer) records one";

    public static LastSlowParts Read(IHostPaths paths, IFileSystem files, TimeProvider clock) =>
        From(RunHistory.Read(paths, files), clock.GetUtcNow());

    /// <summary>The slow parts of a history already read (<c>status</c> reads it once, for these and for its verdicts).</summary>
    public static LastSlowParts From(HistoryRead history, DateTimeOffset now) =>
        history.Problem.Length > 0
            ? Unreadable(history.Problem)
            : history.Records.Count == 0
                ? Unreadable(NoFullRunYet)
                : FromRecords([.. history.Records.Reverse()], now);

    /// <summary>E15.S2's growth history: every recorded virtual-disk sample, NEWEST FIRST, read lazily — nothing is copied, so a long
    /// history costs only as far as the growth baseline has to look (final code round, 2026-10-11). <see cref="Health.VirtualDisks"/>
    /// picks each disk's baseline from it.</summary>
    public static IEnumerable<Health.VirtualDiskSizes> VirtualDiskHistory(IReadOnlyList<RunRecord> newestFirst) =>
        newestFirst.Select(r => r.Slow?.VirtualDisks).OfType<Health.VirtualDiskSizes>();

    /// <summary>The newest part of each kind in <paramref name="newestFirst"/>, aged against <paramref name="now"/>.</summary>
    public static LastSlowParts FromRecords(IReadOnlyList<RunRecord> newestFirst, DateTimeOffset now) =>
        new(
            Newest(newestFirst, r => r.Slow?.ContainerStats, s => s.SampledAt, s => s.Unavailable, now, "docker stats"),
            Newest(newestFirst, r => r.Slow?.WindowsClock, s => s.SampledAt, s => s.Unavailable, now, "the Windows clock"))
        {
            Folders = Newest(newestFirst, r => r.Slow?.Folders, s => s.SampledAt, _ => string.Empty, now, "the folder sizes"),
            PreviousFolders = newestFirst.Select(r => r.Slow?.Folders).Where(f => f is not null).Skip(1).FirstOrDefault() is { } previous
                ? Reading.Of(previous)
                : Reading.Missing<FolderSizesSample>("no earlier folder sample is recorded"),
            Agents = Newest(newestFirst, r => r.Slow?.Agents, s => s.SampledAt, _ => string.Empty, now, "the AI agents' folders"),
            PreviousAgents = newestFirst.Select(r => r.Slow?.Agents).Where(a => a is not null).Skip(1).FirstOrDefault() is { } previousAgents
                ? Reading.Of(previousAgents)
                : Reading.Missing<Agents.AgentsSample>("no earlier agent sample is recorded"),
            VirtualDisks = Newest(newestFirst, r => r.Slow?.VirtualDisks, s => s.SampledAt, _ => string.Empty, now, "the virtual disks"),
        };

    private static Reading<AgedPart<T>> Newest<T>(IReadOnlyList<RunRecord> newestFirst, Func<RunRecord, T?> part, Func<T, DateTimeOffset> sampledAt, Func<T, string?> unavailable, DateTimeOffset now, string what)
        where T : class
    {
        var record = newestFirst.FirstOrDefault(r => part(r) is not null);
        if (record is null)
        {
            return Reading.Missing<AgedPart<T>>($"no recorded full run has sampled {what} yet");
        }

        var value = part(record)!;
        var reason = unavailable(value) ?? string.Empty;
        return reason.Length == 0
            ? Reading.Of(new AgedPart<T>(value, record.RunId, sampledAt(value), now - sampledAt(value)))
            : Reading.Missing<AgedPart<T>>($"the last full run that tried ({record.RunId}) could not sample {what}: {reason}");
    }

    private static LastSlowParts Unreadable(string reason) =>
        new(Reading.Missing<AgedPart<ContainerStatsSample>>(reason), Reading.Missing<AgedPart<WindowsClockSample>>(reason))
        {
            Folders = Reading.Missing<AgedPart<FolderSizesSample>>(reason),
            Agents = Reading.Missing<AgedPart<Agents.AgentsSample>>(reason),
            VirtualDisks = Reading.Missing<AgedPart<Health.VirtualDiskSizes>>(reason),
        };
}
