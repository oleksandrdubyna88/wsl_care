using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Health;
using WslCare.Core.Hosting;
using WslCare.Core.Processes;

namespace WslCare.Core.WslContainers;

/// <summary>What a full run knows of the disk of WSL containers from inside.</summary>
/// <param name="Sample">The newest look at it, by this run or an earlier one; <c>null</c> when there was none.</param>
/// <param name="NotNow">Why this run did not look itself; empty when <paramref name="Sample"/> is its own.</param>
public sealed record WslcInside(WslcDiskSample? Sample, string NotNow)
{
    /// <summary>
    /// The full run's own look, and only at a virtual machine that runs already: a question to <c>wslc</c> starts one. Everything that it sees
    /// is written down (<see cref="WslcState"/>), so a container that ran is known to the cleanups also when it is gone.
    /// </summary>
    /// <param name="machines">What the look at Windows of the same run saw.</param>
    /// <param name="mayRecord">A run without root writes nothing.</param>
    /// <param name="config">Which cleanups are on: the first week of one that is off does not go on.</param>
    /// <remarks>One race stays: the machine may stop between the look at Windows and the question, and then the question starts it again for
    /// about 30 seconds.</remarks>
    public static async Task<WslcInside> ReadAsync(
        ICommandRunner runner, IHostPaths paths, IFileSystem files, TimeProvider clock, Reading<WslcMachines> machines, bool mayRecord, EffectiveConfig config, CancellationToken cancellationToken)
    {
        var store = new WslcStateStore(paths, files);
        var before = Current(store, mayRecord, config);
        if (paths is not LinuxHostPaths || machines is not Reading<WslcMachines>.Available { Value.Count: > 0 })
        {
            return new WslcInside(before.State.Disk, machines.IsAvailable ? "the virtual machine of WSL containers does not run" : machines.ReasonOrEmpty);
        }

        var asked = (await WslcQuestions.AskAsync(runner, WslcCommands.Host, [], cancellationToken).ConfigureAwait(false)).Bind(WslcCaller.Parse);
        if (asked is not Reading<WslcCaller>.Available { Value: var caller })
        {
            return new WslcInside(before.State.Disk, asked.ReasonOrEmpty);
        }

        if (NotAsked(caller) is { Length: > 0 } stop)
        {
            return new WslcInside(before.State.Disk, stop);
        }

        var ask = new WslcQuestions(runner, caller.Session);
        var seen = await WslcLook.ReadAsync(ask, caller.Session, clock, before, WslcMemory.Keep(config), cancellationToken).ConfigureAwait(false);
        if (seen is not Reading<WslcLook>.Available { Value: var look })
        {
            return new WslcInside(before.State.Disk, seen.ReasonOrEmpty);
        }

        // The sizes are only for the words of the verdict: without them the free space still counts.
        var use = (await ask.AskAsync(WslcCommands.DiskUse, [], WslcAnswers.Use, cancellationToken).ConfigureAwait(false)).ValueOr(new WslcUse(0, []));
        var sample = new WslcDiskSample(look.At, look.Space.Total, look.Space.Free, use.ImageBytes, use.Largest);
        if (mayRecord)
        {
            store.Write(look.State with { Disk = sample });
        }

        return new WslcInside(sample, string.Empty);
    }

    /// <summary>The state, without the first weeks of the cleanups that are switched off.</summary>
    private static WslcStateLoad Current(WslcStateStore store, bool mayRecord, EffectiveConfig config)
    {
        var load = store.Read();
        var off = new[] { ConfigKeys.Auto.A25, ConfigKeys.Auto.A26, ConfigKeys.Auto.A27 }.Where(k => !config.Bool(k)).Select(k => k.Name["auto.".Length..]).ToList();
        var state = load.State.WithoutFirstLooks(off);
        if (mayRecord && state.FirstLooks.Count < load.State.FirstLooks.Count)
        {
            store.Write(state);
        }

        return load with { State = state };
    }

    private static string NotAsked(WslcCaller caller) =>
        !caller.Installed ? "wslc is not where WSL installs it"
        : caller.Elevated ? "this process is elevated on Windows and would see other WSL containers"
        : !caller.MachineRuns ? "the virtual machine of this account's WSL containers does not run"
        : string.Empty;
}
