using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Processes;
using WslCare.Core.Systemd;

namespace WslCare.Core.Health;

/// <summary>
/// Reads what wsl-care's own units cost while a full run lasts (#230). The units share one slice (<c>Slice=</c> in every shipped
/// <c>.service</c>), and the slice keeps the CPU time of the units that ended. Memory has no such counter: <c>memory.peak</c> holds the
/// file cache too, and a folder walk fills that up to the limit in every run. So the part the kernel cannot give back is read once a
/// second, for each unit against its own limit, and a unit that lives shorter than a second can be missed.
/// </summary>
/// <remarks>The loop is a detached execution: it ends in a catch-all that keeps the failure (reliability rule), and it ends with the run.</remarks>
public sealed class SelfCostMeter : IAsyncDisposable
{
    /// <summary>Counters of <c>memory.stat</c> beside anon and shmem that no reclaim gives back; an older kernel may lack one.</summary>
    private static readonly string[] KernelCounters = ["slab_unreclaimable", "kernel_stack", "pagetables"];

    private static readonly TimeSpan Period = TimeSpan.FromSeconds(1);

    private readonly IHostPaths _paths;
    private readonly IFileSystem _files;
    private readonly ICommandRunner _commands;
    private readonly TimeProvider _clock;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly Task _loop;
    private UnitMemory? _nearest;
    private string _unread = string.Empty;
    private string _failure = string.Empty;

    public SelfCostMeter(IHostPaths paths, IFileSystem files, ICommandRunner commands, TimeProvider clock)
    {
        _paths = paths;
        _files = files;
        _commands = commands;
        _clock = clock;
        _loop = paths is LinuxHostPaths linux ? Task.Run(() => LoopAsync(linux)) : Task.CompletedTask;
    }

    /// <summary>What the units cost up to now. It never throws for a figure that could not be read.</summary>
    public async Task<SelfCost> ReadAsync(CancellationToken cancellationToken)
    {
        var at = _clock.GetUtcNow();
        if (_paths is not LinuxHostPaths linux)
        {
            return SelfCost.Unavailable(at, HealthCollector.WindowsSide);
        }

        try
        {
            Sample(linux);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Keep(e);
        }

        var cpu = (await ToolAnswers.RunAsync(_commands, SystemdCommands.ShowOwnSlice, cancellationToken).ConfigureAwait(false)).Bind(Cpu);
        return new SelfCost(at, cpu, Nearest(), DiskBytes(_files, linux));
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
        _stop.Dispose();
    }

    private Reading<UnitMemory> Nearest()
    {
        lock (_gate)
        {
            return _failure.Length > 0 ? Reading.Missing<UnitMemory>(_failure)
                : _nearest is { } nearest ? Reading.Of(nearest)
                : Reading.Missing<UnitMemory>(_unread.Length > 0 ? _unread : $"no unit of wsl-care runs in {SystemdCommands.OwnSlice}");
        }
    }

    private async Task LoopAsync(LinuxHostPaths linux)
    {
        try
        {
            using var timer = new PeriodicTimer(Period, _clock);
            do
            {
                Sample(linux);
            }
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            // The run ended: the loop's normal way out.
        }
        catch (Exception e)
        {
            // The outermost frame of a detached loop: kept, never thrown into nobody.
            Keep(e);
        }
    }

    private void Keep(Exception e)
    {
        lock (_gate)
        {
            _failure = $"the memory sampling failed: {e.GetType().Name}: {e.Message}";
        }
    }

    /// <summary>One look at every unit in the slice. A unit that ended between the listing and the read is skipped, and so is one without a limit.</summary>
    private void Sample(LinuxHostPaths linux)
    {
        var slice = linux.Rules.Join(linux.CgroupRoot, "system.slice", SystemdCommands.OwnSlice);
        var units = _files.ListDirectories(slice).Select(unit => Unit(_files, unit)).ToList();
        var nearest = units.OfType<Reading<UnitMemory>.Available>().Select(u => u.Value).MaxBy(u => u.Share);
        lock (_gate)
        {
            _unread = units.Count > 0 ? units[0].ReasonOrEmpty : string.Empty;
            _nearest = nearest is not null && (_nearest is null || nearest.Share > _nearest.Share) ? nearest : _nearest;
        }
    }

    private static Reading<UnitMemory> Unit(IFileSystem files, string folder)
    {
        var held = ProcText.Read(files, $"{folder}/memory.stat").Bind(text => Held(text, folder));
        var limit = ProcText.Read(files, $"{folder}/memory.max").Bind(text => Bytes(text, folder));
        return Reading.Combine(held, limit, (bytes, max) => new UnitMemory(ProcText.LastSegment(folder), bytes, max));
    }

    private static Reading<long> Held(string memoryStat, string folder) =>
        ContainerCgroups.AnonPlusShmem(memoryStat, folder).Map(bytes => bytes + ProcText.Lines(memoryStat)
            .Select(l => l.Split(' '))
            .Where(f => f.Length == 2 && KernelCounters.Contains(f[0], StringComparer.Ordinal))
            .Sum(f => long.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out var counted) ? counted : 0));

    /// <summary>The limit; <c>max</c> is no limit, and a limit of 0 has no share to compare.</summary>
    private static Reading<long> Bytes(string text, string folder) =>
        long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var bytes) && bytes > 0
            ? Reading.Of(bytes)
            : Reading.Missing<long>($"{folder} has no memory limit");

    /// <summary>The slice's CPU time and the instant its counter began. A slice that is not active means that the units were installed by an older release.</summary>
    private static Reading<SliceCpu> Cpu(string stdout)
    {
        var values = SystemdText.KeyValues(stdout);
        return long.TryParse(values.GetValueOrDefault("CPUUsageNSec", string.Empty), NumberStyles.None, CultureInfo.InvariantCulture, out var nanoseconds)
            ? SystemdText.UnixTimestamp(values.GetValueOrDefault("ActiveEnterTimestamp", string.Empty)).Map(since => new SliceCpu(since, nanoseconds / 1e9))
            : Reading.Missing<SliceCpu>($"no unit of wsl-care runs in {SystemdCommands.OwnSlice}: the installed units are older than this version");
    }

    /// <summary>This process's disk bytes and those of every command it started and waited for, as the kernel sums them.</summary>
    private static Reading<DiskBytes> DiskBytes(IFileSystem files, LinuxHostPaths linux)
    {
        var path = $"{linux.ProcRoot}/self/io";
        return ProcText.Read(files, path).Bind(text => Counter(text, "read_bytes: ") is { } read && Counter(text, "write_bytes: ") is { } written
            ? Reading.Of(new DiskBytes(read, written))
            : Reading.Missing<DiskBytes>($"{path} has no read_bytes or write_bytes"));
    }

    private static long? Counter(string text, string name) =>
        ProcText.Lines(text).Where(l => l.StartsWith(name, StringComparison.Ordinal))
            .Select(l => long.TryParse(l[name.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var bytes) ? bytes : (long?)null).FirstOrDefault();
}
