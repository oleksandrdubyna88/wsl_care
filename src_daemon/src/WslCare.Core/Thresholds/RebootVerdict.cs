using WslCare.Core.Collectors;
using WslCare.Core.Health;

namespace WslCare.Core.Thresholds;

/// <summary><c>host.rebootRequired</c>, PURE: the system asks for a restart (#256).</summary>
public static class RebootVerdict
{
    public const string Id = "host.rebootRequired";

    private const int PackagesShown = 10;
    private const string Limit = "warn when the system asks for a restart";
    private const string Asked = "updates take effect after a restart";

    public static Verdict Evaluate(Reading<RebootNotice> notice) => notice switch
    {
        Reading<RebootNotice>.Available { Value: { Required: true, Packages: var packages } } => new(Id, Level.Warn, "yes", Limit, packages.Count > 0 ? $"{Asked}: {VerdictText.Shown(packages, PackagesShown, p => p)}" : Asked),
        Reading<RebootNotice>.Available => new(Id, Level.Ok, "no", Limit, "the system asks for no restart"),
        var unread => VerdictText.Unknown(Id, Limit, unread.ReasonOrEmpty),
    };
}
