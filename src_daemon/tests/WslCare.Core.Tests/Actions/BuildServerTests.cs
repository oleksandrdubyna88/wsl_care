using FluentAssertions;

using WslCare.Core.Actions.BuildServers;
using WslCare.Core.Collectors;
using WslCare.Core.Records;

namespace WslCare.Core.Tests.Actions;

/// <summary>
/// A3 (E3.S3): <c>dotnet build-server shutdown</c> as the target user — the servers it previews (the
/// <c>dotnet-build-servers</c> family, the target user's only), its refusal while a <c>dotnet build|test|run</c> is alive (a
/// button too), the re-check just before the command, the skip when <c>dotnet</c> is not installed or nothing runs, the
/// timer's <c>buildServers.idleHours</c> trigger, and the measured result (which servers are gone after).
/// </summary>
public sealed class BuildServerTests : IDisposable
{
    private readonly UserWorld _world = new("a3");
    private readonly BuildServerShutdown _action = new();

    public void Dispose() => _world.Dispose();

    private static ProcessEntry Server(int pid, double ageHours, string user = "me") =>
        UserWorld.Process(pid, "/usr/share/dotnet/dotnet /usr/share/dotnet/sdk/10.0.100/MSBuild.dll /nodemode:1 /nodeReuse:true", family: BuildServerShutdown.Family, ageHours: ageHours, user: user);

    [Theory]
    [Critical]
    [InlineData("dotnet build -c Release")]
    [InlineData("/usr/bin/dotnet test tests/x.csproj")]
    [InlineData("dotnet run --project src/app")]
    public async Task A_living_dotnet_build_test_or_run_refuses_a3_for_a_button_too(string build)
    {
        _world.Tool("dotnet");
        _world.Processes.AddRange([Server(10, 5), UserWorld.Process(20, build)]);
        var context = _world.Context(RunTrigger.Manual);

        var preview = await _action.PreviewAsync(context, _world.Commands(_action, context), CancellationToken.None);

        preview.Refusal.Should().Contain("a dotnet build is alive").And.Contain(build);
    }

    [Fact]
    [Additional]
    public async Task A_build_that_starts_between_the_preview_and_the_run_stops_the_run_before_any_command()
    {
        _world.Tool("dotnet");
        _world.Processes.Add(Server(10, 5));
        var context = _world.Context(RunTrigger.Cli);
        var commands = _world.Commands(_action, context);
        var preview = await _action.PreviewAsync(context, commands, CancellationToken.None);
        _world.Processes.Add(UserWorld.Process(21, "dotnet test"));

        var run = await _action.RunAsync(context, preview, commands, CancellationToken.None);

        run.Count.Should().Be(0);
        run.Succeeded.Should().BeTrue("nothing failed: nothing was asked");
        run.Notes.Should().ContainSingle(n => n.Contains("started since the preview"));
        _world.Runner.Requests.Should().BeEmpty();
    }
}
