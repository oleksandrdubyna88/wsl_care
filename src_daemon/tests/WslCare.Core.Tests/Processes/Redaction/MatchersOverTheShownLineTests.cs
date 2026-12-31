using FluentAssertions;

using WslCare.Core.Actions.BuildServers;
using WslCare.Core.Actions.Engine;

namespace WslCare.Core.Tests.Processes.Redaction;

/// <summary>E15.S7 §1, road R8: three matchers read the SHOWN command line as input — <c>AgentOrphans.Script</c> (the word after the
/// program when it starts with <c>/</c>), <c>IdleGate.IsBuild</c> and <c>BuildServerShutdown.IsDotnetBuild</c> (a split on spaces).
/// The widened rule must keep paths and program words intact, or they regress: their answers over the captured tree's 51 processes
/// are frozen in <c>fixtures/redaction/matchers-before-e15s7.txt</c>, taken on <c>a432e970</c> with the OLD rule.</summary>
public sealed class MatchersOverTheShownLineTests
{

    [Theory]
    [Additional]
    [InlineData(new[] { "dotnet", "build", "/home/user/git/project-a/x.sln" }, true)]
    [InlineData(new[] { "dotnet", "test", "--no-build", "/home/user/git/project-a/tests" }, true)]
    [InlineData(new[] { "/usr/bin/docker", "buildx", "build", "-t", "image:latest", "." }, true)]
    [InlineData(new[] { "npm", "ci" }, true)]
    [InlineData(new[] { "/usr/share/dotnet/dotnet", "/usr/share/dotnet/sdk/10.0.100/MSBuild.dll", "/nodeReuse:true" }, false)]
    [InlineData(new[] { "node", "/home/user/git/project-a/server.js", "--port=80" }, false)]
    public void A_build_command_line_is_still_recognised_after_the_widened_rule_has_shown_it(string[] argv, bool isBuild)
    {
        var shown = WslCare.Core.Processes.Redaction.CommandLineRedaction.Shown(argv, RedactionCases.Limits);

        IdleGate.IsBuild(shown).Should().Be(isBuild, shown);
        BuildServerShutdown.IsDotnetBuild(shown).Should().Be(argv[0].EndsWith("dotnet", StringComparison.Ordinal) && argv[1] is "build" or "test", shown);
    }
}
