using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;

namespace WslCare.Core.Updates;

/// <summary>Whether a version is to be installed now, and in words why or why not.</summary>
/// <param name="Install">The version, or null for "nothing now".</param>
/// <param name="Waiting">A newer version is out and is installed later by itself.</param>
public sealed record UpdateDecision(Version? Install, bool Waiting, string Reason);

/// <summary>
/// Which release this machine installs by itself (#257), PURE. Only the newest one, only when it has been out for
/// <c>update.minAgeHours</c>, and one that failed here only after a pause: a release that is bad can be withdrawn before most machines take it.
/// </summary>
public static class UpdateChoice
{
    /// <summary>How long a version that did not work on this machine is left alone.</summary>
    public static readonly TimeSpan RetryAfterRollBack = TimeSpan.FromDays(7);

    /// <summary>How long after a failure before anything was replaced: often only the network.</summary>
    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromDays(1);

    /// <param name="byHand">A person asked for it: the switch, the age and an earlier failure do not hold it back.</param>
    public static UpdateDecision Decide(Reading<UpdateCheck> check, EffectiveConfig config, UpdateRecord? last, DateTimeOffset now, bool byHand) => check switch
    {
        Reading<UpdateCheck>.Available { Value: { IsBehind: true } behind } => byHand ? Now(behind, "asked for by a person") : Automatic(behind, config, last, now),
        Reading<UpdateCheck>.Available { Value: var current } => Nothing($"{current.Installed} is the newest release"),
        var unread => Nothing(unread.ReasonOrEmpty),
    };

    /// <summary>Which switch keeps this machine from updating itself; empty when none does.</summary>
    public static string Off(EffectiveConfig config) =>
        !config.Bool(ConfigKeys.Update.Check) ? "automatic updates are off (update.check)"
        : !config.Bool(ConfigKeys.Update.Auto) ? "automatic updates are off (update.auto)"
        : string.Empty;

    private static UpdateDecision Automatic(UpdateCheck behind, EffectiveConfig config, UpdateRecord? last, DateTimeOffset now)
    {
        if (Off(config) is { Length: > 0 } off)
        {
            return Nothing($"release {behind.Newest} is out, and {off}");
        }

        if (FailedLately(behind.Newest, last, now) is { } failed)
        {
            return Nothing($"the update to {behind.Newest} failed on {Day(failed.At)} and {behind.Installed} still runs: {failed.Reason}; it is tried again on {Day(failed.At + Pause(failed))}");
        }

        var wait = TimeSpan.FromHours(config.Int(ConfigKeys.Update.MinAgeHours));
        return behind.Published switch
        {
            Reading<DateTimeOffset>.Available { Value: var at } when now - at >= wait => Now(behind, $"published on {Day(at)}"),
            Reading<DateTimeOffset>.Available { Value: var at } => new(null, true, $"release {behind.Newest} is out and is installed automatically after {Minute(at + wait)} UTC"),
            var unknown => Nothing($"release {behind.Newest} is not installed automatically: {unknown.ReasonOrEmpty}"),
        };
    }

    private static UpdateRecord? FailedLately(Version target, UpdateRecord? last, DateTimeOffset now) =>
        last is not null && last.Outcome != UpdateRecord.Installed && last.To == target.ToString() && now - last.At < Pause(last) ? last : null;

    private static TimeSpan Pause(UpdateRecord failed) => failed.Outcome == UpdateRecord.RolledBack ? RetryAfterRollBack : RetryAfterFailure;

    private static UpdateDecision Now(UpdateCheck behind, string why) => new(behind.Newest, false, $"release {behind.Newest} is installed over {behind.Installed}: {why}");

    private static UpdateDecision Nothing(string reason) => new(null, false, reason);

    private static string Day(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Minute(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
