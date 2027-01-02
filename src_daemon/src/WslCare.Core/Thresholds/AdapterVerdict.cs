using WslCare.Core.Collectors;
using WslCare.Core.Health;

namespace WslCare.Core.Thresholds;

/// <summary><c>gpu.adapters</c>, PURE: a display adapter with a Device Manager problem code. Each code but 0 is critical, as in the
/// extension's own alert: programs then fall back to the processor without a word.</summary>
public static class AdapterVerdict
{
    public const string Id = "gpu.adapters";

    private const string Limit = "critical: a problem code other than 0";

    public static Verdict Evaluate(Reading<IReadOnlyList<DisplayAdapter>> adapters) => adapters switch
    {
        Reading<IReadOnlyList<DisplayAdapter>>.Available { Value: var list } => Judged(list),
        var unread => VerdictText.Unknown(Id, Limit, unread.ReasonOrEmpty),
    };

    private static Verdict Judged(IReadOnlyList<DisplayAdapter> adapters)
    {
        var broken = adapters.SelectMany(a => a.ProblemCode is Reading<int>.Available { Value: not 0 and var code } ? [$"{a.Name}: code {VerdictText.Number(code)}, {DeviceProblems.MeaningOf(code)}"] : Array.Empty<string>()).ToList();
        var unread = adapters.Where(a => !a.ProblemCode.IsAvailable).Select(a => $"{a.Name}: {a.ProblemCode.ReasonOrEmpty}").ToList();
        return (broken.Count, unread.Count, adapters.Count) switch
        {
            ( > 0, _, _) => new(Id, Level.Critical, string.Join("; ", broken), Limit, "a display adapter does not work, so programs may use the processor instead"),
            (_, > 0, _) => VerdictText.Unknown(Id, Limit, string.Join("; ", unread)),
            (_, _, 0) => new(Id, Level.Ok, "none", Limit, "Windows reports no display adapter"),
            _ => new(Id, Level.Ok, $"{VerdictText.Number(adapters.Count)} working", Limit, "the display adapters, as Windows reports them"),
        };
    }
}
