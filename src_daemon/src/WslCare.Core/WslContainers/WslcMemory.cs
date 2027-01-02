using WslCare.Core.Config;
using WslCare.Core.Processes.Policy;

namespace WslCare.Core.WslContainers;

/// <summary>
/// How one look changes what is known of WSL containers (<see cref="WslcState"/>). Pure. Each step may make a use longer than it was, never shorter:
/// a date that is not certain is the later one.
/// </summary>
public static class WslcMemory
{
    /// <summary>The most entries of one kind that are kept; not configurable. The runs of 30 days of some 30 volumes, or of a year of 2.</summary>
    public const int MaxEntries = 1_000;

    /// <summary>A container explains the read of a layer when it was made in the same minute.</summary>
    private static readonly TimeSpan SameTime = TimeSpan.FromMinutes(1);

    /// <summary>The longest age that the settings ask for: no longer is anything kept.</summary>
    public static TimeSpan Keep(EffectiveConfig config) =>
        TimeSpan.FromDays(Math.Max(config.Int(ConfigKeys.WslContainers.UnusedDays), config.Int(ConfigKeys.WslContainers.UnreadDays))) + WslcRules.ReadTimeError;

    public static WslcState Next(WslcState before, WslcSight sight, DateTimeOffset now, TimeSpan keep)
    {
        var (containers, runs) = Containers(before, sight, now);
        var told = sight.Events.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        // An event that Docker has lost never comes back, so a container that is gone from both needs no name any more.
        var over = containers.Where(c => c.Gone && !told.Contains(c.Id)).ToList();
        var (unseen, accounted) = Unexplained(before, sight, containers, now);
        var state = before with
        {
            LookedAt = now,
            ContainersChanged = sight.ContainersChanged,
            Containers = [.. containers.Except(over).OrderByDescending(c => c.LastUse).ThenBy(c => c.Id, StringComparer.Ordinal)],
            Runs = [.. before.Runs, .. runs, .. over.SelectMany(c => c.Runs())],
            Places = [.. before.Places, .. over.SelectMany(c => c.Places())],
            ImageUses = ImageUses(before, sight, over),
            Accounted = accounted,
            Unseen = [.. before.Unseen, .. unseen],
        };
        return Thinned(WithoutOld(state, now - keep), MaxEntries);
    }

    /// <summary><paramref name="state"/> with at most <paramref name="most"/> entries of each kind. Only when there are more containers, volumes or
    /// images than that, something is forgotten, and the state says so.</summary>
    public static WslcState Thinned(WslcState state, int most)
    {
        // One that is gone can go to the runs early; one that is there cannot be left out without a word.
        var over = state.Containers.OrderBy(c => c.Gone).ThenByDescending(c => c.LastUse).Skip(most).ToList();
        var runs = WslcStretches.Thinned(WslcStretches.Joined(state.Runs.Concat(over.SelectMany(c => c.Runs())), WslcRun.KeyOf, WslcRun.Join), WslcRun.KeyOf, WslcRun.Join, most);
        var unseen = WslcStretches.Thinned(WslcStretches.Joined(state.Unseen, u => u.Of, WslcUnseenUse.Join), u => u.Of, WslcUnseenUse.Join, most);
        var places = Ranked(state.Places.Concat(over.SelectMany(c => c.Places())));
        var held = state.Held.Concat(places.Skip(most).Select(p => new WslcHeldVolume(p.Volume, IsAboveProtected(p.Destination) ? DateTimeOffset.MaxValue : p.LastUse)))
            .GroupBy(h => h.Volume, StringComparer.Ordinal).Select(g => g.MaxBy(h => h.Until)!).OrderBy(h => h.Volume, StringComparer.Ordinal).ToList();
        var images = Images(state.ImageUses.Concat(over.Where(c => c.Image.Length > 0).Select(c => new WslcImageUse(c.Image, c.LastUse))));
        var (keptRuns, keptUnseen) = (Newest(runs, most), Newest(unseen, most));
        IEnumerable<DateTimeOffset?> lost =
        [
            state.ForgottenUntil,
            .. runs.Except(keptRuns).Select(r => (DateTimeOffset?)r.Until),
            .. unseen.Except(keptUnseen).Select(u => (DateTimeOffset?)u.Until),
            .. images.Skip(most).Select(u => (DateTimeOffset?)u.LastUse),
            over.Any(c => !c.Gone) ? state.LookedAt : null,
        ];
        return state with
        {
            Containers = over.Count == 0 ? state.Containers : [.. state.Containers.Except(over)],
            Runs = keptRuns,
            Unseen = keptUnseen,
            Places = [.. places.Take(most)],
            Held = held.Count <= most ? held : [new WslcHeldVolume(WslcMount.Every, held.Max(h => h.Until))],
            ImageUses = [.. images.Take(most)],
            // A date that is left out counts as news at the next look, so it keeps more.
            Accounted = [.. state.Accounted.Take(most)],
            ForgottenUntil = lost.Max(),
        };
    }

    /// <summary>Every container that is known, and the runs of the live ones that ended with a start that is new.</summary>
    private static (IReadOnlyList<SeenContainer> All, IReadOnlyList<WslcRun> Runs) Containers(WslcState state, WslcSight sight, DateTimeOffset now)
    {
        var seen = state.Containers.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var live = sight.Containers.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var past = sight.Events.Where(e => !live.Contains(e.Id)).ToList();
        var runs = new List<WslcRun>();
        foreach (var gone in seen.Values.Where(c => !c.Gone && !live.Contains(c.Id)).ToList())
        {
            seen[gone.Id] = gone with { Gone = true, LastUse = now };
        }

        foreach (var container in sight.Containers)
        {
            var before = state.Containers.FirstOrDefault(c => c.Id == container.Id);
            var sign = container.Stopped ? container.LastChange : now;
            // After a machine that stopped hard Docker may not know when a container ended: one that the last look saw at work, and that says it
            // ended before that look, ended at any time until now.
            var use = before is null || before.LastUse <= sign ? sign : before.LastSign == state.LookedAt ? now : before.LastUse;
            var entry = new SeenContainer(container.Id, container.Image, container.Created, container.Started, use, sign, false, Named(before, container.Mounts));
            seen[container.Id] = entry;
            // What ran at a read had ended by the next start.
            if (container.Started is { } start && (before?.StartedAt ?? container.Created) is var made && made < start)
            {
                runs.AddRange((entry with { StartedAt = made, LastUse = start, LastSign = start }).Runs());
            }
        }

        // What was known to be gone stays as it is: it cannot be used again.
        foreach (var last in past.Where(e => state.Containers.FirstOrDefault(c => c.Id == e.Id) is not { Gone: true }))
        {
            var before = state.Containers.FirstOrDefault(c => c.Id == last.Id);
            // Without its removal among the events it was made after the list was read, or ended at any time until now.
            var end = last.Removed ? last.LastSeen : now;
            seen[last.Id] = new SeenContainer(
                last.Id,
                before is { Image.Length: > 0 } ? before.Image : IdOf(last.ImageName, sight.Images),
                before?.CreatedAt ?? last.Created,
                before?.StartedAt,
                before is null ? end : WslcState.Later(before.LastUse, end),
                before is null ? last.LastSeen : WslcState.Later(before.LastSign, last.LastSeen),
                last.Removed,
                Named(before, last.Mounts));
        }

        return ([.. seen.Values], runs);
    }

    /// <summary>The uses that nobody saw: of images, by the date of their layer, and by any container, by the folder of the containers.</summary>
    /// <remarks>
    /// The folder keeps ONE date, so a container that was seen to come or to go says nothing about another one before it. Only Docker's events
    /// tell of all, and only when they reach back to the last look: Docker forgets them with each stop of the machine and after the last 256.
    /// </remarks>
    private static (IReadOnlyList<WslcUnseenUse> Unseen, IReadOnlyList<WslcLayerDate> Accounted) Unexplained(WslcState before, WslcSight sight, IReadOnlyList<SeenContainer> seen, DateTimeOffset now)
    {
        var unseen = new List<WslcUnseenUse>();
        var accounted = new HashSet<WslcLayerDate>();
        foreach (var layer in sight.Images.GroupBy(i => i.Layer, StringComparer.Ordinal))
        {
            // An image without a date tells nothing of itself; a container made from it changes the folder. A download writes the file "link" and
            // does not read it.
            if (!sight.Layers.TryGetValue(layer.Key, out var use) || use.Read <= use.Written)
            {
                continue;
            }

            var date = new WslcLayerDate(layer.Key, use.Read);
            accounted.Add(date);
            if (!before.Accounted.Contains(date) && !seen.Any(c => c.CreatedAt is { } made && (made - use.Read).Duration() <= SameTime && layer.Any(i => i.Id == c.Image)))
            {
                unseen.Add(new WslcUnseenUse(layer.Key, layer.First().Shown, use.Read, now, use.Read));
            }
        }

        // The last look saw every container that was there, so another one was made after it.
        if (before.LookedAt is { } last && sight.ContainersChanged != before.ContainersChanged && !sight.Events.Any(e => (e.Created ?? e.LastSeen) <= last))
        {
            unseen.Add(new WslcUnseenUse(WslcState.AnyContainer, string.Empty, last, now, last));
        }

        return (unseen, [.. accounted]);
    }

    /// <summary>The state without what ended before <paramref name="horizon"/>: no age in the settings asks for it.</summary>
    private static WslcState WithoutOld(WslcState state, DateTimeOffset horizon)
    {
        var (runs, unseen) = (state.Runs.ToLookup(r => r.Until < horizon), state.Unseen.ToLookup(u => u.Until < horizon));
        return state with
        {
            Runs = [.. runs[false]],
            Unseen = [.. unseen[false]],
            Places = [.. state.Places.Where(p => p.LastUse >= horizon || IsAboveProtected(p.Destination))],
            Held = [.. state.Held.Where(h => h.Until >= horizon)],
            ForgottenUntil = runs[true].Select(r => (DateTimeOffset?)r.Until).Concat(unseen[true].Select(u => (DateTimeOffset?)u.Until)).Append(state.ForgottenUntil).Max(),
        };
    }

    /// <summary>Each place once, in the order in which they are kept: first those below which a file can be protected, then the newest of each
    /// volume in turn, so that one volume with many places does not push out another.</summary>
    private static IReadOnlyList<WslcPlace> Ranked(IEnumerable<WslcPlace> places) =>
    [
        .. places.GroupBy(p => (p.Volume, p.Destination)).Select(g => g.MaxBy(p => p.LastUse)!)
            .GroupBy(p => p.Volume, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .SelectMany(g => g.OrderByDescending(p => IsAboveProtected(p.Destination)).ThenByDescending(p => p.LastUse).ThenBy(p => p.Destination, StringComparer.Ordinal).Select((p, turn) => (Place: p, Turn: turn)))
            .OrderByDescending(p => IsAboveProtected(p.Place.Destination)).ThenBy(p => p.Turn).Select(p => p.Place),
    ];

    /// <summary>Whether <paramref name="destination"/> makes files protected that are not by their path in the volume alone: it is a protected
    /// place, a home (<c>git</c> below it), the folder of homes, or the parent of Claude's temp folder.</summary>
    private static bool IsAboveProtected(string destination) =>
        new[] { string.Empty, "/git", "/someone/git", "/claude" }.Any(below => NeverList.IsProtectedPath(destination.TrimEnd('/') + below));

    /// <summary>Only images that are there: one that comes back has the dates of its download.</summary>
    private static IReadOnlyList<WslcImageUse> ImageUses(WslcState state, WslcSight sight, IReadOnlyList<SeenContainer> over)
    {
        var there = sight.Images.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        return Images(state.ImageUses.Concat(over.Select(c => new WslcImageUse(c.Image, c.LastUse))).Where(u => there.Contains(u.Image)));
    }

    private static IReadOnlyList<WslcImageUse> Images(IEnumerable<WslcImageUse> uses) =>
        [.. uses.GroupBy(u => u.Image, StringComparer.Ordinal).Select(g => g.MaxBy(u => u.LastUse)!).OrderByDescending(u => u.LastUse).ThenBy(u => u.Image, StringComparer.Ordinal)];

    private static IReadOnlyList<T> Newest<T>(IReadOnlyList<T> all, int most)
        where T : IWslcStretch =>
        all.Count <= most ? all : [.. all.OrderByDescending(s => s.Until).Take(most)];

    /// <summary>The mounts that can matter: nobody can name a volume in the settings whose name Docker made up.</summary>
    private static IReadOnlyList<WslcMount> Named(SeenContainer? before, IReadOnlyList<WslcMount> mounts) =>
        [.. (before?.Mounts ?? []).Concat(mounts.Where(m => m.Volume == WslcMount.Every || WslcPlaces.IsVolumeName(m.Volume))).Distinct()];

    /// <summary>The id of the image that <paramref name="name"/> means now; empty when none does.</summary>
    private static string IdOf(string name, IReadOnlyList<WslcImage> images) =>
        images.FirstOrDefault(i => i.Id == name || i.Names.Contains(name, StringComparer.Ordinal) || i.Names.Contains(name + ":latest", StringComparer.Ordinal) || i.Digests.Contains(name, StringComparer.Ordinal))?.Id ?? string.Empty;
}
