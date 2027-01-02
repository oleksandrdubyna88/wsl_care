using System.Globalization;
using System.Text.Json;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Health;
using WslCare.Core.Hosting;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.Core.Systemd;

namespace WslCare.Core.Watch;

/// <summary>What the watch did about the kernel's failed allocations: why, in words, and the act when A2 ran (one or none).</summary>
public sealed record MemoryWatchResult(string Reason, IReadOnlyList<ActResult> Acts);

/// <summary>
/// The watch's second job (#250), independent of the MCP servers: the kernel could not get a large block of memory since the last look,
/// so A2 compacts the memory now and not at the next full run, up to 4 hours later. Measured on one WSL: 22 failures in two days, 15 of
/// them a refused connection between Windows and WSL (<c>vmbus_open</c>), in groups some minutes apart.
/// </summary>
/// <remarks>A2 alone. A1 would start with a global <c>sync</c> and make builds read their files again; A2's records say whether it is
/// needed. At most one reaction in <c>memory.allocationFailureCooldownMinutes</c>: a failure inside that time waits and is not lost.</remarks>
public static class MemoryWatch
{
    private static readonly ActionId A2 = ActionId.Find("A2") ?? throw new InvalidOperationException("this build holds no A2");

    private static readonly ConfigKey.BoolKey Switch = A2.Timer is TimerSwitch.Auto auto ? auto.Key : throw new InvalidOperationException("A2 has no switch for the timer");

    public static async Task<MemoryWatchResult> RunAsync(WatchContext c, ActionEngine engine, CancellationToken cancellationToken)
    {
        if (WatchRun.Closed(c, "A2") is { Length: > 0 } closed)
        {
            return Nothing(closed);
        }

        if (!c.Loaded.Config.Bool(Switch))
        {
            return Nothing($"{Switch.Name} is off: the watch does not compact the memory");
        }

        // Before the question, so a failure that comes while it is answered belongs to the next look.
        var now = c.Clock.GetUtcNow();
        var state = MemoryWatchState.Read(c.Paths, c.Files);
        var failures = await FailuresAsync(c, Since(c, state, now), cancellationToken).ConfigureAwait(false);
        return failures switch
        {
            Reading<int>.Available { Value: 0 } => Nothing("no failed allocation since the last look"),
            Reading<int>.Available { Value: var count } when Waiting(c, state, now) is { Length: > 0 } waiting => Nothing(Said(count) + waiting),
            Reading<int>.Available { Value: var count } => await ReactAsync(c, engine, new Reaction(state, now, count), cancellationToken).ConfigureAwait(false),
            _ => Nothing($"the kernel log was not read, so failed allocations are not known: {failures.ReasonOrEmpty}"),
        };
    }

    /// <summary>A look's end, and the full run's pass, which answers what came before it. A time in the future (the clock went back) says nothing.</summary>
    private static DateTimeOffset Since(WatchContext c, MemoryWatchFile state, DateTimeOffset now)
    {
        var pass = HealthWindow.SinceTimerPass(RunHistory.Read(c.Paths, c.Files).Records.Reverse(), now);
        return state.Unanswered(pass, now);
    }

    private static async Task<Reading<int>> FailuresAsync(WatchContext c, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var command = SystemdCommands.Search(since, new JournalScope.Kernel(), HealthCollector.AllocationFailure);
        return HealthParsers.SearchMatches(command, await c.Commands.RunAsync(command.ToRequest(), cancellationToken).ConfigureAwait(false)).Map(lines => lines.Count);
    }

    private static string Waiting(WatchContext c, MemoryWatchFile state, DateTimeOffset now)
    {
        var cooldown = TimeSpan.FromMinutes(c.Loaded.Config.Int(ConfigKeys.Memory.AllocationFailureCooldownMinutes));
        return state.ReactedAt is { } reacted && reacted <= now && now - reacted < cooldown
            ? string.Create(CultureInfo.InvariantCulture, $"; the watch last reacted at {reacted:HH:mm} UTC and reacts again from {reacted + cooldown:HH:mm} UTC ({ConfigKeys.Memory.AllocationFailureCooldownMinutes.Name})")
            : string.Empty;
    }

    private sealed record Reaction(MemoryWatchFile Before, DateTimeOffset LookedAt, int Failures);

    /// <summary>The reaction is on disk BEFORE the act, so a watch killed in between does not compact every five minutes; what it has
    /// answered is written only AFTER the act, so the failure is not lost either.</summary>
    private static async Task<MemoryWatchResult> ReactAsync(WatchContext c, ActionEngine engine, Reaction reaction, CancellationToken cancellationToken)
    {
        var started = reaction.Before with { SchemaVersion = Core.SchemaVersion.Current, ReactedAt = reaction.LookedAt };
        if (MemoryWatchState.Write(c.Paths, c.Files, started) is { Length: > 0 } unwritten)
        {
            return Nothing($"{Said(reaction.Failures)}; A2 was not run: the watch could not record it ({unwritten}), so it could not keep from running it every time");
        }

        var act = await engine.ExecuteAsync(new ActRequest([A2], RunTrigger.Timer, Execute: true), cancellationToken).ConfigureAwait(false);
        if (act is not ActResult.Done done)
        {
            return Nothing($"{Said(reaction.Failures)}; A2 did not run: {WatchRun.NotRun(act)}{Kept(c, reaction.Before)}");
        }

        // An A2 that failed has answered nothing: the cooldown stays, and the look after it finds the failure again, unless the timer's full run came first and tried itself.
        return done.Detail.Actions.Any(a => a.Id == A2.Text && a.Status == ActionStatus.Ran)
            ? new MemoryWatchResult($"{Said(reaction.Failures)}; A2 ran{Kept(c, started with { AnsweredTo = reaction.LookedAt })}", [act])
            : new MemoryWatchResult($"{Said(reaction.Failures)}; A2 was started and did not succeed, so the failure is not answered; the next look after the cooldown, or the timer's full run, tries again", [act]);
    }

    /// <summary>Writes the state; empty when it is written, otherwise the sentence that says it is not.</summary>
    private static string Kept(WatchContext c, MemoryWatchFile state) =>
        MemoryWatchState.Write(c.Paths, c.Files, state) is { Length: > 0 } problem ? $"; the watch could not record that ({problem})" : string.Empty;

    private static string Said(int failures) => string.Create(CultureInfo.InvariantCulture, $"{failures} failed allocation(s) in the kernel log since the last look");

    private static MemoryWatchResult Nothing(string reason) => new(reason, []);
}

/// <summary><c>{state}/memory-watch.json</c> (#250): when the watch last began a reaction (written before A2 runs, so
/// A2 may not have run), and up to when it has answered the failures.</summary>
public sealed record MemoryWatchFile(int SchemaVersion, DateTimeOffset? ReactedAt, DateTimeOffset? AnsweredTo)
{
    public static readonly MemoryWatchFile Empty = new(Core.SchemaVersion.Current, null, null);

    /// <summary>From when failures wait for an answer: the timer's last <paramref name="pass"/>, or the watch's later answer.</summary>
    public DateTimeOffset Unanswered(DateTimeOffset pass, DateTimeOffset now) => AnsweredTo is { } answered && answered <= now && answered > pass ? answered : pass;
}

/// <summary>Root's state, written atomically and read back with the state rules; a missing, unreadable or malformed file is "no reaction yet".</summary>
public static class MemoryWatchState
{
    public const string FileName = "memory-watch.json";

    public static MemoryWatchFile Read(IHostPaths paths, IFileSystem files)
    {
        try
        {
            return files.ReadStateFile(File(paths), RootFileCaps.State) is FileReadResult.Content content
                ? JsonSerializer.Deserialize(content.Bytes, WslCareJsonContext.Compact.MemoryWatchFile) ?? MemoryWatchFile.Empty
                : MemoryWatchFile.Empty;
        }
        catch (JsonException)
        {
            return MemoryWatchFile.Empty;
        }
    }

    /// <summary>Empty when written; otherwise why not.</summary>
    public static string Write(IHostPaths paths, IFileSystem files, MemoryWatchFile state)
    {
        try
        {
            files.CreateDirectory(paths.StateDirectory);
            var json = JsonSerializer.SerializeToUtf8Bytes(state, WslCareJsonContext.Compact.MemoryWatchFile);
            return files.WritePrivateFileAtomically(File(paths), json, new DeletionScope(paths.StateDirectory, "memory-watch")) is DeletionVerdict.Refused refused ? refused.Reason : string.Empty;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }

    private static string File(IHostPaths paths) => paths.Rules.Join(paths.StateDirectory, FileName);
}
