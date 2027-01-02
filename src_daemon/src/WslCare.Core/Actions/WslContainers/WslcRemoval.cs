using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.WslContainers;

namespace WslCare.Core.Actions.WslContainers;

/// <summary>What the removals of one run did, one command after another. Nothing more starts after a command without an answer, or when less
/// time is left than one command may take.</summary>
internal sealed class WslcRemoval(ActionContext context, ActionCommands commands, string session)
{
    private const string Interrupt = "not attempted: the run was interrupted";

    private readonly DateTimeOffset _end = context.Clock.GetUtcNow() + TimeSpan.FromSeconds(context.Config.Int(ConfigKeys.WslContainers.MaxSeconds));
    private readonly List<ActionItem> _removed = [];
    private readonly List<ActionItem> _kept = [];
    private readonly List<string> _failures = [];
    private string _stopped = string.Empty;
    private bool _interrupted;

    public IReadOnlyList<ActionItem> Removed => _removed;

    /// <summary>Why <paramref name="targets"/> cannot be tried any more; they are then written down as kept.</summary>
    public bool Ended(IReadOnlyList<ActionItem> targets)
    {
        if (_stopped.Length == 0 && context.Clock.GetUtcNow() + TimeSpan.FromSeconds(context.Config.Int(ConfigKeys.WslContainers.RemoveTimeoutSeconds)) > _end)
        {
            _stopped = $"left for the next run: the time of this one ({ConfigKeys.WslContainers.MaxSeconds.Name}) was used up";
        }

        if (_stopped.Length == 0)
        {
            return false;
        }

        Keep(targets, _stopped);
        return true;
    }

    public void Keep(IReadOnlyList<ActionItem> targets, string why) => _kept.AddRange(targets.Select(t => t with { Note = why }));

    /// <summary>Runs <paramref name="question"/>; a signal during it ends the run, and <paramref name="fallback"/> is its answer then.</summary>
    public async Task<T> AskAsync<T>(Func<Task<T>> question, T fallback, CancellationToken cancellationToken)
    {
        try
        {
            return await question().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            (_interrupted, _stopped) = (true, Interrupt);
            return fallback;
        }
    }

    /// <summary>One removal of <paramref name="targets"/>. <paramref name="confirmed"/> says which of them an ended command removed, by its
    /// output.</summary>
    public async Task RunAsync(CommandTemplate template, IReadOnlyList<string> values, IReadOnlyList<ActionItem> targets, Func<CommandOutcome.Exited, IReadOnlyList<ActionItem>> confirmed, CancellationToken cancellationToken)
    {
        CommandOutcome outcome;
        try
        {
            outcome = await commands.RunAsync(template, values, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            (_interrupted, _stopped) = (true, Interrupt);
            Keep(targets, "not known: the signal arrived while it was removed; the next look shows whether it went");
            return;
        }

        // Inside a session every other end than 0 is in doubt: the connection to it can break while the command there goes on.
        if (outcome is not CommandOutcome.Exited exited || (exited.ExitCode != 0 && template.Limits is CommandLimits.InsideASession))
        {
            var why = outcome switch
            {
                CommandOutcome.TimedOut or CommandOutcome.Exited { ExitCode: 124 or 137 } => $"{template.Name} did not end in its time",
                CommandOutcome.Exited other => Ended(template, other),
                _ => CommandFailures.NotRun(template.Name, outcome),
            };
            _stopped = $"not attempted: {why}";
            _failures.Add(why);
            var gone = outcome is CommandOutcome.Exited cut ? confirmed(cut) : [];
            _removed.AddRange(gone);
            Keep([.. targets.Except(gone)], $"not known whether it went: {why}");
            return;
        }

        var done = confirmed(exited);
        _removed.AddRange(done);
        if (exited.ExitCode != 0)
        {
            _failures.Add(Ended(template, exited));
            Keep([.. targets.Except(done)], $"kept: {Said(exited)}");
            return;
        }

        Keep([.. targets.Except(done)], "kept: it is not what it was at the look any more");
    }

    private static string Ended(CommandTemplate template, CommandOutcome.Exited exited) =>
        string.Create(CultureInfo.InvariantCulture, $"{template.Name} ended with {exited.ExitCode}: {Said(exited)}");

    private static string Said(CommandOutcome.Exited exited) =>
        exited.Stderr.Text.Split('\n').Select(l => l.Trim('\r', ' ', '\0')).FirstOrDefault(l => l.Length > 0) ?? "it said nothing";

    /// <summary>When a container was last made or removed.</summary>
    public Task<Reading<DateTimeOffset>> ContainersChangedAsync(CancellationToken cancellationToken) => AskAsync(
        () => new WslcQuestions(commands.AsRunner(), session).AskAsync(WslcCommands.ContainersChanged, [], WslcAnswers.ContainersChanged, cancellationToken), Reading.Missing<DateTimeOffset>("interrupted"), cancellationToken);

    /// <summary>Writes down that A25 itself removed these containers: their removal is no use of their images and volumes. Not when another
    /// container came or went since the look (<paramref name="before"/> is not what the look saw, or Docker's events name one), or when the
    /// events do not tell of each removal: the next look then counts it as a use.</summary>
    public async Task RememberAsync(Reading<DateTimeOffset> before, CancellationToken cancellationToken)
    {
        if (_interrupted || _removed.Count == 0)
        {
            return;
        }

        var changed = await ContainersChangedAsync(cancellationToken).ConfigureAwait(false);
        var events = await AskAsync(
            () => new WslcQuestions(commands.AsRunner(), session).AskAsync(WslcCommands.Events, [], WslcAnswers.Events, cancellationToken), Reading.Missing<IReadOnlyList<WslcEventContainer>>("interrupted"), cancellationToken).ConfigureAwait(false);
        var store = new WslcStateStore(context.Paths, context.Files);
        var ids = _removed.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        if (before.Bind(b => changed.Bind(c => events.Map(e => (Before: b, After: c, Events: e)))) is Reading<(DateTimeOffset Before, DateTimeOffset After, IReadOnlyList<WslcEventContainer> Events)>.Available { Value: var (was, at, told) }
            && store.Read() is { Problem.Length: 0, State: { LookedAt: { } look } state } && state.ContainersChanged == was && OnlyThese(told, ids, look))
        {
            store.Write(state.Removed(ids, at));
        }
    }

    private static bool OnlyThese(IReadOnlyList<WslcEventContainer> events, IReadOnlySet<string> ids, DateTimeOffset since) =>
        events.Count(e => e.Removed && ids.Contains(e.Id)) == ids.Count && !events.Any(e => !ids.Contains(e.Id) && (e.Created >= since || (e.Removed && e.LastSeen >= since)));

    /// <summary>The whole run, with the used space of the session's disk before and after. <paramref name="bytes"/>: what the removed objects
    /// held when that is known; otherwise the difference of the used space.</summary>
    public async Task<ActionRun> EndAsync(ActionPreview preview, long? bytes, IReadOnlyList<string> notes, CancellationToken cancellationToken)
    {
        var ask = new WslcQuestions(commands.AsRunner(), session);
        var after = _interrupted || _removed.Count == 0
            ? Reading.Missing<WslcSpace>("not read")
            : await AskAsync(() => ask.AskAsync(WslcCommands.FreeSpace, [], WslcAnswers.Space, cancellationToken), Reading.Missing<WslcSpace>("not read"), cancellationToken).ConfigureAwait(false);
        var before = preview.Facts.TryGetValue(UsedFact, out var used) ? used : (long?)null;
        var now = after.Map(a => (long?)a.Used).ValueOr(null);
        if (after is Reading<WslcSpace>.Available { Value: var space })
        {
            var store = new WslcStateStore(context.Paths, context.Files);
            if (store.Read() is { Problem.Length: 0, State: { Disk: { } disk } state })
            {
                store.Write(state with { Disk = disk with { At = context.Clock.GetUtcNow(), Total = space.Total, Free = space.Free } });
            }
        }

        var freed = bytes ?? (_removed.Count == 0 ? 0 : before - now);
        return new ActionRun(
            _removed.Count,
            freed is { } f ? Math.Max(f, 0) : null,
            (bytes is null ? "the used space on the disk of WSL containers before and after, as df counts it" : "the sizes of the removed files") + "; the file of that disk on the Windows drive stays as large until it is compacted",
            before,
            now,
            _removed,
            commands.Ran,
            string.Join("; ", _failures.Distinct(StringComparer.Ordinal).Take(5)))
        {
            NotRemoved = _kept,
            Notes = notes,
            Interrupted = _interrupted,
        };
    }

    /// <summary>The used bytes of the session's disk at the preview.</summary>
    public const string UsedFact = "usedBytes";
}
