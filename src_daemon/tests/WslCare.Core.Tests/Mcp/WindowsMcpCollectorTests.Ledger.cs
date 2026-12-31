using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Files;
using WslCare.Core.Mcp;
using WslCare.Core.Tests.Collectors;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Mcp;

/// <summary>
/// E14 S7b.1, READ-ONLY: the Windows side's CPU ledger — S1's ledger as it is, keyed by pid AND creation time, on Windows' unbiased
/// interrupt clock and its own boot counter. An instance with a baseline in bounds is measured over the real interval since it (no
/// window wait); the rest across the window, and recorded. A reused pid, another boot or an unreadable boot id is no baseline; an
/// elevated status reads the ledger and writes nothing.
/// </summary>
public sealed partial class WindowsMcpCollectorTests
{
    private const string BootId = "windows-117";

    /// <summary>Windows' boot counter and its unbiased clock, scripted.</summary>
    private sealed class FakeBoot(string bootId) : IWindowsBoot
    {
        public string Id { get; set; } = bootId;

        public long Milliseconds { get; set; } = 3_600_000;

        public bool ClockReadable { get; set; } = true;

        public Reading<string> BootId() => Id.Length > 0 ? Reading.Of(Id) : Reading.Missing<string>("the BootId value could not be read");

        public Reading<long> UnbiasedMilliseconds() => ClockReadable ? Reading.Of(Milliseconds) : Reading.Missing<long>("QueryUnbiasedInterruptTime failed");
    }

    /// <summary>A ledger place in a sandbox folder (the Windows state directory's stand-in), the boot, and a count of window waits.</summary>
    private sealed class LedgerHarness : IDisposable
    {
        private readonly SyntheticProcTree _tree = new();

        public FakeBoot Boot { get; } = new(BootId);

        public int Waits { get; private set; }

        public string Directory => _tree.Paths.UserStateDirectory;

        public string File => _tree.Paths.Rules.Join(Directory, McpCpuLedger.FileName);

        /// <summary>The real file system over the sandbox — what every sample goes through unless a test hands it another.</summary>
        public IFileSystem Files => _tree.Files;

        /// <summary>The ledger lock beside the ledger (WR-D4).</summary>
        public string LockFile => _tree.Paths.Rules.Join(Directory, McpCpuLedgerLock.FileName);

        public WindowsCpuLedger Ledger(bool writes = true, IFileSystem? through = null) => new WindowsCpuLedger.Kept(through ?? _tree.Files, new McpCpuLedgerPlace.WindowsState(Directory, File, writes), Boot);

        public async Task<WindowsMcpSample> Sample(FakeTable table, bool writes = true, IFileSystem? through = null)
        {
            var clock = new ManualTimeProvider(Now) { SteppedTimestamps = true };
            var reading = await new WindowsMcpCollector(table, clock, (window, _) =>
            {
                Waits++;
                table.SecondRead = true;
                clock.Advance(window);
                return Task.CompletedTask;
            }, Ledger(writes, through)).SampleAsync(Defaults(), CancellationToken.None);
            return reading.Should().BeOfType<Reading<WindowsMcpSample>.Available>().Subject.Value;
        }

        public bool LedgerExists => _tree.Files.FileExists(File);

        public void Dispose() => _tree.Dispose();
    }

    /// <summary>One idle coai-mcp.exe under claude.exe, <paramref name="cpuSeconds"/> of CPU used, created <paramref name="ageMinutes"/> before now.</summary>
    private static FakeTable OneServer(double cpuSeconds, double ageMinutes = 120) =>
        new FakeTable().Process(100, 1, "claude.exe").Process(200, 100, "coai-mcp.exe", ageMinutes: ageMinutes, cpuSeconds: cpuSeconds);

    [Fact]
    [Additional]
    public async Task An_elevated_status_reads_the_ledger_and_writes_nothing()
    {
        using var h = new LedgerHarness();

        var elevated = await h.Sample(OneServer(10), writes: false);

        elevated.Baseline.Recorded.Should().BeFalse();
        h.LedgerExists.Should().BeFalse("an elevated status never writes the user's ledger");
        File.Exists(h.LockFile).Should().BeFalse("a status that writes nothing takes no ledger lock (WR-D4): the lock's open would create its file");

        await h.Sample(OneServer(10));
        h.Boot.Milliseconds += 300_000;
        var read = await h.Sample(OneServer(40), writes: false);
        read.Instances.Single().CpuBasis.Should().Be(McpCpuBasis.Interval, "it still reads the baseline the user's own status recorded");
    }
}
