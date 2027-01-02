using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Processes;
using WslCare.Core.Thresholds;
using WslCare.Core.WslContainers;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.WslContainers;

/// <summary>The full run's look inside the disk of WSL containers, and its verdict <c>disk.wslcInside</c> (#344).</summary>
public sealed class WslcInsideTests : IDisposable
{
    private const long Gib = 1L << 30;

    private readonly LinuxSandbox _sandbox = new("wslc-inside");
    private readonly WslcWorld _world = new();

    public void Dispose() => _sandbox.Dispose();

    private Task<WslcInside> Read(int machines = 1, bool mayRecord = true) => WslcInside.ReadAsync(
        _world.Runner, _sandbox.Paths, _sandbox.Files, new FixedTimeProvider(WslcWorld.Now), Reading.Of(new WslcMachines(machines, 0)), mayRecord, ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config, CancellationToken.None);

    private Verdict Judge(WslcInside inside, int disks = 1)
    {
        IReadOnlyList<WindowsVirtualDisk> files = [.. Enumerable.Range(0, disks).Select(n => new WindowsVirtualDisk($"disk{n}", "path", Reading.Of(Gib), Reading.Of(false), Reading.Of(WslcWorld.Now)))];
        return WslcInsideVerdict.Evaluate(Reading.Of(new WslcFacts(Reading.Of(files), Reading.Of(new WslcMachines(1, 0)))), inside, ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config);
    }

    private static WslcInside Now(long freePercent) => new(new WslcDiskSample(WslcWorld.Now, 100 * Gib, freePercent * Gib, 0, []), string.Empty);

    [Fact]
    [Critical]
    public async Task A_machine_that_does_not_run_is_never_asked()
    {
        (await Read(machines: 0)).NotNow.Should().Contain("does not run");
        _world.Runner.Requests.Should().BeEmpty();

        _world.MachineRuns = false;
        (await Read()).NotNow.Should().Contain("does not run", "a machine of another session runs");
        _world.Asked.Should().Equal(WslcHostCommands.Name);
    }

    [Fact]
    [Critical]
    public async Task A_running_machine_is_looked_at_and_what_it_holds_is_written_down()
    {
        _world.Volume("models", WslcWorld.File(1, "a.bin", 1, mb: 5_000));
        _world.Container(1, 0, state: "running", mounts: [new WslcMount("models", "/m", true)]);

        var inside = await Read();

        inside.NotNow.Should().BeEmpty();
        inside.Sample!.Largest.Single().Should().Be(new WslcVolumeSize("models", 5_000_000_000));
        WslcWorld.State(_sandbox).Containers.Single().Mounts.Single().ReadOnly.Should().BeTrue("a cleanup must know of this read-only use also when the container is gone");
        WslcWorld.State(_sandbox).Disk!.Free.Should().Be(100);
    }

    [Fact]
    [Additional]
    public async Task A_run_without_root_writes_nothing()
    {
        await Read(mayRecord: false);

        WslcWorld.State(_sandbox).Disk.Should().BeNull();
    }

    [Fact]
    [Critical]
    public async Task An_old_figure_is_shown_with_its_date_and_makes_no_level()
    {
        await Read();
        var verdict = Judge(await Read(machines: 0));

        verdict.Level.Should().Be(Level.Unknown);
        verdict.Reason.Should().Contain("does not run").And.Contain(WslcWorld.Now.ToString("yyyy-MM-dd")).And.Contain("were free");
    }

    [Theory]
    [Critical]
    [InlineData(10, Level.Ok)]
    [InlineData(9, Level.Warn)]
    [InlineData(3, Level.Warn)]
    [InlineData(2, Level.Critical)]
    public void Free_space_is_judged_in_percent(long free, Level level) => Judge(Now(free)).Level.Should().Be(level);

    [Fact]
    [Additional]
    public void The_verdict_names_what_is_large_and_what_can_help()
    {
        var verdict = Judge(new WslcInside(new WslcDiskSample(WslcWorld.Now, 1000 * Gib, 12 * Gib, 40 * Gib, [new WslcVolumeSize("models", 774 * Gib)]), string.Empty));

        verdict.Value.Should().Be("12.0 GiB of 1000.0 GiB free (1 %)");
        verdict.Reason.Should().Contain("images hold 40.0 GiB").And.Contain("models 774.0 GiB").And.Contain("A27").And.Contain("only copy");
    }

    [Fact]
    [Additional]
    public void Without_a_disk_of_wsl_containers_there_is_nothing_to_judge() => Judge(new WslcInside(null, "x"), disks: 0).Should().Match<Verdict>(v => v.Level == Level.Ok && v.Value == "none");

    [Fact]
    [Additional]
    public async Task A_look_that_fails_says_why()
    {
        _world.Broken["wslc-free-space"] = new CommandOutcome.Exited(124, CapturedText.Empty, CapturedText.Empty, TimeSpan.Zero);

        Judge(await Read()).Should().Match<Verdict>(v => v.Level == Level.Unknown && v.Reason.Contains("did not answer"));
    }
}
