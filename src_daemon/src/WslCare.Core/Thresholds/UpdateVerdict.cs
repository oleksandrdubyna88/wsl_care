using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;

namespace WslCare.Core.Thresholds;

/// <summary><c>daemon.update</c>, PURE: a newer daemon release is published (#257). One installation stayed on 0.1.2 for 68 days
/// because nothing said so.</summary>
public static class UpdateVerdict
{
    public const string Id = "daemon.update";

    private const string Arrow = " → ";
    private const string Limit = "warn when a newer release is published and this machine does not install it by itself";

    public static Verdict Evaluate(Reading<UpdateCheck> check, EffectiveConfig config) => (config.Bool(ConfigKeys.Update.Check), check) switch
    {
        (false, _) => new(Id, Level.Ok, "off", Limit, "turned off: update.check is off"),
        (_, Reading<UpdateCheck>.Available { Value: { IsBehind: true } behind }) => new(Id, behind.Automatic is { } auto && (auto.Waiting || auto.Install is not null) ? Level.Ok : Level.Warn, $"{behind.Installed}{Arrow}{behind.Newest}", Limit, Behind(behind)),
        (_, Reading<UpdateCheck>.Available { Value: var current }) => new(Id, Level.Ok, current.Installed.ToString(), Limit, "GitHub lists no newer daemon release"),
        var (_, unread) => VerdictText.Unknown(Id, Limit, unread.ReasonOrEmpty),
    };

    /// <summary>The verdict of the last full run, corrected by what happened after it: the update starts when that run has ended, and a person
    /// may have turned automatic updates off since.</summary>
    public static Verdict Since(Verdict recorded, Updates.UpdateReport report)
    {
        if (recorded.Id != Id || recorded.Basis?.EvaluatedAt is not { } evaluated)
        {
            return recorded;
        }

        return report.Last switch
        {
            { Outcome: Updates.UpdateRecord.Installed } done when done.At > evaluated => recorded with { Level = Level.Ok, Value = done.To, Reason = $"installed automatically or by hand after {done.From}" },
            { } failed when failed.At > evaluated => recorded with { Level = Level.Warn, Reason = $"the update to {failed.To} did not work and {failed.From} still runs: {failed.Reason}" },
            _ when !report.Automatic && recorded.Value.Contains(Arrow, StringComparison.Ordinal) => recorded with { Level = Level.Warn, Reason = "a newer release is out, and automatic updates are off" },
            _ => recorded,
        };
    }

    private static string Behind(UpdateCheck check)
    {
        if (check.Automatic is { } automatic)
        {
            return automatic.Install is null ? automatic.Reason : $"release {check.Newest} is out and is installed automatically after this run";
        }

        var day = check.Published.Map(at => string.Create(CultureInfo.InvariantCulture, $", published on {at.UtcDateTime:yyyy-MM-dd}")).ValueOr(string.Empty);
        return $"release {check.Newest} is out{day}; install it with Install daemon in the VS Code extension, or with install.sh (README)";
    }
}
