using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Mcp;
using WslCare.Core.Processes;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Processes;

/// <summary>
/// WR-D3 on the Windows legs (PLAN_windows_runner.md §3.3, §6): the real job, read back through Win32 — its handle is not inheritable,
/// it is kill-on-close with no breakaway — and the real supervisor over the test's OWN helper tree: a Windows PowerShell worker that
/// starts a <c>ping.exe</c> grandchild and writes both pids and creation times (<see cref="JobHelperTree"/>). After the deadline (and after a cancellation) both processes, held by
/// their own handles from the moment they were seen — pid AND creation time — must have exited. Nothing else is started, signalled or
/// looked up: whatever is still alive at the end of a test is one of these two, ended through the handle the test holds.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed partial class Win32JobControlTests
{
    private const string WindowsOnly = "the Job Object is Windows'; the distro's binary supervises no task";

    [Fact]
    [Critical]
    public async Task A_child_and_its_grandchild_are_gone_after_the_deadline()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var root = new TempRoot("job-deadline");
        using var tree = new JobHelperTree(Path.Combine(root.Path, "pids.txt"));
        var supervisor = new JobSupervisor(new Win32JobControl(), new Win32Boot());

        var run = Task.Run(() => supervisor.Run(Launch(tree, TreeDeadline), CancellationToken.None));
        var seen = await tree.SeenAsync(SeenCeiling);
        var outcome = await run.WaitAsync(TimeSpan.FromSeconds(90), TestContext.Current.CancellationToken);

        seen.Should().BeEmpty("both helpers are held by pid AND creation time while the job still holds them");
        outcome.Should().Be(new WorkerOutcome.DeadlinePassed(TreeDeadline));
        (await tree.AllExitedAsync(TimeSpan.FromSeconds(10))).Should().BeTrue($"the worker and its grandchild are gone after the deadline: {tree.Describe()}");
        tree.ExitCodes().Should().AllBeEquivalentTo(unchecked((int)JobSupervisor.EndedExitCode), "both were ended by the job, not by themselves");
    }

    [Fact]
    [Critical]
    public async Task A_cancelled_run_closes_the_job_and_its_whole_tree_goes_with_it()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var root = new TempRoot("job-cancel");
        using var tree = new JobHelperTree(Path.Combine(root.Path, "pids.txt"));
        using var cancel = new CancellationTokenSource();
        var supervisor = new JobSupervisor(new Win32JobControl(), new Win32Boot());

        var run = Task.Run(() => supervisor.Run(Launch(tree, TimeSpan.FromMinutes(5)), cancel.Token));
        var seen = await tree.SeenAsync(SeenCeiling);
        await cancel.CancelAsync();
        var outcome = await run.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        seen.Should().BeEmpty("both helpers are held by pid AND creation time");
        outcome.Should().Be(new WorkerOutcome.Cancelled());
        (await tree.AllExitedAsync(TimeSpan.FromSeconds(10))).Should().BeTrue($"closing the kill-on-close job ends the worker and its grandchild: {tree.Describe()}");
    }

    [Fact]
    [Additional]
    public void A_worker_that_exits_by_itself_answers_its_own_code()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);

        var outcome = new JobSupervisor(new Win32JobControl(), new Win32Boot()).Run(new WorkerLaunch(Cmd, ["/d", "/c", "exit 7"], TimeSpan.FromSeconds(60), "test.deadline"), CancellationToken.None);

        outcome.Should().Be(new WorkerOutcome.Exited(7));
    }

    [Fact]
    [Additional]
    public void A_standard_handle_this_process_does_not_have_is_simply_not_passed()
    {
        var copies = new Dictionary<int, Reading<nint>> { [-10] = Reading.Of<nint>(0), [-11] = Reading.Of<nint>(21), [-12] = Reading.Of<nint>(22) };

        Win32JobControl.StandardCopies(which => copies[which], _ => throw new InvalidOperationException("nothing is closed on success"))
            .Should().BeOfType<Reading<nint[]>.Available>().Which.Value.Should().Equal(0, 21, 22);
    }

    private static readonly TimeSpan TreeDeadline = TimeSpan.FromSeconds(30);

    /// <summary>Shorter than <see cref="TreeDeadline"/> (M1 of the review): the helper's line is read while the job still holds both.</summary>
    private static readonly TimeSpan SeenCeiling = TimeSpan.FromSeconds(20);

    private static string Cmd => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    private static WorkerLaunch Launch(JobHelperTree tree, TimeSpan deadline) => new(JobHelperTree.Executable, tree.Arguments, deadline, "test.deadline");
}
