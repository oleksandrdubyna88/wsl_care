using System.Globalization;

using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Health;
using WslCare.Core.Hosting;
using WslCare.Core.Systemd;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Thresholds;

/// <summary>What wsl-care itself costs (#230): a false "fine" hides a tool that eats the machine, a false warning teaches the person to look away.</summary>
public sealed class SelfCostTests : IDisposable
{
    private const long Mib = 1L << 20;
    private static readonly DateTimeOffset Now = new(2027, 1, 2, 0, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SliceStart = Now.AddDays(-3);

    private readonly SandboxHost _sandbox = new("self-cost");
    private readonly FixedTimeProvider _clock = new(Now);
    private readonly RecordingCommandRunner _runner = new();

    public void Dispose() => _sandbox.Dispose();

    private LinuxHostPaths Linux => (LinuxHostPaths)_sandbox.Paths;

    private void Unit(string name, long anonMib, long limitMib, long cacheMib = 0)
    {
        var folder = Path.Combine(Linux.CgroupRoot, "system.slice", SystemdCommands.OwnSlice, name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "memory.stat"), $"anon {anonMib * Mib}\nfile {cacheMib * Mib}\nkernel_stack 0\npagetables 0\nshmem 0\nslab_reclaimable {cacheMib * Mib}\nslab_unreclaimable {Mib}\n");
        File.WriteAllText(Path.Combine(folder, "memory.max"), limitMib == 0 ? "max\n" : $"{limitMib * Mib}\n");
    }

    private async Task<SelfCost> Read(int times = 1)
    {
        await using var meter = new SelfCostMeter(_sandbox.Paths, _sandbox.Files, _runner, _clock);
        for (var i = 1; i < times; i++)
        {
            await meter.ReadAsync(CancellationToken.None);
        }

        return await meter.ReadAsync(CancellationToken.None);
    }

    private static Verdict Of(string id, SelfCost cost, SelfFiles? files = null) =>
        SelfCostVerdicts.Evaluate(cost, files is null ? Reading.Missing<SelfFiles>("not read") : Reading.Of(files), Tuning.Default.Config).Single(v => v.Id == id);

    [Fact]
    [Critical]
    public async Task Memory_is_judged_for_each_unit_by_what_the_kernel_can_not_give_back()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "only the Linux daemon has units");
        Unit("wsl-care.service", anonMib: 830, limitMib: 1024, cacheMib: 190);
        Unit("wsl-care-events.service", anonMib: 900, limitMib: 2048);
        Unit("no-limit.service", anonMib: 5000, limitMib: 0);
        var calm = await Read();
        Of(SelfCostVerdicts.Memory, calm).Should().Match<Verdict>(v => v.Level == Level.Ok && v.Value == "831 MiB of 1024 MiB (81.2 %)" && v.Reason.StartsWith("wsl-care.service "));

        Unit("wsl-care.service", anonMib: 949, limitMib: 1024);
        var high = await Read();
        Of(SelfCostVerdicts.Memory, high).Should().Match<Verdict>(v => v.Level == Level.Warn && v.Value.StartsWith("950 MiB"));

        Directory.CreateDirectory(Path.Combine(Linux.CgroupRoot, "system.slice", SystemdCommands.OwnSlice, "unreadable.service"));
        Of(SelfCostVerdicts.Memory, await Read(times: 2)).Level.Should().Be(Level.Warn, "a unit that can not be read does not hide one that came too near");
        Unit("wsl-care.service", anonMib: 830, limitMib: 1024);
        Of(SelfCostVerdicts.Memory, await Read(times: 2)).Should().Match<Verdict>(v => v.Level == Level.Unknown && v.Reason.Contains("unreadable.service"));

        var hoursAgo = high.ToRecord()! with { At = Now.AddHours(-5) };
        Of(SelfCostVerdicts.Memory, calm with { Earlier = [hoursAgo] }).Level.Should().Be(Level.Warn, "an earlier run of this day came too near");
        Of(SelfCostVerdicts.Memory, calm with { Earlier = [hoursAgo with { At = Now.AddHours(-25) }] }).Level.Should().Be(Level.Ok);
    }

    [Fact]
    [Critical]
    public async Task Units_without_the_slice_are_unknown_and_never_cheap()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "only the Linux daemon has units");
        _runner.Script(SystemdCommands.ShowOwnSlice.Argv, 0, "CPUUsageNSec=[not set]\nActiveEnterTimestamp=\n");

        var cost = await Read();

        Of(SelfCostVerdicts.Cpu, cost).Should().Match<Verdict>(v => v.Level == Level.Unknown && v.Reason.Contains("older than this version"));
        Of(SelfCostVerdicts.Memory, cost).Level.Should().Be(Level.Unknown);
        var calmBefore = new SelfCostRecord(Now.AddHours(-4), new SliceCpu(SliceStart, 5), new UnitMemory("wsl-care.service", 250, 1000), null);
        Of(SelfCostVerdicts.Memory, cost with { Earlier = [calmBefore] }).Level.Should().Be(Level.Unknown, "an older calm reading does not stand for this one");
        Of(SelfCostVerdicts.Memory, cost with { Earlier = [calmBefore with { Memory = new("wsl-care.service", 950, 1000) }] }).Level.Should().Be(Level.Warn);
        cost.ToRecord()?.Cpu.Should().BeNull("a figure that was not read is absent, not 0");
    }

    [Fact]
    [Critical]
    public async Task The_slices_counter_is_read_with_its_start()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "only the Linux daemon has units");
        _runner.Script(SystemdCommands.ShowOwnSlice.Argv, 0, $"CPUUsageNSec=650000000000\nActiveEnterTimestamp=@{Now.AddHours(-2).ToUnixTimeSeconds()}\n");

        var cpu = Of(SelfCostVerdicts.Cpu, await Read());

        cpu.Should().Match<Verdict>(v => v.Level == Level.Warn && v.Value == "650 s in 2 h", "a counter younger than a day counts whole, and is not scaled up");
    }

    [Fact]
    [Critical]
    public async Task On_Windows_nothing_is_read_and_all_four_are_unknown()
    {
        await using var meter = new SelfCostMeter(new WindowsHostPaths(WindowsEnvironment.Sandboxed(_sandbox.Root.Path)), _sandbox.Files, _runner, _clock);

        var verdicts = SelfCostVerdicts.Evaluate(await meter.ReadAsync(CancellationToken.None), Reading.Missing<SelfFiles>("n/a"), Tuning.Default.Config);

        verdicts.Should().HaveCount(4).And.OnlyContain(v => v.Level == Level.Unknown);
        _runner.Requests.Should().BeEmpty();
    }

    private static SelfCostRecord Cpu(double hoursAgo, double seconds, DateTimeOffset? since = null) =>
        new(Now.AddHours(-hoursAgo), new SliceCpu(since ?? SliceStart, seconds), null, null);

    [Fact]
    [Critical]
    public void A_day_of_cpu_is_the_growth_inside_it_across_restarts_and_its_own_border()
    {
        static double Seconds(double now, DateTimeOffset since, params SelfCostRecord[] earlier) => CpuDay.Of(earlier, Now, new SliceCpu(since, now)).Seconds;

        Seconds(1000, SliceStart, Cpu(4, 900), Cpu(8, 850), Cpu(24, 800)).Should().Be(200);
        Seconds(1000, SliceStart, Cpu(28, 600), Cpu(20, 800)).Should().BeApproximately(300, 0.01, "half of the 8 hours before the last 20 lie inside the day");
        Seconds(50, SliceStart, Cpu(4, 900), Cpu(24, 800)).Should().Be(150, "a counter that fell began again");
        Seconds(950, Now.AddHours(-3), Cpu(4, 900), Cpu(24, 800)).Should().Be(1050, "another start is another counter, also when it is already higher");
        Seconds(700, Now.AddHours(-36), Cpu(48, 100)).Should().BeApproximately(700 * 24 / 36.0, 0.01, "a restart before the day began is not charged to it whole");
        Seconds(7200, SliceStart).Should().BeApproximately(2400, 0.01, "with no record the three days of the counter are spread evenly");
        CpuDay.Of([], Now, new SliceCpu(Now.AddHours(-2), 5)).Covered.Should().Be(TimeSpan.FromHours(2));
    }

    private void Run(string folder, DateTimeOffset start, int pid) =>
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(folder, start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).FullName,
            $"wsl-care-{start.ToString("HH-mm-ss", CultureInfo.InvariantCulture)}-{pid}.log"), "x");

    private SelfFiles Files(IFileSystem? files = null) => SelfFiles.Read(files ?? _sandbox.Files, Linux, _clock, CancellationToken.None);

    [Fact]
    [Critical]
    public void The_busiest_hour_is_found_over_midnight_and_an_unread_log_folder_is_never_calm()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the folders are those of a Linux home");
        var own = Path.Combine(Linux.Home, ".local", "state", "wsl-care", "logs");
        Enumerable.Range(0, 151).ToList().ForEach(i => Run(own, Now.AddMinutes(-31).AddSeconds(-i), i));
        Enumerable.Range(0, 150).ToList().ForEach(i => Run(own, Now.AddMinutes(-20).AddSeconds(i), 200 + i));
        Enumerable.Range(0, 400).ToList().ForEach(i => Run(own, Now.AddHours(-24.3).AddSeconds(i), 1000 + i));
        Run(Linux.LogDirectory, Now.AddMinutes(-20), 1);
        File.WriteAllText(Path.Combine(own, "2027-01-02", "notes.log"), "x");
        Verdict Calls(SelfFiles f) => Of(SelfCostVerdicts.Calls, SelfCost.Unavailable(Now, "-"), f);

        var files = Files();
        files.Busiest.Should().Be(new BusiestHour(301, own), "the runs of both days, without those older than a day and without the other account's");
        Calls(files).Should().Match<Verdict>(v => v.Level == Level.Warn && v.Value == "301");
        Calls(files with { Busiest = new(300, own) }).Level.Should().Be(Level.Ok);
        Calls(files with { Busiest = new(300, own), RunsNotRead = ["stopped"] }).Level.Should().Be(Level.Unknown);
        Calls(files with { RunsNotRead = ["stopped"] }).Should().Match<Verdict>(v => v.Level == Level.Warn && v.Value == "at least 301");
        Files(new Unlistable(_sandbox.Files)).RunsNotRead.Should().NotBeEmpty();
    }

    [Fact]
    [Critical]
    public void The_size_holds_the_records_and_all_logs_and_a_cut_walk_is_never_small()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the folders are those of a Linux home");
        foreach (var folder in new[] { Linux.StateDirectory, Linux.LogDirectory, Path.Combine(Linux.Home, ".local", "state", "wsl-care") })
        {
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(folder).FullName, "data"), new string('x', 1000));
        }

        File.WriteAllText(Path.Combine(Linux.StateDirectory, "more"), new string('x', 1000));
        var files = Files();
        files.Should().Match<SelfFiles>(f => f.Bytes == 4000 && f.Largest.Folder == Linux.StateDirectory && f.Largest.Bytes == 2000 && f.SizeNotRead.Count == 0);

        Verdict State(SelfFiles f) => Of(SelfCostVerdicts.State, SelfCost.Unavailable(Now, "-") with { Earlier = [new(Now.AddHours(-4), null, null, new DiskBytes(12_000_000, 3_000_000))] }, f);
        State(files with { Bytes = 500_000_000 }).Should().Match<Verdict>(v => v.Level == Level.Ok && v.Reason.EndsWith("read 12 MB from the disk and wrote 3 MB"));
        State(files with { Bytes = 501_000_000 }).Level.Should().Be(Level.Warn);
        State(files with { SizeNotRead = ["stopped after 10 entries"] }).Level.Should().Be(Level.Unknown);
        State(files with { Bytes = 501_000_000, SizeNotRead = ["stopped"] }).Should().Match<Verdict>(v => v.Level == Level.Warn && v.Value == "at least 501 MB");
    }

    private sealed class Unlistable(IFileSystem inner) : DelegatingFileSystem(inner), IFileSystem
    {
        EntryListing IFileSystem.ListEntries(string path, ListingBounds bounds) => new EntryListing.Unreadable("permission denied");
    }
}
