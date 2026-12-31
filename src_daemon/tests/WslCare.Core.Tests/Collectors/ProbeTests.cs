using System.Text.Json;

using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.Core.Status;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Collectors;

/// <summary>The two probes and the <c>status --json</c> shape they feed (plan §6, §15b #5, #7).</summary>
public sealed class ProbeTests
{
    private const long KiB = 1024;

    private static ProbeSample FixtureSample()
    {
        var paths = ProcfsFixture.PathsAt(ProcfsFixture.Root);
        var files = ProcfsFixture.LinkOverlay(new PhysicalFileSystem(paths), ProcfsFixture.Root);
        return new LinuxProbe(files, paths, new FixedTimeProvider(ProcfsFixture.CapturedAt)).Sample(CancellationToken.None);
    }

    private static ConfigLoadResult Defaults()
    {
        using var host = new SandboxHost("cfg");
        return ConfigLoader.Load(host.Paths, host.Files);
    }

    [Fact]
    [Critical]
    public void The_linux_probe_over_the_captured_tree_reads_memory_processes_containers_and_df()
    {
        var sample = FixtureSample();

        sample.Side.Should().Be(HostSide.Wsl);
        var vm = sample.Vm.Should().BeOfType<Reading<VmSample>.Available>().Subject.Value;
        var memory = vm.Memory.Should().BeOfType<Reading<MemorySnapshot>.Available>().Subject.Value;
        memory.Total.Should().Be(Reading.Of(47_066_772 * KiB));
        memory.PageCache.Should().Be(Reading.Of((8_022_288 + 2_241_336) * KiB), "Cached + Buffers");
        memory.SwapUsed.Should().Be(Reading.Of(0L), "SwapTotal equals SwapFree in the fixture: a measured zero");
        memory.AvailablePercent.Should().Be(Reading.Of(Math.Round(100.0 * 31_458_292 / 47_066_772, 1)));
        memory.Fragmentation.IsAvailable.Should().BeTrue();
        memory.Pressure.Cpu.IsAvailable.Should().BeTrue();
        vm.Containers.ValueOr(new ContainerSet([])).Containers.Should().HaveCount(10);
        vm.Processes.ValueOr(null!).ProcessCount.Should().Be(51);
        vm.Unattributed.Should().BeOfType<Unattributed.Remainder>();
        vm.RootVolume.Should().BeOfType<Reading<VolumeUsage>.Available>("df of the sandbox root measures the volume holding it");
        sample.Host.Should().BeOfType<Reading<HostSample>.Unavailable>().Which.Reason.Should().Be(LinuxProbe.HostIsTheOtherBinary);
    }

    [Fact]
    [Critical]
    public void Over_an_empty_root_every_figure_is_unavailable_with_its_path_and_none_is_zero()
    {
        using var root = new TempRoot("empty-vm");
        var paths = ProcfsFixture.PathsAt(root.Path);

        var report = StatusReports.From(new LinuxProbe(new PhysicalFileSystem(paths), paths, new FixedTimeProvider()).Sample(CancellationToken.None), Slow(), Defaults());

        report.Vm.Available.Should().BeTrue("the side is this binary's; its parts say what they could not read");
        report.Vm.Memory!.Available.Should().BeFalse();
        report.Vm.Memory.Reason.Should().Contain("meminfo");
        report.Vm.Processes!.Available.Should().BeFalse();
        report.Vm.Containers!.Available.Should().BeFalse();
        report.Vm.Unattributed!.State.Should().Be("unavailable");
        var json = JsonSerializer.Serialize(report, WslCareJsonContext.Default.StatusReport);
        using var document = JsonDocument.Parse(json);
        var memory = document.RootElement.GetProperty("vm").GetProperty("memory");
        memory.GetProperty("available").GetBoolean().Should().BeFalse();
        memory.TryGetProperty("total", out _).Should().BeFalse("an unread section carries no figures at all");
        document.RootElement.GetProperty("vm").GetProperty("unattributed").TryGetProperty("bytes", out _).Should().BeFalse("never 0 in place of unknown");
    }

    private static LastSlowParts Slow() =>
        new(Reading.Missing<AgedPart<ContainerStatsSample>>(LastFullRun.NoFullRunYet), Reading.Missing<AgedPart<WindowsClockSample>>(LastFullRun.NoFullRunYet));
}
