using WslCare.Core.Processes.Redaction;

namespace WslCare.Core.Processes.Policy;

/// <summary>
/// A command that the product starts itself, as messages and records name it: whole, and redacted by the one rule (#228).
/// </summary>
/// <remarks>A full object id stays only at a place where the matching template of the product takes an id and nothing else
/// (<see cref="SlotKind.Hex"/>): the product read the id from Docker, and the record of a removal must name what was removed. The same
/// digest at any other place, and in any other command, is judged like everything else.</remarks>
public static class OwnCommandText
{
    private static readonly SlotKind.Hex FullId = new(64);

    public static string Of(IReadOnlyList<string> argv)
    {
        var template = argv.Any(FullId.Accepts) ? CommandCatalogue.Product.MatchMachine(argv) : null;
        return string.Join(' ', CommandLineRedaction.Redact(argv, RedactionLimits.Current, i => i > 0 && FullId.Equals(template?.KindAt(i - 1))));
    }
}
