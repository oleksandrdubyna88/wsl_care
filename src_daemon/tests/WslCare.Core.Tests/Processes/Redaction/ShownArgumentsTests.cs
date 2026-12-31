using FluentAssertions;

using WslCare.Core.Processes.Redaction;

using static WslCare.Core.Tests.Processes.Redaction.RedactionCases;

namespace WslCare.Core.Tests.Processes.Redaction;

/// <summary>E15.S7 §2.5: what a view may show of a command line by DEFAULT — the program, the longest SAFE prefix of its arguments
/// (at most <c>processes.shownSafeArgs</c>), and how many arguments there are. A doubt ends the prefix; nothing past it is shown.</summary>
public sealed class ShownArgumentsTests
{
    private static ShownCommandLine Of(string[] argv, int safeArgs = SafeArgs, string name = "name-of-the-process", RedactionLimits? limits = null) =>
        ShownArguments.Of(name, argv, CommandLineRedaction.Redact(argv, limits ?? Limits), limits ?? Limits, safeArgs);

    [Fact]
    [Critical]
    public void A_value_after_a_flag_the_rule_does_not_know_is_never_shown_past_the_point_where_doubt_starts()
    {
        Of(["claude", "-p", "any text that is a prompt, free text"]).Should().Be(new ShownCommandLine("claude", ["-p"], 2));
    }
}
