using WslCare.Core.Config;
using WslCare.Core.Collectors.Procfs;

namespace WslCare.Core.Processes.Redaction;

/// <summary>The three numbers the rule needs. The rule itself takes them as arguments; <see cref="Current"/> reads them from the
/// configuration in force, for the callers that hold no numbers of their own: the shortest token the entropy test judges, the longest argument judged at all, the cut of a shown line.</summary>
public sealed record RedactionLimits(int SecretMinChars, int MaxJudgedArgChars, int ShownChars)
{
    /// <summary>The numbers of the keys in force: where the arguments of the rule come from.</summary>
    public static RedactionLimits Current => new(
        Tuning.Current.Int(ConfigKeys.Processes.SecretMinChars),
        Tuning.Current.Int(ConfigKeys.Processes.MaxJudgedArgChars),
        Tuning.Current.Int(ConfigKeys.Processes.ShownCommandChars));
}

/// <summary>
/// E15.S7 (todo/PLAN_disk_health.md, "E15.S7 design" §2): ONE pure function judges every command line the product shows or stores, on
/// both binaries. No I/O and no configuration read inside. The replacement is always the single constant <see cref="Redacted"/> —
/// never a length, a prefix or a part of the value — and the join is cut AFTER the rule, on a rune boundary, so a cut can only shorten
/// the constant.
/// </summary>
public static class CommandLineRedaction
{
    /// <summary>The only replacement there is.</summary>
    public const string Redacted = "<redacted>";

    /// <summary>The arguments as the view may show them: each judged by <see cref="ArgumentJudge"/> in the context of the argument
    /// before it and the program (the first argument's file name), then made printable.</summary>
    public static IReadOnlyList<string> Redact(IReadOnlyList<string> argv, RedactionLimits limits) => Redact(argv, limits, static _ => false);

    /// <summary>The same, but an argument at a place that <paramref name="known"/> names is shown without being judged.</summary>
    internal static IReadOnlyList<string> Redact(IReadOnlyList<string> argv, RedactionLimits limits, Func<int, bool> known)
    {
        var program = argv.Count > 0 ? CommandLineText.FileNameOf(argv[0]) : string.Empty;
        return [.. argv.Select((argument, i) => ShownText.Printable(known(i) ? argument : ArgumentJudge.Judge(argument, i > 0 ? argv[i - 1] : string.Empty, program, limits)))];
    }

    /// <summary>The argv as one line: redacted, joined, then cut to <see cref="RedactionLimits.ShownChars"/>.</summary>
    public static string Shown(IReadOnlyList<string> argv, RedactionLimits limits) => Line(Redact(argv, limits), limits);

    /// <summary>Arguments the rule already judged, joined and cut — for a caller that needs both the arguments and the line and must not
    /// judge twice.</summary>
    public static string Line(IReadOnlyList<string> redacted, RedactionLimits limits) => Cut(string.Join(' ', redacted), limits.ShownChars);

    /// <summary>The first <paramref name="chars"/> characters, ending before a surrogate pair the cut would split.</summary>
    internal static string Cut(string line, int chars) =>
        line.Length <= chars ? line : line[..(chars > 0 && char.IsHighSurrogate(line[chars - 1]) ? chars - 1 : chars)];
}
