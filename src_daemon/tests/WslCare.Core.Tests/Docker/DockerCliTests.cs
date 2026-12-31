using FluentAssertions;

using WslCare.Core.Docker;
using WslCare.Core.Processes;

namespace WslCare.Core.Tests.Docker;

/// <summary>
/// Every way Docker can fail to answer becomes a NAMED failure with a reason (plan §15b #7). The stderr texts
/// are Docker's own, measured 2026-10-02 against Docker 29.6.1 on Linux and Windows.
/// </summary>
public sealed class DockerCliTests
{
    private static readonly ToolCommand Df = DockerCommands.SystemDf;

    [Fact]
    [Critical]
    public void A_policy_refusal_and_a_cut_answer_are_named_and_never_read()
    {
        DockerCli.Classify(Df, new CommandOutcome.Refused("no")).Should().BeOfType<DockerAnswer.Failed>().Which.Problem.Kind.Should().Be(DockerFailure.Refused);
        DockerCli.Classify(Df, new CommandOutcome.Exited(0, new CapturedText("{\"Type\":", true), CapturedText.Empty, TimeSpan.Zero))
            .Should().BeOfType<DockerAnswer.Failed>().Which.Problem.Kind.Should().Be(DockerFailure.Unparseable);
    }
}
