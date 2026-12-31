using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

using FluentAssertions;
using WslCare.Core.Hosting;
using WslCare.Core.Scheduler;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// WR-D1 (PLAN_windows_runner.md §3.2, §6): <c>tasks render &lt;watch|archive&gt; [--json]</c> through the whole program, in-process —
/// the Windows binary's verb (refused on the distro's, as <c>watch</c> is refused on Windows), its answer naming the user's SID and
/// this process's own path, <c>registrable</c> only for a verified staged copy, and the Windows dry state read without a write.
/// The SID and the process path come through the host's seams; nothing real is read, registered or started.
/// </summary>
public sealed class TasksCommandTests
{
    private const string Sid = "S-1-5-21-1000000000-2000000000-3000000000-1001";

    private const string WindowsOnly = "a CliHost over a Windows layout is built on Windows only (its probe); the Linux legs run the refusal";

    private static readonly byte[] ExeBytes = Encoding.UTF8.GetBytes("not a real executable: the bytes the render hashes");

    private static readonly string Digest = Convert.ToHexStringLower(SHA256.HashData(ExeBytes));

    /// <summary>WR-T2 (coai plan round 4663beda, finding 0): a principal that is not a user account, or an elevated process, is never
    /// registrable — for every task. The Entra ID shape (<c>S-1-12-1-…</c>) is a real user and stays registrable.</summary>
    [Theory]
    [Critical]
    [InlineData("watch", "S-1-5-18", false, "must be a user account")]
    [InlineData("cleanup", "S-1-5-18", false, "must be a user account")]
    [InlineData("cleanup", "S-1-5-19", false, "must be a user account")]
    [InlineData("cleanup", "S-1-5-32-544", false, "must be a user account")]
    [InlineData("archive", "S-1-5-80-0-0-0-0-0", false, "must be a user account")]
    [InlineData("cleanup", "S-1-12-1-1-2-3-4", true, "")]
    [InlineData("cleanup", Sid, true, "")]
    public void A_principal_that_is_not_a_user_account_is_not_registrable(string task, string sid, bool registrable, string reasonPart)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new WindowsWorld("tasks-render-sid");
        var exe = world.Stage();

        var (exit, stdout, stderr) = CliRun.Over(world.Host(exe) with { UserSid = () => sid }, "tasks", "render", task, "--json");

        exit.Should().Be((int)ExitCode.Ok, stderr);
        var answer = JsonNode.Parse(stdout)!;
        answer["registrable"]!.GetValue<bool>().Should().Be(registrable, answer["reason"]!.GetValue<string>());
        if (!registrable)
        {
            answer["reason"]!.GetValue<string>().Should().Contain(reasonPart).And.Contain(sid);
        }
    }

    [Theory]
    [Additional]
    [InlineData("watch")]
    [InlineData("cleanup")]
    public void An_elevated_render_is_not_registrable_but_still_shows_the_xml(string task)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new WindowsWorld("tasks-render-elevated");
        var exe = world.Stage();

        var (exit, stdout, stderr) = CliRun.Over(world.Host(exe) with { Privilege = new ProcessPrivilege(true, "this process is elevated") }, "tasks", "render", task, "--json");

        exit.Should().Be((int)ExitCode.Ok, stderr);
        var answer = JsonNode.Parse(stdout)!;
        answer["registrable"]!.GetValue<bool>().Should().BeFalse();
        answer["reason"]!.GetValue<string>().Should().Contain("elevated");
        answer["xml"]!.GetValue<string>().Should().Contain($"<Arguments>tasks run {task} --json</Arguments>");
    }

    /// <summary>A Windows layout under a temporary root, the product's file system over it, a staged copy on request.</summary>
    private sealed class WindowsWorld : IDisposable
    {
        public WindowsWorld(string purpose)
        {
            Root = new TempRoot(purpose);
            Paths = new WindowsHostPaths(WindowsEnvironment.Sandboxed(Root.Path));
            Files = new Core.Files.PhysicalFileSystem(Paths) { OwnersAreThisProcess = true };
        }

        public TempRoot Root { get; }

        public WindowsHostPaths Paths { get; }

        public Core.Files.PhysicalFileSystem Files { get; }

        /// <summary>A copy at <c>&lt;stagingRoot&gt;\&lt;digest&gt;\wsl-care.exe</c> with an agreeing stage.json; its path.</summary>
        public string Stage()
        {
            var folder = Path.Combine(StagedCopies.Root(Paths), Digest);
            Directory.CreateDirectory(folder);
            var exe = Path.Combine(folder, StagedCopies.ExeName);
            File.WriteAllBytes(exe, ExeBytes);
            var version = StagedCopies.ReleaseOf(Program.VersionText);
            File.WriteAllText(Path.Combine(folder, StageRecord.FileName), $$"""{ "version": "{{version}}", "sha256": "{{Digest}}", "stagedAtUtc": "2026-10-11T08:00:00+00:00", "source": "C:\\ext\\bin\\wsl-care.exe" }""");
            return exe;
        }

        public void WriteMachineConfig(string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Paths.MachineConfigFile)!);
            File.WriteAllText(Paths.MachineConfigFile, json);
        }

        public CliHost Host(string processPath)
        {
            var clock = new FixedTimeProvider();
            return new CliHost(Paths, Files, clock, new RecordingCommandRunner())
            {
                Probe = new FakeProbe(HostSide.Windows, clock),
                UserSid = () => Sid,
                ProcessPath = () => processPath,
                // The Windows CI runner is ELEVATED: a render test pins its privilege and never inherits the runner's (the guard is the product's).
                Privilege = new ProcessPrivilege(false, "a test says this process is not elevated"),
            };
        }

        public void Dispose() => Root.Dispose();
    }
}
