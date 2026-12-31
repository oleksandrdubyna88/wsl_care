using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Records;
using WslCare.Core.Systemd;

namespace WslCare.Core.Health;

/// <summary>The kernel's distress signals since the last run (plan §4.1): allocation failures and OOM kills, and the
/// first few lines that said so.</summary>
public sealed record KernelSignals(int AllocationFailures, OomKills Kills, IReadOnlyList<string> Lines);

/// <summary>A collector that writes a file per day (sysstat, atop): the newest file and when it was last written.</summary>
/// <param name="ReadAt">The instant the folder was read: the age is counted to it, never to an earlier run (#258).</param>
public sealed record CollectorFreshness(string File, DateTimeOffset LastWrite, DateTimeOffset ReadAt)
{
    /// <summary>How old the last write was when it was read; negative when the file is dated after that instant.</summary>
    public TimeSpan Age => ReadAt - LastWrite;

    /// <summary>The write is dated later than two clocks may disagree (<paramref name="maxDriftSeconds"/>, <c>clock.maxDriftSeconds</c>),
    /// so its age is not known.</summary>
    public bool IsInTheFuture(int maxDriftSeconds) => Age.TotalSeconds < -maxDriftSeconds;

    /// <summary>The age as a person reads it, with the file; a write within the tolerance is "0 min ago".</summary>
    public string Text(int maxDriftSeconds) => IsInTheFuture(maxDriftSeconds)
        ? string.Create(CultureInfo.InvariantCulture, $"last sample dated {LastWrite.UtcDateTime:yyyy-MM-dd HH:mm:ss}Z, {-Age.TotalSeconds:0} s after it was read ({File})")
        : string.Create(CultureInfo.InvariantCulture, $"last sample {Math.Max(0, Age.TotalMinutes):0} min ago ({File})");
}

/// <summary>The <c>.wslconfig</c> audit of plan §4.5: where the file is, what it sets, and what is wrong with it.</summary>
/// <param name="Present">Whether the file exists — absent means WSL's defaults (memory = half the host's RAM).</param>
public sealed record WslConfigAudit(string File, bool Present, WslConfigSettings Settings, IReadOnlyList<string> Warnings)
{
    /// <summary>Whether the settings were READ — false for a file that exists but could not be read (E14 S5, own code review):
    /// its empty settings mean "unknown", never "not set".</summary>
    public bool Read { get; init; } = true;
}

/// <summary>
/// One full run's look at the distro's health (plan §4.5) — every part a <see cref="Reading{T}"/>, so a part a tool
/// could not answer is unavailable WITH the reason, never 0 (plan §15b #7).
/// </summary>
/// <param name="Since">The instant the "since the last run" counts start at: the previous run's start, or four hours
/// ago when there is none (the timer's period, plan §8).</param>
/// <param name="ClockJumps">systemd-resolved's "Clock change detected" lines since <paramref name="Since"/> — the
/// counter of F4 (≈1 700 a day, measured 2026-10-02).</param>
/// <param name="OomDaemon">earlyoom or systemd-oomd is active (plan §4.5, OOM forensics).</param>
/// <param name="WindowsProfile">The Windows user profile as this side sees it (<c>/mnt/c/Users/…</c>), or why not —
/// what the <c>.wslconfig</c> audit and Docker Desktop's <c>daemon.json</c> are read through.</param>
public sealed record HealthSample(
    DateTimeOffset Since,
    Reading<IReadOnlyList<FailedUnit>> FailedUnits,
    Reading<long> JournalBytes,
    Reading<DateTimeOffset> JournalOldestEntry,
    Reading<int> ClockJumps,
    Reading<KernelSignals> Kernel,
    Reading<TimeSync> TimeSync,
    Reading<SystemdUnit> WslPro,
    Reading<SystemdUnit> FstrimTimer,
    Reading<bool> RootDiscard,
    Reading<TimeSpan> Uptime,
    Reading<CollectorFreshness> Sysstat,
    Reading<CollectorFreshness> Atop,
    Reading<bool> OomDaemon,
    WindowsClockSample WindowsClock,
    Reading<string> WindowsProfile,
    Reading<WslConfigAudit> WslConfig)
{
    /// <summary>The independent clock reference (PLAN_windows_time_guard.md D2), measured right after the Windows clock.</summary>
    public Reading<ClockReference> ClockReference { get; init; } = Reading.Missing<ClockReference>("not read");

    /// <summary>Which clock is wrong (D3), judged ONCE when the sample is taken — the run detail and the verdicts project it,
    /// neither re-judges (code round, coai #9).</summary>
    public ClockJudgement ClockJudgement { get; init; } = ClockStandings.Unmeasured("not read");

    /// <summary>journald's "Time jumped backwards" in the last 4 h of this boot, counted on the monotonic clock (D4).</summary>
    public Reading<int> TimeJumpsBack { get; init; } = Reading.Missing<int>("not read");

    /// <summary>The instant <see cref="JournalOldestEntry"/> was read (UTC, the injected clock right after
    /// <c>journalctl</c> answered) — what <c>journal.history</c> counts its days from; missing, with that reason, when it was not recorded.</summary>
    public Reading<DateTimeOffset> JournalReadAt { get; init; } = Reading.Missing<DateTimeOffset>("the instant the journal was read was not recorded");

    /// <summary>The installed release against the newest published one (#257).</summary>
    public Reading<UpdateCheck> Update { get; init; } = Reading.Missing<UpdateCheck>("not read");

    /// <summary>How many entries stand directly in <c>/tmp</c> (#256).</summary>
    public Reading<TempEntries> Temp { get; init; } = Reading.Missing<TempEntries>("not read");

    /// <summary>The versions that agent CLIs and editor servers left behind (#256).</summary>
    public Reading<ToolVersions> Versions { get; init; } = Reading.Missing<ToolVersions>("not read");

    /// <summary>Whether the system asks for a restart (#256).</summary>
    public Reading<RebootNotice> Reboot { get; init; } = Reading.Missing<RebootNotice>("not read");

    /// <summary>The Windows disk facts the second fixed interop script read (E15.S1) — the full run's only; no verdict judges
    /// them yet, the run detail records them.</summary>
    public WindowsDiskSample WindowsDisk { get; init; } = WindowsDiskSample.Unavailable(DateTimeOffset.UnixEpoch, "not read");

    /// <summary>The whole sample unavailable for one reason — the Windows binary, which has no systemd to ask.</summary>
    public static HealthSample Unavailable(DateTimeOffset since, string reason, WindowsClockSample clock, Reading<string> profile, Reading<WslConfigAudit> wslConfig) =>
        new(
            since,
            Reading.Missing<IReadOnlyList<FailedUnit>>(reason),
            Reading.Missing<long>(reason),
            Reading.Missing<DateTimeOffset>(reason),
            Reading.Missing<int>(reason),
            Reading.Missing<KernelSignals>(reason),
            Reading.Missing<TimeSync>(reason),
            Reading.Missing<SystemdUnit>(reason),
            Reading.Missing<SystemdUnit>(reason),
            Reading.Missing<bool>(reason),
            Reading.Missing<TimeSpan>(reason),
            Reading.Missing<CollectorFreshness>(reason),
            Reading.Missing<CollectorFreshness>(reason),
            Reading.Missing<bool>(reason),
            clock,
            profile,
            wslConfig);
}
