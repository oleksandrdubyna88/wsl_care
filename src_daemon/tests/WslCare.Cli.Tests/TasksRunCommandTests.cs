using FluentAssertions;

using WslCare.Core.Hosting;
using WslCare.Core.Processes;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// WR-D3 (PLAN_windows_runner.md §3.2, §3.3, §6): <c>tasks run &lt;watch|archive&gt; [--json]</c> through the whole program, in-process,
/// over a supervisor the test hands in — so nothing is started: the closed set of tasks and words, the worker named by this process's
/// own path with the table's arguments and the key's deadline, the worker's code passed through, exit 84 and one stderr line at the
/// deadline, the refusals. The real job is held by <c>Core.Tests/Processes/Win32JobControlTests</c>; the built binary by
/// <c>Scenarios/WindowsTasksRunFlows</c>.
/// </summary>
public sealed class TasksRunCommandTests
{
    private const string WindowsOnly = "a CliHost over a Windows layout is built on Windows only (its probe); the Linux legs run the refusal";

    [Fact]
    [Critical]
    public void The_worker_is_this_binary_s_own_watch_timer_and_its_code_is_the_exit()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new World("tasks-run-exit");
        var supervisor = new RecordingSupervisor(new WorkerOutcome.Exited(75));

        var (exit, stdout, stderr) = CliRun.Over(world.Host(supervisor), "tasks", "run", "watch", "--json");

        exit.Should().Be(75, "the worker's own code passes through (75: another run held the lock — a normal answer)");
        stdout.Should().BeEmpty("the worker's answer is on the inherited stdout; the supervisor adds nothing");
        var launch = supervisor.Launches.Should().ContainSingle().Subject;
        launch.Executable.Should().Be(World.Self);
        launch.Arguments.Should().Equal("watch", "--timer", "--json");
        launch.Deadline.Should().Be(TimeSpan.FromMinutes(10), "mcpWatchdog.runLimitMinutes, default 10");
        launch.DeadlineKey.Should().Be("mcpWatchdog.runLimitMinutes", "the deadline and its key come from ONE entry of the closed table");
        // The coai code round on WR-D3, finding 3: one line when supervision starts, one when it ends.
        stderr.TrimEnd().Split('\n').Select(l => l.TrimEnd('\r')).Should().Equal(
            $"wsl-care: tasks run watch: starting {World.Self} watch --timer --json in a kill-on-close job, deadline 10 min (mcpWatchdog.runLimitMinutes)",
            "wsl-care: tasks run watch: the worker exited 75");
    }

    /// <summary>WR-T2 own review (minor 2): an elevated supervisor refuses BEFORE the run-start sweep and starts no worker - for every
    /// task. The sweep retires folders and the worker would refuse itself anyway; neither should happen from a process the tasks never run as.</summary>
    [Theory]
    [Additional]
    [InlineData("watch")]
    [InlineData("archive")]
    [InlineData("cleanup")]
    public void An_elevated_supervisor_refuses_with_81_before_the_sweep_and_starts_no_worker(string task)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new World("tasks-run-elevated");
        var older = world.PlantVerified("an older copy", TimeSpan.FromDays(3));
        var running = world.PlantVerified("the copy this run comes from", TimeSpan.FromDays(1));
        var supervisor = new RecordingSupervisor(new WorkerOutcome.Exited(0));

        var (exit, stdout, stderr) = CliRun.Over(world.Host(supervisor, Path.Combine(running, Core.Scheduler.StagedCopies.ExeName), elevated: true), "tasks", "run", task, "--json");

        exit.Should().Be((int)ExitCode.NotAsRoot);
        stdout.Should().BeEmpty();
        stderr.Should().Contain($"tasks run {task}").And.Contain("elevated").And.Contain("Nothing was started");
        supervisor.Launches.Should().BeEmpty("no worker was started");
        Directory.Exists(older).Should().BeTrue("the staging sweep did not run: it would have retired the older copy");
    }

    private sealed class RecordingSupervisor(WorkerOutcome outcome, Action? onRun = null) : IWorkerSupervisor
    {
        public List<WorkerLaunch> Launches { get; } = [];

        public WorkerOutcome Run(WorkerLaunch launch, CancellationToken cancellationToken)
        {
            onRun?.Invoke();
            Launches.Add(launch);
            return outcome;
        }
    }

    private sealed class World(string purpose) : IDisposable
    {
        public const string Self = "C:\\Users\\user\\AppData\\Local\\wsl-care\\bin\\0123\\wsl-care.exe";

        private readonly TempRoot _root = new(purpose);

        private readonly FixedTimeProvider _clock = new();

        private WindowsHostPaths Paths => new(WindowsEnvironment.Sandboxed(_root.Path));

        public CliHost Host(IWorkerSupervisor supervisor, string self = Self, bool elevated = false)
        {
            var paths = Paths;
            return new CliHost(paths, new Core.Files.PhysicalFileSystem(paths) { OwnersAreThisProcess = true }, _clock, new RecordingCommandRunner())
            {
                Probe = new FakeProbe(HostSide.Windows, _clock),
                ProcessPath = () => self,
                Supervisor = supervisor,
                Privilege = new ProcessPrivilege(elevated, elevated ? "this process is elevated" : "this process is not elevated"),
            };
        }

        /// <summary>A verified staged copy in the sandbox's staging root: the exe's bytes under the folder their SHA-256 names, and a
        /// <c>stage.json</c> that agrees, staged <paramref name="ago"/> before the clock's now. Answers the digest folder.</summary>
        public string PlantVerified(string content, TimeSpan ago)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(content);
            var digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
            var folder = Path.Combine(Core.Scheduler.StagedCopies.Root(Paths), digest);
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, Core.Scheduler.StagedCopies.ExeName), bytes);
            var record = new Core.Scheduler.StageRecord("0.4.0", digest, _clock.GetUtcNow() - ago, "C:\\Users\\user\\.vscode\\extensions\\x\\bin\\wsl-care.exe");
            File.WriteAllText(Path.Combine(folder, Core.Scheduler.StageRecord.FileName), System.Text.Json.JsonSerializer.Serialize(record, Core.Json.WslCareJsonContext.Default.StageRecord));
            return folder;
        }

        public void Dispose() => _root.Dispose();
    }
}
