using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Processes.Policy;

namespace WslCare.Core.Tests.Actions;

/// <summary>The small parts the engine and the policy are built from: slot shapes, binding, the closed set of action ids,
/// the execution order, the privilege answer, the build detector.</summary>
public sealed class EnginePartsTests
{

    [Fact]
    [Critical]
    public void Binding_names_the_slot_a_value_does_not_fit_and_refuses_extra_values()
    {
        var template = JournalVacuum.Vacuum;

        template.Bind(["--vacuum-time=30d"]).Should().BeOfType<TemplateBinding.Bound>().Which.Arguments.Should().Equal("--vacuum-time=30d");
        template.Bind(["--vacuum-time=0d"]).Should().BeOfType<TemplateBinding.Refused>().Which.Reason.Should().Contain("keep must be --vacuum-time=<1..3650>d");
        template.Bind(["--vacuum-time=30d", "--all"]).Should().BeOfType<TemplateBinding.Refused>().Which.Reason.Should().Contain("more than the template has slots for");
        template.Bind([]).Should().BeOfType<TemplateBinding.Refused>().Which.Reason.Should().Contain("no value for keep");
    }

    [Theory]
    [Additional]
    [InlineData("dotnet build src/x.sln", true)]
    [InlineData("/usr/share/dotnet/dotnet test", true)]
    [InlineData("docker buildx build .", true)]
    [InlineData("docker compose build", true)]
    [InlineData("npm ci", true)]
    [InlineData("node /usr/lib/node_modules/npm/bin/npm-cli.js ci", true)]
    [InlineData("dotnet /usr/share/dotnet/sdk/10.0.100/MSBuild.dll /nodemode:1", false)]
    [InlineData("dotnet exec testhost.dll", false)]
    [InlineData("docker ps", false)]
    [InlineData("npm", false)]
    public void A_build_is_docker_build_dotnet_build_or_test_or_npm_ci(string commandLine, bool build)
    {
        IdleGate.IsBuild(commandLine).Should().Be(build);
    }

    [Fact]
    [Additional]
    public async Task An_actions_runner_lets_a_shared_collector_read_through_undeclared_and_still_refuses_any_undeclared_write()
    {
        // Gate finding #3: the read machinery an action borrows (the Docker collector) may run the collectors' shared READ
        // templates without every action re-declaring them; anything else it did not declare is still refused — and the
        // runner's policy judges every argv again either way.
        var runner = new WslCare.TestSupport.RecordingCommandRunner { Policy = CommandPolicy.Product };
        var action = new ScriptedAction("A10", []);
        var commands = new ActionCommands(action, runner, new TargetUserResult.None("machine-scoped"), []);
        var read = WslCare.Core.Docker.DockerCommands.Version.ToRequest();
        var write = new WslCare.Core.Processes.CommandRequest(["docker", "volume", "rm", new string('a', 64)], TimeSpan.FromMinutes(1));

        var readOutcome = await commands.AsRunner().RunAsync(read, CancellationToken.None);
        var writeOutcome = await commands.AsRunner().RunAsync(write, CancellationToken.None);

        readOutcome.Should().NotBeOfType<WslCare.Core.Processes.CommandOutcome.Refused>("docker version is a shared collector read");
        runner.Requests.Select(r => string.Join(' ', r.Argv)).Should().Equal(string.Join(' ', WslCare.Core.Docker.DockerCommands.Version.Argv));
        writeOutcome.Should().BeOfType<WslCare.Core.Processes.CommandOutcome.Refused>().Which.Reason.Should().Contain("declares no template");
        commands.Ran.Select(r => r.Outcome).Should().Equal("exited", "refused");
    }
}
