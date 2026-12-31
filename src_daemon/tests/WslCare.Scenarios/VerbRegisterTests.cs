using FluentAssertions;

using WslCare.Cli;

namespace WslCare.Scenarios;

/// <summary>
/// The register is DERIVED: the verbs come from <see cref="CommandLine.Commands"/>, never from a list
/// typed here, and each one is run against the built CLI and looked up in the flow catalogue.
/// </summary>
public sealed class VerbRegisterTests
{

    public static TheoryData<string> RegisteredUsages => [.. CommandLine.Commands.Select(c => c.Usage)];

    [Theory]
    [Critical]
    [MemberData(nameof(RegisteredUsages))]
    public async Task Every_registered_verb_runs_its_example_against_the_built_cli_without_crashing(string usage)
    {
        var command = CommandLine.Commands.Single(c => c.Usage == usage);
        using var home = new ScenarioHome("register");

        var result = await home.RunAsync(command.Example);

        // 0, the usage refusal, or act's documented refusal of an unprivileged run (plan §15c #0 — the harness is not root) —
        // or, where the harness IS root (the GitHub Windows runner is elevated), act --request's named no-op for a run no request
        // names (E6.S1, CI run 37223302838): never the internal-error code, never an interruption, never a .NET crash.
        result.Exit.Should().BeOneOf([(int)ExitCode.Ok, (int)ExitCode.Usage, (int)ExitCode.NeedsRoot, (int)ExitCode.RequestGone, (int)ExitCode.NotAsRoot], $"\"wsl-care {string.Join(' ', command.Example)}\" is the example of {usage}; stderr: {result.Stderr}");
        result.Stderr.Should().NotContain("internal error").And.NotContain("Unhandled exception");
    }
}
