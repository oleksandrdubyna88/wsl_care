using System.Diagnostics;
using System.Text.Json;

using FluentAssertions;

using WslCare.Cli;
using WslCare.Core;
using WslCare.Core.Json;
using WslCare.Core.Status;
using WslCare.FakeTool;
using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// <c>wsl-care status [--json]</c> end to end (plan §6, §15b #5): the BUILT CLI, its <c>WSL_CARE_ROOT</c>
/// holding the captured 2026-10-02 procfs tree on Linux, fake <c>docker</c> and <c>powershell</c> on its
/// <c>PATH</c> that would record any call, and the wall-clock budget of 2 s measured around the process.
/// </summary>
/// <remarks>In <see cref="WallClock"/>, which runs alone: a budget measured while the suite's other tests start
/// their own children measures the suite, not the verb — observed 2026-10-02 on Linux, 2.64 s once
/// <c>PreviewFlows</c> (a 10 s hang flow among them) ran beside it, under 2 s alone.</remarks>
[Collection(WallClock.Name)]
public sealed class StatusFlows
{
    /// <summary>Plan §6: <c>status --json</c> answers in under 2 s.</summary>
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(2);

    /// <summary>Plan §15q E7.S2d: when an MCP server of an AI agent runs, <c>status</c> also measures its CPU across the window
    /// (<c>mcpServers.cpuWindowMilliseconds</c>, its default here) — a deliberate wait on top of the fast snapshot, published in
    /// <c>limits</c> for the extension's ceiling. The captured tree runs two such servers.</summary>
    private static TimeSpan BudgetWithMcpWindow(StatusReport report) =>
        report.McpServers is { Count: > 0 } ? Budget + TimeSpan.FromMilliseconds(report.Limits!.McpCpuWindowMilliseconds) : Budget;

    private static StatusReport Report(ChildResult result)
    {
        result.Exit.Should().Be((int)ExitCode.Ok, result.Stderr);
        return JsonSerializer.Deserialize(result.Stdout, WslCareJsonContext.Default.StatusReport)
            ?? throw new InvalidOperationException("status --json printed null");
    }

    private static async Task<(ChildResult Result, TimeSpan Elapsed)> TimedAsync(ScenarioHome home, params string[] args)
    {
        // One unmeasured run first: the first start of a JIT apphost on a cold disk pays for loading the
        // runtime, which is the machine's cost, not the verb's. The budget is then held by the second run.
        await home.RunAsync(args);
        var watch = Stopwatch.StartNew();
        var result = await home.RunAsync(args);
        return (result, watch.Elapsed);
    }

    [Fact]
    [Critical]
    public async Task Status_json_over_the_captured_procfs_answers_within_the_budget_and_starts_no_slow_process()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the Linux binary reads the procfs tree; the Windows binary answers for the host, which the next flow covers");
        using var home = new ScenarioHome("status-procfs");
        var links = ProcfsFixture.CopyTo(home.SandboxRoot);
        links.Should().Be(ProcfsFixture.Links.Count, "Linux lets the harness make the cwd symlinks the capture recorded");
        FakeToolProtocol.Tools.Should().Contain(["docker", "powershell"], "the two slow tools of plan §15b #5 are on the PATH and would record a call");

        var (result, elapsed) = await TimedAsync(home, "status", "--json");

        var report = Report(result);
        report.McpServers!.Count.Should().Be(2, "the capture holds two claude sessions, each running coai-mcp");
        elapsed.Should().BeLessThan(BudgetWithMcpWindow(report), "plan §6: status --json is a fast snapshot — plus the MCP servers' CPU window (§15q E7.S2d)");
        report.SampleMilliseconds.Should().BeLessThan((long)Budget.TotalMilliseconds, "the probe's own sample is still the fast one");
        report.SchemaVersion.Should().Be(SchemaVersion.Current);
        report.Side.Should().Be("wsl");
        report.Vm.Memory!.Total!.Bytes.Should().Be(47_066_772L * 1024);
        report.Vm.Containers!.Count.Should().Be(10);
        report.Vm.Processes!.Count.Should().Be(51);
        report.Vm.Processes.MntWalkers!.First(p => p.Pid == 560).Cwd.Value.Should().Be(ProcfsFixture.Links["proc/560/cwd"], "the cwd is read through the real symlink");
        report.Vm.Disk!.Available.Should().BeTrue();
        home.Calls.Should().BeEmpty("status launches no docker stats and no powershell.exe Get-Date; FakeToolFlows proves this log fills when a tool IS started");
    }

    /// <summary>On a server, 13 checks about Windows that can never answer hide the ones that matter; in WSL each must stay.</summary>
    [Fact]
    [Critical]
    public async Task A_plain_linux_kernel_loses_the_checks_about_windows_and_no_other_check()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the Linux binary reads the kernel's release text");
        using var home = new ScenarioHome("status-host-kind");
        ProcfsFixture.CopyTo(home.SandboxRoot);
        var release = Path.Combine(home.SandboxRoot, "proc", "sys", "kernel", "osrelease");
        Directory.CreateDirectory(Path.GetDirectoryName(release)!);

        await File.WriteAllTextAsync(release, "6.18.33.2-microsoft-standard-WSL2\n", TestContext.Current.CancellationToken);
        var wsl = Report(await home.RunAsync("status", "--json"));
        await File.WriteAllTextAsync(release, "6.8.0-88-generic\n", TestContext.Current.CancellationToken);
        var linux = Report(await home.RunAsync("status", "--json"));

        (wsl.HostKind, linux.HostKind).Should().Be(("wsl", "linux"));
        wsl.Verdicts!.Select(v => v.Id).Except(linux.Verdicts!.Select(v => v.Id)).Should().BeEquivalentTo(
            "wslconfig.memory", "memory.pageCache", "clock.drift", "clock.timeService", "clock.reference", "systemd.wslPro", "disk.discard",
            "disk.vhdxGap", "disk.vhdxGrowth", "disk.hostFree", "disk.wslc", "disk.wslcInside", "disk.volumeFree", "disk.physical", "disk.events", "gpu.adapters", "host.commit", "host.compression");
        linux.InteropRelays.Should().BeNull();
        (await home.RunAsync("status")).Stdout.Should().NotContain("windows clock").And.NotContain("host: ");
        (await home.RunAsync("doctor", "--json")).Stdout.Should().NotContain("windowsTime").And.NotContain("clockReference");
    }
}
