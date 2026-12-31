using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Files;
using WslCare.Core.Json;
using WslCare.Core.Mcp;
using WslCare.Core.Status;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// Plan E14 S1 through the CLI, in-process: <c>status</c> over a COPY of the captured 2026-10-02 tree (two <c>claude</c> →
/// <c>coai-mcp</c> sessions) with a boot id added, so the CPU ledger is really written. The "status writes nothing" test of the read
/// contract has no MCP instance and therefore cannot see a ledger (own plan review, finding 4); these can.
/// </summary>
public sealed class McpLedgerStatusTests : IDisposable
{
    private readonly TempRoot _root = new("mcp-ledger");

    public McpLedgerStatusTests()
    {
        ProcfsFixture.CopyTo(_root.Path);
        _root.File("proc/sys/kernel/random/boot_id", "6d1c1c5e-0000-4000-8000-0000000000aa\n");
    }

    public void Dispose() => _root.Dispose();

    private Core.Hosting.LinuxHostPaths Paths => ProcfsFixture.PathsAt(_root.Path);

    private CliHost Host(ManualTimeProvider clock, bool root, List<TimeSpan> waits)
    {
        var files = ProcfsFixture.LinkOverlay(new PhysicalFileSystem(Paths) { TrustedStateOwner = RegularFiles.EffectiveUid(), OwnersAreThisProcess = true }, _root.Path);
        return new CliHost(Paths, files, clock, new RecordingCommandRunner())
        {
            Privilege = new Core.Hosting.ProcessPrivilege(root, "a test"),
            Wait = (window, _) =>
            {
                waits.Add(window);
                clock.Advance(window);
                return Task.CompletedTask;
            },
        };
    }

    private static McpServersReport Mcp(string stdout) => JsonSerializer.Deserialize(stdout, WslCareJsonContext.Default.StatusReport)!.McpServers!;

    [Fact]
    [Additional]
    public void A_root_status_writes_no_ledger_anywhere()
    {
        // Own plan review, finding 1: every verb run as root is re-homed to the target user, so a root status writing "its own"
        // ledger would put a root-owned file into that user's home.
        var clock = new ManualTimeProvider(ProcfsFixture.CapturedAt) { SteppedTimestamps = true };

        var (exit, stdout, stderr) = CliRun.Over(Host(clock, root: true, []), "status", "--json");

        exit.Should().Be((int)ExitCode.Ok, stderr);
        Mcp(stdout).CpuBaseline!.Recorded.Should().BeFalse();
        Mcp(stdout).CpuBaseline!.Reason.Should().Be(McpCpuLedger.ReadOnlyRoot);
        Directory.GetFiles(_root.Path, McpCpuLedger.FileName, SearchOption.AllDirectories).Should().BeEmpty();
    }
}
