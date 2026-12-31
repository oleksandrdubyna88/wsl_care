using FluentAssertions;

using WslCare.Core.Processes;

namespace WslCare.Core.Tests.Processes;

/// <summary>Plan §15r D8 and risk consult 9/9.4 — what E9.S4 asks of the launcher: a streamed line is a step of the run, a
/// self-invocation's stdin reads end-of-file, and whoever asked hears the started child's pid.</summary>
public sealed partial class ProcessCommandRunnerTests
{

    /// <summary>9/9.4 #2: a self-invocation never reads this process's stdin (a terminal when a person runs <c>act</c>): a child
    /// that waits for a line on stdin reads end-of-file at once.</summary>
    [Fact]
    [Additional]
    public async Task A_child_whose_stdin_is_closed_reads_end_of_file_at_once()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "a shell's read builtin: the Linux legs");
        var request = new CommandRequest(Shell("read line; echo \"read [$line]\""), TimeSpan.FromSeconds(30)) { StdinClosed = true };

        var outcome = await Runner.RunAsync(request, TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<CommandOutcome.Exited>().Which.Stdout.Text.Trim().Should().Be("read []");
    }

    /// <summary>Plan §15r E9.S4 own review round S-M1: a child killed at its ceiling is told to whoever asked BEFORE its tree is
    /// killed — it still lives then, so the archive can look up the worker under its launcher while the tree is whole.</summary>
    [Theory]
    [Additional]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_child_killed_at_its_ceiling_is_told_before_the_kill_while_it_still_lives(bool streamed)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "a shell that sleeps, and /proc: the Linux legs");
        var told = 0;
        var alive = false;
        var request = new CommandRequest(Shell("sleep 30"), TimeSpan.FromMilliseconds(300))
        {
            OnKilling = pid =>
            {
                told = pid;
                alive = Directory.Exists($"/proc/{pid}");
            },
        };

        var outcome = streamed
            ? await Runner.StreamAsync(request, _ => { }, TestContext.Current.CancellationToken)
            : await Runner.RunAsync(request, TestContext.Current.CancellationToken);

        outcome.Should().BeOfType<CommandOutcome.TimedOut>();
        told.Should().BePositive("the kill is told");
        alive.Should().BeTrue("it is told while the child still lives");
    }
}
