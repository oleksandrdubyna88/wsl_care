using System.Globalization;
using System.Text.RegularExpressions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;

namespace WslCare.Core.Thresholds;

/// <summary>
/// <c>processes.runaway</c> (#256), PURE: programs somebody started and forgot — a shell in a loop for 20 days, a test run whose
/// terminal is long gone. It names them and ends nothing: A11 and A18 choose their targets by their own rules, never by this one.
/// </summary>
/// <remarks>Forgotten means ALL of: no living parent, no terminal, a program of <c>processes.runawayPrograms</c>, no family that is
/// meant to outlive its starter, no systemd service above it, and long CPU use or a great age.</remarks>
public static partial class RunawayVerdict
{
    public const string Id = "processes.runaway";

    private const int Shown = 5;
    private const char Zombie = 'Z';

    /// <summary>Families that live on without the process that started them, by design.</summary>
    private static readonly IReadOnlySet<string> MeantToStay = new HashSet<string>(
        [ProcessFamilies.AiAgents, ProcessFamilies.VsCodeServer, ProcessFamilies.LanguageServers, ProcessFamilies.DotnetBuildServers],
        StringComparer.Ordinal);

    private sealed record Limits(IReadOnlyList<string> Programs, int CpuHours, int AgeDays)
    {
        public string Text => string.Create(CultureInfo.InvariantCulture, $"warn at 1 or more forgotten programs with {CpuHours} h of CPU or {AgeDays} days of age");
    }

    [GeneratedRegex(@"^user@\d+\.service$", RegexOptions.CultureInvariant)]
    private static partial Regex UserManager();

    public static Verdict Evaluate(Reading<ProcessSnapshot> processes, EffectiveConfig config)
    {
        var limits = new Limits(config.TextList(ConfigKeys.Processes.RunawayPrograms), config.Int(ConfigKeys.Processes.RunawayCpuHours), config.Int(ConfigKeys.Processes.RunawayAgeDays));
        return (limits.Programs.Count, processes) switch
        {
            (0, _) => new(Id, Level.Ok, "off", limits.Text, "turned off: processes.runawayPrograms is empty"),
            (_, Reading<ProcessSnapshot>.Available { Value: { ProcessCount: 0, ContainerProcesses: 0 } }) => MissedChecks.Unknown(Id, limits.Text, "no process could be read"),
            (_, Reading<ProcessSnapshot>.Available { Value: var snapshot }) => Judged([.. snapshot.All.Where(p => IsForgotten(p, limits))], limits),
            var (_, unread) => MissedChecks.Unknown(Id, limits.Text, unread.ReasonOrEmpty),
        };
    }

    /// <summary>A candidate whose group could not be read may be a service's: it is counted, never named as forgotten, and with no
    /// other found the answer is "not known".</summary>
    private static Verdict Judged(IReadOnlyList<ProcessEntry> candidates, Limits limits)
    {
        var unplaced = candidates.Count(p => !p.Cgroup.IsAvailable);
        var found = candidates.Where(p => p.Cgroup.Map(c => !IsInService(c)).ValueOr(false))
            .OrderByDescending(CpuHours).ThenByDescending(p => p.Age.ValueOr(TimeSpan.Zero)).ToList();
        var note = unplaced > 0 ? $"; {MissedChecks.Number(unplaced)} more could not be told from a service's (no cgroup line)" : string.Empty;
        return (found.Count, unplaced) switch
        {
            (0, 0) => new(Id, Level.Ok, "0", limits.Text, "no forgotten program"),
            (0, _) => MissedChecks.Unknown(Id, limits.Text, $"no forgotten program is certain{note}"),
            _ => new(Id, Level.Warn, MissedChecks.Number(found.Count), limits.Text, $"without a parent and a terminal: {MissedChecks.Shown([.. found.Select(Line)], Shown)}{note}"),
        };
    }

    private static bool IsForgotten(ProcessEntry p, Limits limits) =>
        IsLeftBehind(p) && !MeantToStay.Contains(p.Family) && limits.Programs.Contains(ProgramOf(p), StringComparer.Ordinal) && IsLong(p, limits);

    private static bool IsLeftBehind(ProcessEntry p) => p.Orphaned && !p.HasTty && p.State != Zombie;

    private static bool IsLong(ProcessEntry p, Limits limits) =>
        CpuHours(p) >= limits.CpuHours || p.Age.ValueOr(TimeSpan.Zero) >= TimeSpan.FromDays(limits.AgeDays);

    private static double CpuHours(ProcessEntry p) => p.CpuSeconds.ValueOr(0) / 3600;

    /// <summary>The program's file name; a login shell's leading "-" is no part of it.</summary>
    private static string ProgramOf(ProcessEntry p) => (p.Programs.Count > 0 ? p.Programs[0] : p.Name).TrimStart('-');

    /// <summary>A unit below a user's manager counts, the manager itself does not: everything a user starts is under it.</summary>
    private static bool IsInService(string cgroup) =>
        cgroup.Split('/').Any(s => s.EndsWith(".service", StringComparison.Ordinal) && !UserManager().IsMatch(s));

    /// <summary>Never an argument: a command line carries whatever its starter put there.</summary>
    private static string Line(ProcessEntry p) =>
        string.Create(CultureInfo.InvariantCulture, $"{p.Pid} {ProgramOf(p)} of {p.User} ({p.Age.Map(a => a.TotalDays).ValueOr(0):0.#} days, {CpuHours(p):0.#} h CPU)");
}
