using FluentAssertions;

using WslCare.Core.Processes.Redaction;

using static WslCare.Core.Tests.Processes.Redaction.RedactionCases;

namespace WslCare.Core.Tests.Processes.Redaction;

/// <summary>E15.S7 after the Fable security review and the coai code round: each hole the reviewers MEASURED is a test that was red against the
/// first build — a flag-shaped token, a trailing <c>=</c>, a Windows <c>/switch:value</c>, the tails of a URL, a secret word followed by
/// a SPACE inside a script, attached short options, a Unicode line separator, a timeout that failed open, a Windows caller that could skip
/// the backstop. Every value is invented.</summary>
public sealed partial class SecurityReviewTests
{

    // A — the flag exemption was a hole --------------------------------------------------------------------------------
    [Theory]
    [Additional]
    [InlineData("-")]
    [InlineData("--")]
    public void A_token_that_merely_starts_with_dashes_is_redacted_and_never_shown_by_either_view(string dashes)
    {
        var argv = new[] { "tool", dashes + Blob48 };

        Shown(argv).Should().Be("tool <redacted>");
        ShownArguments.Of("tool", argv, CommandLineRedaction.Redact(argv, Limits), Limits, SafeArgs).Arguments.Should().BeEmpty();
    }

    [Fact]
    [Additional]
    public void A_secret_windows_switch_given_without_a_value_redacts_the_next_argument()
    {
        Shown("tool", "/password", "Hunter2Invented").Should().Be("tool /password <redacted>");
    }

    // D — the tails of a URL --------------------------------------------------------------------------------------------
    [Fact]
    [Critical]
    public void A_creds_shaped_or_random_path_segment_of_a_url_is_replaced_alone_and_its_neighbours_stay()
    {
        Shown("curl", "https://hooks.slack.example/services/T0000000/B0000000/q7Hn2Vx9LmT4bKd8RzY3wPc6")
            .Should().Be("curl https://hooks.slack.example/services/T0000000/B0000000/<redacted>");
        Shown("curl", "https://discord.example/api/webhooks/123456789012345678/" + Blob48 + Blob48[..20])
            .Should().Be("curl https://discord.example/api/webhooks/123456789012345678/<redacted>");
        Shown("curl", "https://files.example.invalid/" + GitHubToken + "/a.tgz").Should().Be("curl https://files.example.invalid/<redacted>/a.tgz");
    }

    [Fact]
    [Additional]
    public void A_fragment_is_judged_like_a_query_so_an_access_token_in_it_goes()
    {
        var shown = Shown("open", "https://app.example/cb#access_token=" + Blob48 + "&state=ok");

        shown.Should().Be("open https://app.example/cb#access_token=<redacted>&state=ok");
    }

    // coai 3 (argumentsTotal counts every non-empty argument) is ShownArgumentsTests.Empty_and_blank_arguments_never_enter_the_shown_prefix…

    // coai 2 — attached short-option credentials ---------------------------------------------------------------------------
    [Fact]
    [Additional]
    public void A_curl_user_and_an_sshpass_password_attached_to_their_option_are_redacted_and_the_option_stays()
    {
        Shown("curl", "-uuser:Pa55w0rdInvented", "https://x.example/").Should().Be("curl -u<redacted> https://x.example/");
        Shown("sshpass", "-pHunter2Invented", "ssh", "host").Should().Be("sshpass -p<redacted> ssh host");
    }

}
