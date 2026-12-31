using System.Text.Json;

using FluentAssertions;

using WslCare.Cli;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Hosting;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.Core.Systemd;
using WslCare.FakeTool;
using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// A DETACHED run end to end (E6.S1, plan §15j B2, §15k #0 / #2 / #15; the §16 E6.S1 acceptance): the BUILT CLI over a sandbox
/// with root claimed and a fake <c>systemctl</c>. <c>--detach</c> answers <c>accepted</c> and starts the template unit; the
/// unit's <c>act --request</c> (run here by the test, as systemd would) records under the pre-allocated run id; the timer
/// holding the lock makes the request record <c>refused</c> and remove itself; a stale request whose unit is gone is swept
/// <c>interrupted</c> by the next root run; without systemd a detach is refused with 69; a child that never exits is ended by
/// its own ceiling and the run still records and releases the lock.
/// </summary>
public sealed class DetachFlows
{
    private const string LinuxOnly = "a detached run is the distro's: covered on the Linux legs (and by hand in WSL)";

    private static ScenarioHome Home(string purpose)
    {
        var home = new ScenarioHome(purpose) { ClaimsRoot = true };
        home.Script(SystemdCommands.Journalctl, SystemdCommands.JournalDiskUsage.Arguments, 0, $"docker/{DockerFixture.Name}/journalctl-disk-usage.out");
        home.Script(SystemdCommands.Journalctl, ["--vacuum-time=30d"], 0, stderr: "Vacuuming done, freed 0B of archived journals from /var/log/journal.");
        home.Answer(new FakeAnswer(SystemdCommands.Systemctl, ["start", "--no-block"], 0, string.Empty, string.Empty) { Prefix = true });
        if (home.Paths is LinuxHostPaths linux)
        {
            Directory.CreateDirectory(linux.DistroPath("/run/systemd/system"));
        }

        return home;
    }

    /// <summary>The request files by name. Not through the hardened reader: that trusts root (or the euid of a process that
    /// claims root in a sandbox), and this test process claims nothing — the CLI child is what reads them for real.</summary>
    private static IReadOnlyList<string> Requests(ScenarioHome home) =>
        Directory.Exists(RunRequests.Directory(home.Paths)) ? [.. Directory.EnumerateFiles(RunRequests.Directory(home.Paths)).Select(Path.GetFileName).OfType<string>()] : [];

    private static HandOffReport Accepted(ChildResult result)
    {
        result.Exit.Should().Be((int)ExitCode.Ok, result.Stderr);
        var answer = JsonSerializer.Deserialize(result.Stdout, WslCareJsonContext.Default.HandOffReport)!;
        answer.Result.Should().Be("accepted");
        return answer;
    }

    /// <summary>E6.S1 review S1: under a root umask of 000 nothing the daemon writes may come out group or world writable — the
    /// request folder and request, the stop folder and marker, the state's folders, the history and a run's detail.</summary>
    [Fact]
    [Critical]
    public async Task Under_umask_000_nothing_the_daemon_writes_is_group_or_world_writable()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip(LinuxOnly);
            return;
        }

        using var home = Home("detach-umask-000");
        home.Answer(new FakeAnswer(SystemdCommands.Systemctl, ["stop"], 0, string.Empty, string.Empty) { Prefix = true });
        Accepted(await Umask000(home, "act", "A10", "--confirm", "--detach", "--json"));
        Requests(home).Should().ContainSingle();
        File.Delete(Path.Combine(RunRequests.Directory(home.Paths), Requests(home)[0]));
        (await Umask000(home, "act", "A10", "--confirm", "--json")).Exit.Should().Be((int)ExitCode.Ok);
        ReadContractScenes.Stage(home, "wedged");
        var wedged = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllBytes(RunningState.File(home.Paths)), WslCareJsonContext.Default.RunningFile)!.RunId.Text;
        var cgroup = Path.Combine(((LinuxHostPaths)home.Paths).ProcRoot, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), "cgroup");
        Directory.CreateDirectory(Path.GetDirectoryName(cgroup)!);
        File.WriteAllText(cgroup, "0::/system.slice/wsl-care.service\n");
        var stop = await Umask000(home, "act", "--stop", wedged, "--json");
        stop.Exit.Should().Be((int)ExitCode.Ok, stop.Stderr);

        var writable = Directory.EnumerateFileSystemEntries(home.Paths.StateDirectory, "*", SearchOption.AllDirectories).Prepend(home.Paths.StateDirectory)
            .Select(p => (Path: p, Mode: ModeOf(p)))
            .Where(e => (e.Mode & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0)
            .Select(e => $"{Path.GetRelativePath(home.SandboxRoot, e.Path)} {e.Mode}");
        writable.Should().BeEmpty("a root umask of 000 must not open the state to every account");
        Directory.Exists(StopMarkers.Directory(home.Paths)).Should().BeTrue("the stop folder was made");
        File.Exists(RunHistory.File(home.Paths)).Should().BeTrue("the act recorded");
    }

    private static UnixFileMode ModeOf(string path) => OperatingSystem.IsWindows() ? default : File.GetUnixFileMode(path);

    private static Task<ChildResult> Umask000(ScenarioHome home, params string[] args) =>
        ChildProcess.RunAsync("/bin/sh", ["-c", "umask 000 && exec \"$0\" \"$@\"", ChildProcess.BesideTheTests(CommandLine.BinaryName), .. args], home.Environment, home.WorkingDirectory);
}
