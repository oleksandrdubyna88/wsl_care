using FluentAssertions;

using WslCare.Core.Archive;
using WslCare.Core.BuildOutput;
using WslCare.Core.Hosting;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>The two verbs that A24 starts as the account (#241).</summary>
public sealed class BuildOutputCommandTests : IDisposable
{
    private readonly LinuxSandbox _sandbox = new("build-output-cli");

    public void Dispose() => _sandbox.Dispose();

    [Fact]
    [Critical]
    public void Root_never_looks_or_cleans_and_a_cleaning_needs_the_run_it_belongs_to()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the two verbs work inside Linux only, with its own system calls; the Windows binary refuses them");
        var host = new CliHost(_sandbox.Paths, _sandbox.Files, new FixedTimeProvider(), new RecordingCommandRunner());
        var root = host with { Privilege = new ProcessPrivilege(true, "a test says so") };

        CliRun.Over(root, "build-output", "scan", "--json").Exit.Should().Be((int)ExitCode.NotAsRoot);
        CliRun.Over(root, "build-output", "clean", "--run-id", "20261006T120000Z-42", "--budget-seconds", "60", "--json").Exit.Should().Be((int)ExitCode.NotAsRoot);
        CliRun.Over(host, "build-output", "clean", "--budget-seconds", "60", "--json").Exit.Should().Be((int)ExitCode.Usage);
        BuildOutputAnswers.Clean(CliRun.Over(host, "build-output", "clean", "--run-id", "20261006T120000Z-42", "--budget-seconds", "60", "--json").Stdout, "20261006T120000Z-42")
            .Should().BeOfType<ChildAnswer<BuildOutputCleanReport>.Valid>("root reads this answer");
        CliRun.Over(host, "build-output", "scan", "--json").Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().ContainSingle("root reads one line").Which.Should().Contain("\"projects\":0");
    }
}
