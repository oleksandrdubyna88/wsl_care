using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Hosting;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Records;
using WslCare.Core.WslContainers;

namespace WslCare.Core.Actions.WslContainers;

/// <summary>The way into the session for one action: open, with a whole look — or the preview that says why not.</summary>
internal abstract record WslcEntry
{
    private WslcEntry()
    {
    }

    public sealed record Open(WslcLook Look, WslcQuestions Ask) : WslcEntry;

    public sealed record Closed(ActionPreview Preview) : WslcEntry;

    /// <summary>
    /// The checks before any question to <c>wslc</c>, in order: a machine with Windows, the program, a caller that is not elevated, and for the
    /// TIMER either a virtual machine that runs already or its one start in <c>wslContainers.everyDays</c> days. Then one whole look.
    /// A person who asked for a preview or a cleanup asked for the start too.
    /// </summary>
    /// <param name="context">The run.</param>
    /// <param name="commands">The action's commands.</param>
    /// <param name="what">The action in words.</param>
    /// <param name="prefix">How the names of its first looks begin.</param>
    /// <param name="cancellationToken">A signal.</param>
    public static async Task<WslcEntry> OpenAsync(ActionContext context, ActionCommands commands, string what, string prefix, CancellationToken cancellationToken)
    {
        if (HostKinds.Of(context.Paths, context.Files) == HostKind.Linux)
        {
            return new Closed(ActionPreview.NotHere(what, "WSL containers exist on Windows only"));
        }

        var runner = commands.AsRunner();
        var asked = (await WslcQuestions.AskAsync(runner, WslcCommands.Host, [], cancellationToken).ConfigureAwait(false)).Bind(WslcCaller.Parse);
        if (asked is not Reading<WslcCaller>.Available { Value: var caller })
        {
            return Refused(what, asked.ReasonOrEmpty);
        }

        if (!caller.Installed)
        {
            return new Closed(ActionPreview.NotHere(what, "WSL containers are not installed on this PC"));
        }

        if (caller.Elevated)
        {
            return Refused(what, "this process is elevated on Windows, and an elevated one has other WSL containers than you have");
        }

        if (!new SlotKind.WslcSession().Accepts(caller.Session))
        {
            return Refused(what, "the name of this Windows account cannot be used to find its WSL containers");
        }

        var store = new WslcStateStore(context.Paths, context.Files);
        var load = store.Read();
        if (!caller.MachineRuns && context.Trigger == RunTrigger.Timer)
        {
            if (WakeStop(context, load.State) is { Length: > 0 } wait)
            {
                Asked(context, store, load, prefix);
                return new Closed(ActionPreview.NotHere(what, wait));
            }

            // What is not known stays so in the file that is written now.
            load = new WslcStateLoad(load.Known(context.Clock.GetUtcNow()) with { Wake = new WslcWake(context.Clock.GetUtcNow(), context.RunId) }, string.Empty);
            if (store.Write(load.State) is { Length: > 0 } unwritten)
            {
                return Refused(what, $"the virtual machine of WSL containers is not started, because this start could not be written down: {unwritten}");
            }
        }

        if (await SessionProblemAsync(runner, caller.Session, cancellationToken).ConfigureAwait(false) is { Length: > 0 } problem)
        {
            return Refused(what, problem);
        }

        var ask = new WslcQuestions(runner, caller.Session);
        return await WslcLook.ReadAsync(ask, caller.Session, context.Clock, load, WslcMemory.Keep(context.Config), cancellationToken).ConfigureAwait(false) switch
        {
            Reading<WslcLook>.Available { Value: var look } => new Open(look, ask),
            var failed => Refused(what, failed.ReasonOrEmpty),
        };
    }

    /// <summary>The timer goes on asking for this action although the machine is off, so its first week goes on. Nothing depends on the write:
    /// without it the week starts again.</summary>
    private static void Asked(ActionContext context, WslcStateStore store, WslcStateLoad load, string prefix)
    {
        if (context.RunId.Length > 0 && load.Problem.Length == 0)
        {
            store.Write(load.State.Asked(prefix, context.Clock.GetUtcNow()));
        }
    }

    /// <summary>Writes the state of <paramref name="look"/> with its free space, for a recorded run only. Empty when it was written or is not
    /// to be; otherwise why nothing may be removed.</summary>
    public static string Record(ActionContext context, WslcLook look, Func<WslcState, WslcState> with)
    {
        if (context.RunId.Length == 0)
        {
            return string.Empty;
        }

        var (before, space) = (look.State.Disk, look.Space);
        var state = with(look.State) with { Disk = new WslcDiskSample(look.At, space.Total, space.Free, before?.ImageBytes ?? 0, before?.Largest ?? []) };
        return new WslcStateStore(context.Paths, context.Files).Write(state) is { Length: > 0 } problem ? $"what was seen could not be written down, so nothing is removed: {problem}" : string.Empty;
    }

    /// <summary>Why the timer does not start the machine now; empty when it may. One run has one start, also for three actions.</summary>
    private static string WakeStop(ActionContext context, WslcState state)
    {
        const string Off = "the virtual machine of WSL containers does not run";
        if (!context.Config.Bool(ConfigKeys.WslContainers.StartMachine))
        {
            return $"{Off}, and {ConfigKeys.WslContainers.StartMachine.Name} is off";
        }

        var next = state.Wake is { } wake && wake.RunId != context.RunId && wake.At <= context.Clock.GetUtcNow()
            ? wake.At + TimeSpan.FromDays(context.Config.Int(ConfigKeys.WslContainers.EveryDays)) - RunsEarly
            : DateTimeOffset.MinValue;
        return next > context.Clock.GetUtcNow()
            ? string.Create(CultureInfo.InvariantCulture, $"{Off}; the timer may start it from {next.UtcDateTime:yyyy-MM-dd} on ({ConfigKeys.WslContainers.EveryDays.Name})")
            : string.Empty;
    }

    /// <summary>A run that comes some minutes before the same hour of its day must not wait one more period.</summary>
    public static readonly TimeSpan RunsEarly = TimeSpan.FromHours(1);

    /// <summary>Empty when the account's own session exists, or exists after one start. Nothing is asked of another session.</summary>
    private static async Task<string> SessionProblemAsync(ICommandRunner runner, string session, CancellationToken cancellationToken)
    {
        for (var opened = false; ; opened = true)
        {
            var sessions = (await WslcQuestions.AskAsync(runner, WslcCommands.Sessions, [], cancellationToken).ConfigureAwait(false)).Bind(WslcAnswers.Sessions);
            if (sessions.Map(s => s.Contains(session, StringComparer.Ordinal)).ValueOr(false))
            {
                return string.Empty;
            }

            if (opened || !sessions.IsAvailable)
            {
                return sessions.IsAvailable ? "the WSL containers of this Windows account were not found" : sessions.ReasonOrEmpty;
            }

            if (await WslcQuestions.AskAsync(runner, WslcCleanupCommands.OpenDefault, [], cancellationToken).ConfigureAwait(false) is Reading<string>.Unavailable { Reason: var reason })
            {
                return reason;
            }
        }
    }

    private static Closed Refused(string what, string reason) => new(ActionPreview.Unavailable(what, reason));
}
