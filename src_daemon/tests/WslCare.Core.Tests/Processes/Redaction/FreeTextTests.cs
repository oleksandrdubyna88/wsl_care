using FluentAssertions;

using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Processes.Redaction;

using static WslCare.Core.Tests.Processes.Redaction.RedactionCases;

namespace WslCare.Core.Tests.Processes.Redaction;

/// <summary>#228: an error line or a kernel line that a run record keeps shows no secret, and stays readable. Every secret is invented.</summary>
public sealed class FreeTextTests
{
    private const string Token = "ghp_AbCdEfGhIjKlMnOpQrStUvWxYz0123456789";

    [Theory]
    [Critical]
    [InlineData("fatal: unable to access 'https://me:hunter2@example.test/a.git/': 403", "hunter2")]
    [InlineData("remote rejected the token " + Token + ".", Token)]
    [InlineData("login failed, password: hunter2", "hunter2")]
    [InlineData("login failed, password:   hunter2", "hunter2")]
    [InlineData("sent Authorization: Bearer abc.def", "abc.def")]
    [InlineData("sent Authorization: Basic abcdef", "abcdef")]
    [InlineData("Killed process 12 (node) --token=hunter2 total-vm:1kB", "hunter2")]
    [InlineData("curl --password hunter2 failed", "hunter2")]
    [InlineData("bad config {\"token\":\"hunter2\"}", "hunter2")]
    [InlineData("bad config {\"token\": \"my hunter2 word\"} in a.json", "hunter2")]
    public void A_secret_in_a_sentence_is_not_shown(string text, string secret)
    {
        FreeText.Shown(text, Limits).Should().NotContain(secret).And.Contain(Redacted);
    }

    [Theory]
    [Additional]
    [InlineData("fatal: not a git repository (or any of the parent directories): .git")]
    [InlineData("could not read Password for 'https://example.test': terminal prompts disabled")]
    [InlineData("node invoked oom-killer: gfp_mask=0xcc0(GFP_KERNEL), order=0, oom_score_adj=0")]
    [InlineData("oom-kill:constraint=CONSTRAINT_MEMCG,nodemask=(null),cpuset=a.service,oom_memcg=/system.slice/a.service,task=node,pid=12,uid=0")]
    [InlineData("kworker/u64:2: page allocation failure: order:7, mode:0xcc0(GFP_KERNEL), nodemask=(null),cpuset=/,mems_allowed=0")]
    public void An_ordinary_line_stays_as_it_is(string text)
    {
        FreeText.Shown(text, Limits).Should().Be(text);
    }

    [Fact]
    [Critical]
    public void The_record_of_a_volume_removal_names_the_volume_and_hides_a_secret()
    {
        var id = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));

        CommandLineText.OwnCommand(["docker", "volume", "rm", id]).Should().Be($"docker volume rm {id}");
        CommandLineText.OwnCommand(["git", "clone", "https://me:hunter2@example.test/a.git"]).Should().NotContain("hunter2");
    }
}
