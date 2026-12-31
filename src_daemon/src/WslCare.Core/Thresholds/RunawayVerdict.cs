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
/// meant to outlive its starter, no systemd service above it, and long CPU use or a great age. A condition that could not be read
/// makes the process uncertain, never innocent.</remarks>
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
            (_, Reading<ProcessSnapshot>.Available { Value: { ProcessCount: 0, ContainerProcesses: 0 } }) => VerdictText.Unknown(Id, limits.Text, "no process could be read"),
            (_, Reading<ProcessSnapshot>.Available { Value: var snapshot }) => Judged([.. snapshot.All.Where(p => IsLeftBehind(p, limits))], limits),
            var (_, unread) => VerdictText.Unknown(Id, limits.Text, unread.ReasonOrEmpty),
        };
    }

    private static Verdict Judged(IReadOnlyList<ProcessEntry> candidates, Limits limits)
    {
        var judged = candidates.Select(p => (Process: p, Forgotten: IsForgotten(p, limits))).ToList();
        var found = judged.Where(j => j.Forgotten.ValueOr(false)).Select(j => j.Process).OrderByDescending(CpuHours).ThenByDescending(Age).ToList();
        var unread = judged.Where(j => !j.Forgotten.IsAvailable).Select(j => j.Forgotten.ReasonOrEmpty).ToList();
        var note = unread.Count > 0 ? $"{VerdictText.Number(unread.Count)} could not be judged ({unread[0]})" : string.Empty;
        return (found.Count, unread.Count) switch
        {
            (0, 0) => new(Id, Level.Ok, "0", limits.Text, "no forgotten program"),
            (0, _) => VerdictText.Unknown(Id, limits.Text, note),
            _ => new(Id, Level.Warn, VerdictText.Number(found.Count), limits.Text, $"without a parent and a terminal: {VerdictText.Shown(found, Shown, Line)}{(note.Length > 0 ? "; " + note : note)}"),
        };
    }

    private static bool IsLeftBehind(ProcessEntry p, Limits limits) =>
        p.Orphaned && !p.HasTty && p.State != Zombie && !MeantToStay.Contains(p.Family) && limits.Programs.Contains(ProgramOf(p), StringComparer.Ordinal);

    /// <summary>One "no" settles it whatever the other could not say: a service's process is never forgotten, and neither is a young one
    /// that used little.</summary>
    private static Reading<bool> IsForgotten(ProcessEntry p, Limits limits) => (IsLong(p, limits), p.Cgroup.Map(c => !IsInService(c))) switch
    {
        (Reading<bool>.Available { Value: false } no, _) => no,
        (_, Reading<bool>.Available { Value: false } no) => no,
        (Reading<bool>.Available, var outside) => outside,
        var (unread, _) => unread,
    };

    /// <summary>Either limit reached is enough; "not reached" needs both figures.</summary>
    private static Reading<bool> IsLong(ProcessEntry p, Limits limits)
    {
        var cpu = p.CpuSeconds.Map(s => s / 3600 >= limits.CpuHours);
        var age = p.Age.Map(a => a >= TimeSpan.FromDays(limits.AgeDays));
        return cpu.ValueOr(false) || age.ValueOr(false) ? Reading.Of(true) : Reading.Combine(cpu, age, (_, _) => false);
    }

    private static double CpuHours(ProcessEntry p) => p.CpuSeconds.ValueOr(0) / 3600;

    private static TimeSpan Age(ProcessEntry p) => p.Age.ValueOr(TimeSpan.Zero);

    /// <summary>The program's file name; a login shell's leading "-" is no part of it.</summary>
    private static string ProgramOf(ProcessEntry p) => (p.Programs.Count > 0 ? p.Programs[0] : p.Name).TrimStart('-');

    /// <summary>A unit below a user's manager counts, the manager itself does not: everything a user starts is under it.</summary>
    private static bool IsInService(string cgroup) =>
        cgroup.Split('/').Any(s => s.EndsWith(".service", StringComparison.Ordinal) && !UserManager().IsMatch(s));

    /// <summary>Never an argument: a command line carries whatever its starter put there.</summary>
    private static string Line(ProcessEntry p)
    {
        var age = p.Age.Map(a => string.Create(CultureInfo.InvariantCulture, $"{a.TotalDays:0.#} days")).ValueOr("age not known");
        var cpu = p.CpuSeconds.Map(s => string.Create(CultureInfo.InvariantCulture, $"{s / 3600:0.#} h CPU")).ValueOr("CPU not known");
        return $"{VerdictText.Number(p.Pid)} {ProgramOf(p)} of {p.User} ({age}, {cpu})";
    }
}
