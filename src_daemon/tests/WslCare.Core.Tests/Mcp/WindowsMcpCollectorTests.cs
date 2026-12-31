using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Mcp;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Mcp;

/// <summary>
/// E14 S7a, READ-ONLY: the Windows side's MCP servers (<c>coai-mcp.exe</c>, <c>creds-mcp.exe</c>, the user's programs) over a FAKE
/// process table shaped as measured on 2026-10-09 — <c>claude.exe</c> → <c>coai-mcp.exe</c>, and 35 <c>creds-mcp.exe</c> under one
/// VS Code <c>wsl.exe</c> connection. Counted by exe name without case; an orphan is a parent gone or a parent created AFTER the
/// child (a reused pid, the ancestors checked too); CPU over the window, matched by pid AND creation time.
/// </summary>
public sealed partial class WindowsMcpCollectorTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 9, 12, 20, 0, TimeSpan.Zero);

    private static EffectiveConfig Defaults() =>
        ConfigLoader.Load([(ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults()))]).Config;

    /// <summary>A scripted table: the list, and each pid's details at the first and the second read.</summary>
    private sealed class FakeTable : IWindowsProcessTable
    {
        private readonly Dictionary<int, WindowsProcessDetails> _first = [];
        private readonly Dictionary<int, WindowsProcessDetails> _second = [];

        public List<WindowsProcessEntry> Entries { get; } = [];

        public bool SecondRead { get; set; }

        public FakeTable Process(int pid, int parent, string exe, double ageMinutes = 120, double cpuSeconds = 10, double cpuSecondsLater = double.NaN, long privateBytes = 10_000_000, bool unopenable = false, double? recreatedAgeMinutes = null)
        {
            Entries.Add(new WindowsProcessEntry(pid, parent, exe));
            if (!unopenable)
            {
                _first[pid] = Details(Now.AddMinutes(-ageMinutes), cpuSeconds, privateBytes);
                _second[pid] = Details(recreatedAgeMinutes is { } again ? Now.AddMinutes(-again) : Now.AddMinutes(-ageMinutes), double.IsNaN(cpuSecondsLater) ? cpuSeconds : cpuSecondsLater, privateBytes);
            }

            return this;
        }

        private static WindowsProcessDetails Details(DateTimeOffset created, double cpuSeconds, long privateBytes) =>
            new(Reading.Of(created), Reading.Of(TimeSpan.FromSeconds(cpuSeconds)), Reading.Of(privateBytes * 2), Reading.Of(privateBytes), Reading.Of(1));

        public Reading<IReadOnlyList<WindowsProcessEntry>> List() => Reading.Of<IReadOnlyList<WindowsProcessEntry>>([.. Entries]);

        public WindowsProcessDetails Details(int pid) =>
            (SecondRead ? _second : _first).TryGetValue(pid, out var details) ? details : WindowsProcessDetails.Unopenable($"OpenProcess({pid}) failed: access denied");
    }

    private static async Task<WindowsMcpSample> Sample(FakeTable table, EffectiveConfig? config = null)
    {
        var clock = new ManualTimeProvider(Now) { SteppedTimestamps = true };
        var reading = await new WindowsMcpCollector(table, clock, (window, _) =>
        {
            table.SecondRead = true;
            clock.Advance(window);
            return Task.CompletedTask;
        }, new WindowsCpuLedger.None("a test of the window alone keeps no ledger")).SampleAsync(config ?? Defaults(), CancellationToken.None);
        return reading.Should().BeOfType<Reading<WindowsMcpSample>.Available>().Subject.Value;
    }

    [Fact]
    [Additional]
    public async Task Cpu_over_the_window_decides_idle_and_an_unopenable_process_is_unavailable_never_0()
    {
        var table = new FakeTable()
            .Process(100, 1, "claude.exe")
            .Process(200, 100, "coai-mcp.exe", ageMinutes: 120, cpuSeconds: 10)
            .Process(201, 100, "coai-mcp.exe", ageMinutes: 120, cpuSeconds: 10, cpuSecondsLater: 10.5)
            .Process(202, 100, "coai-mcp.exe", unopenable: true)
            .Process(203, 100, "coai-mcp.exe", ageMinutes: 120, recreatedAgeMinutes: 0.01)
            .Process(204, 100, "coai-mcp.exe", ageMinutes: 2, cpuSeconds: 10);

        var sample = await Sample(table);

        var idle = sample.Instances.Single(i => i.Pid == 200);
        idle.CpuPercent.Should().Be(Reading.Of(0.0));
        idle.Idle.Should().BeTrue("no CPU over the window and two hours old");
        sample.Instances.Single(i => i.Pid == 201).CpuPercent.Should().Be(Reading.Of(50.0), "0.5 s of CPU over the 1 s window");
        sample.Instances.Single(i => i.Pid == 202).Should().Match<WindowsMcpInstance>(i => !i.CpuPercent.IsAvailable && !i.PrivateBytes.IsAvailable && !i.Idle && i.CpuPercent.ReasonOrEmpty.Contains("access denied"));
        sample.Instances.Single(i => i.Pid == 203).CpuPercent.IsAvailable.Should().BeFalse("another process holds the pid at the second read (coai plan round, finding 2)");
        sample.Instances.Single(i => i.Pid == 204).Idle.Should().BeFalse("younger than mcpServers.idleMinAgeMinutes: starting, not idle");
        sample.IdleCount.Should().Be(1);
        sample.WindowMilliseconds.Should().Be(1000);
    }
}
