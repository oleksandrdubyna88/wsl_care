using FluentAssertions;

using WslCare.Core.Processes.Redaction;

using static WslCare.Core.Tests.Processes.Redaction.RedactionCases;

namespace WslCare.Core.Tests.Processes.Redaction;

/// <summary>E15.S7 (todo/PLAN_disk_health.md, "E15.S7 design" §6): ONE rule judges every command line the daemon shows — a secret
/// in a positional argument, in a NAME=value, in a structured blob, in a URL, behind an innocent flag, as a bare high-entropy
/// token — and the replacement is always the single constant, never a prefix, a length or a part of the value.</summary>
public sealed class CommandLineRedactionTests
{

    // 6 (one invented case per creds family, design §2.3) -----------------------------------------------------------------
    [Theory]
    [Critical]
    [MemberData(nameof(CredsFamilies), MemberType = typeof(RedactionCases))]
    public void Every_creds_family_is_caught_by_its_shape_alone_with_the_entropy_floor_out_of_reach(string family, string token)
    {
        var outOfReach = Limits with { SecretMinChars = 100_000 };

        CommandLineRedaction.Shown(["tool", token], outOfReach).Should().Be("tool <redacted>", $"the {family} shape");
    }

    // 13 ------------------------------------------------------------------------------------------------------------
    [Theory]
    [Additional]
    [InlineData("/home/user/.vscode-server/bin/9c1e7a3f5b2d8406a1f93c7e5b2d84a06f1e9c3b/node")]
    [InlineData("--add-dir=/home/user/git/project-tokenizer")]
    [InlineData("@playwright/mcp@latest")]
    [InlineData("ubuntu-24.04-20260101")]
    [InlineData("sourceGeneratorExecutionPreference")]
    [InlineData("rovodev-ide-vscode")]
    [InlineData("--sourceGeneratorExecutionPreference")]
    [InlineData("--devKitDependencyPath")]
    public void Paths_npm_specs_versions_flags_and_plain_identifiers_are_shown_as_they_are(string argument)
    {
        Shown("tool", argument).Should().Be("tool " + argument);
    }

    // 16 ------------------------------------------------------------------------------------------------------------
    [Fact]
    [Critical]
    public void A_cut_after_a_long_secret_ends_in_the_constant_or_a_prefix_of_it_never_in_the_secret()
    {
        var secret = string.Concat(Enumerable.Repeat(Blob48, 7))[..300];
        var filler = "/" + new string('a', 190);

        var shown = CommandLineRedaction.Shown(["node", filler, secret], Limits);

        shown.Should().HaveLength(Limits.ShownChars);
        Redacted.Should().StartWith(shown[(shown.LastIndexOf(' ') + 1)..], "the cut can only shorten the constant");
        shown.Should().NotContain(Blob48[..4]);
    }

    // 18 ------------------------------------------------------------------------------------------------------------
    [Fact]
    [Additional]
    public void Escape_bidi_override_and_a_lone_surrogate_become_question_marks_in_a_shown_argument()
    {
        Shown("x", "a\u001b[31m", "\u202e", "\ud800").Should().Be("x a?[31m ? ?");
    }

    // 23 ------------------------------------------------------------------------------------------------------------
    [Fact]
    [Critical]
    public void An_argument_over_the_judged_limit_is_replaced_whole_without_being_judged()
    {
        Shown("x", new string('a', 5000)).Should().Be("x <redacted>");
    }

    // The fixture ------------------------------------------------------------------------------------------------------
    [Fact]
    [Critical]
    public void Every_line_of_the_realistic_leaks_fixture_is_shown_as_its_expected_text()
    {
        var cases = FixtureLines();

        cases.Should().HaveCountGreaterThan(15, "the fixture holds a case for every real shape");
        foreach (var (arm, argv, expected) in cases)
        {
            Shown(argv).Should().Be(expected, $"the line of arm {arm}: {string.Join(' ', argv)}");
        }
    }
}
