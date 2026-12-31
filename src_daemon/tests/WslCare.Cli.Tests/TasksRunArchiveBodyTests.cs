using System.Text.Json;
using System.Text.Json.Nodes;

using FluentAssertions;

using WslCare.Core.Actions.Engine;
using WslCare.Core.Collectors;
using WslCare.Core.Hosting;
using WslCare.Core.Json;
using WslCare.Core.Mcp;
using WslCare.Core.Processes;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// WR-D5 (PLAN_windows_runner.md §3.5, §6): the archive body of <c>tasks run archive</c>, whole program in-process. The supervisor the
/// test hands in records the worker the body chose AND runs that worker's argv through the same program over the same sandbox — so
/// what the body picks is what really happens to the session: a dry window previews and moves nothing, a real one archives, the
/// run lock is never taken, and a second archive is refused by the side's lease naming its holder. The real job is held by
/// <c>Core.Tests/Processes/Win32JobControlTests</c>; the built binary by <c>Scenarios/WindowsTasksRunFlows</c>.
/// </summary>
public sealed class TasksRunArchiveBodyTests : IDisposable
{
    private const string WindowsOnly = "the Windows side's archive over a Windows layout: the Windows legs";
    private const string Self = "C:\\Users\\user\\AppData\\Local\\wsl-care\\bin\\0123\\wsl-care.exe";
    private const string Transcript = "the transcript";

    private readonly SandboxHost _sandbox = new("tasks-run-archive-body");
    private readonly FixedTimeProvider _clock = new();
    private CliHost _host = null!;

    public void Dispose() => _sandbox.Dispose();

    /// <summary>WR-D5 own review M1: a layer in error makes the run observe-only, yet the loader still merges the other entries — so the
    /// machine layer's <c>dryRun</c> false and a week-old stamp would read "real". The body previews, names the observe-only reason, and
    /// never reaches the stamp.</summary>
    [Fact]
    [Critical]
    public void An_observe_only_configuration_previews_and_never_runs_archive_run()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        _ = Session();
        var baseFolder = Configured(dryRunOff: true);
        _sandbox.WriteUserConfig(new JsonObject { ["notAKeyOfThisProduct"] = 1, ["archive"] = new JsonObject { ["baseFolder"] = baseFolder } }.ToJsonString());
        StampedDaysAgo(8);
        var stamp = File.ReadAllBytes(DryRunWindow.File(_sandbox.Paths));
        var supervisor = new RunningSupervisor(() => _host);
        _host = Host(supervisor);
        _host.LoadConfig().IsObserveOnly.Should().BeTrue("the fixture must really be observe-only");

        var (_, _, stderr) = CliRun.Over(_host, "tasks", "run", "archive", "--json");

        supervisor.Launches.Should().ContainSingle().Which.Arguments.Should().Equal("archive", "preview", "--json");
        Lines(stderr).Should().Contain(l => l.Contains("tasks run archive: a dry run (observe-only", StringComparison.Ordinal));
        File.ReadAllBytes(DryRunWindow.File(_sandbox.Paths)).Should().Equal(stamp, "the stamp is not touched before the gate");
        Directory.GetFileSystemEntries(baseFolder).Should().BeEmpty();
    }

    private static IReadOnlyList<string> Lines(string text) => [.. text.TrimEnd().Split('\n').Select(l => l.TrimEnd('\r'))];

    private string Session()
    {
        var path = Path.Combine(_sandbox.Paths.Home, ".claude", "projects", "p", "s1.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Transcript);
        File.SetLastWriteTimeUtc(path, FixedTimeProvider.DefaultNow.UtcDateTime.AddDays(-40));
        return path;
    }

    /// <summary>The archive base in the sandbox, set in the user layer; <c>dryRun</c> (a key a user layer may only turn ON) in the machine layer.</summary>
    private string Configured(bool dryRunOff)
    {
        var baseFolder = Directory.CreateDirectory(Path.Combine(_sandbox.Root.Path, "archive-base")).FullName;
        _sandbox.WriteUserConfig(new JsonObject { ["archive"] = new JsonObject { ["baseFolder"] = baseFolder } }.ToJsonString());
        if (dryRunOff)
        {
            _sandbox.WriteMachineConfig(new JsonObject { ["dryRun"] = false }.ToJsonString());
        }

        return baseFolder;
    }

    private void StampedDaysAgo(int days)
    {
        Directory.CreateDirectory(_sandbox.Paths.StateDirectory);
        File.WriteAllBytes(DryRunWindow.File(_sandbox.Paths), JsonSerializer.SerializeToUtf8Bytes(new FirstTimerRun(Core.SchemaVersion.Current, _clock.GetUtcNow().AddDays(-days)), WslCareJsonContext.Default.FirstTimerRun));
    }

    private CliHost Host(IWorkerSupervisor supervisor, bool elevated = false) =>
        new(_sandbox.Paths, _sandbox.Files, _clock, new RecordingCommandRunner())
        {
            Probe = new FakeProbe(HostSide.Windows, _clock),
            ProcessPath = () => Self,
            Supervisor = supervisor,
            Privilege = new ProcessPrivilege(elevated, "a test says so"),
            WindowsProcesses = new NoClaude(),
        };

    private sealed class NoClaude : IWindowsProcessTable
    {
        public Reading<IReadOnlyList<WindowsProcessEntry>> List() => Reading.Of<IReadOnlyList<WindowsProcessEntry>>([new WindowsProcessEntry(10, 4, "explorer.exe")]);

        public WindowsProcessDetails Details(int pid) => WindowsProcessDetails.Unopenable("not asked");
    }
}
