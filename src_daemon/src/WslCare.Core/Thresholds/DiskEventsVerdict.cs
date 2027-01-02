using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;

namespace WslCare.Core.Thresholds;

/// <summary>
/// <c>disk.events</c>, PURE: the storage errors of Windows' System log on the disks that hold a working volume, over the last
/// <c>disk.eventsWarnDays</c> UTC calendar days. Never above a warning: an event names its disk by number, and Windows gives the numbers
/// again after a restart, so an old event can be another disk's.
/// </summary>
public static class DiskEventsVerdict
{
    public const string Id = "disk.events";

    /// <summary>One is enough: the disk itself failed, or says that it will.</summary>
    private static readonly Dictionary<(string Provider, int Id), string> Serious = new()
    {
        [("disk", 7)] = "bad block",
        [("disk", 52)] = "failure predicted",
        [("disk", 154)] = "hardware error",
    };

    /// <summary>One alone can be a cable, a sleep or a wake-up: they count together, from <c>disk.eventsWarnCount</c>.</summary>
    private static readonly Dictionary<(string Provider, int Id), string> Repeated = new()
    {
        [("disk", 11)] = "controller error",
        [("disk", 51)] = "paging error",
        [("disk", 153)] = "retry",
        [("stornvme", ResetId)] = "reset",
        [("storahci", ResetId)] = "reset",
    };

    /// <summary>A reset names the controller's port and no disk; both drivers that write it serve internal disks.</summary>
    private const int ResetId = 129;

    public static Verdict Evaluate(WindowsDiskSample sample, EffectiveConfig config)
    {
        var (days, count) = (config.Int(ConfigKeys.Disk.EventsWarnDays), config.Int(ConfigKeys.Disk.EventsWarnCount));
        return sample.Facts.Bind(f => f.Events) switch
        {
            Reading<StorageEvents>.Available { Value: var events } =>
                Judged(events, new Disks(WorkingDisks.From(sample.Facts.Bind(f => f.Volumes), config), Models(sample.Facts)), new Window(sample.SampledAt, Math.Min(days, events.SinceDays)), count, LimitText(days, count, events.SinceDays)),
            var unread => VerdictText.Unknown(Id, LimitText(days, count, days), unread.ReasonOrEmpty),
        };
    }

    private static Dictionary<int, string> Models(Reading<WindowsDiskFacts> facts) =>
        facts.Bind(f => f.PhysicalDisks).ValueOr([]).GroupBy(d => d.Number).ToDictionary(g => g.Key, g => g.First().Model);

    /// <summary>The disks as they are today; the model lets a person see that an old number is another disk's now.</summary>
    private sealed record Disks(WorkingDisks Working, IReadOnlyDictionary<int, string> Models)
    {
        internal string NameOf(int number) => $"disk {VerdictText.Number(number)}{(Models.TryGetValue(number, out var model) ? $" ({model})" : string.Empty)}";
    }

    /// <summary>The last <paramref name="Days"/> UTC calendar days, the day of the sample included.</summary>
    private sealed record Window(DateTimeOffset At, int Days)
    {
        internal DateTimeOffset First => new DateTimeOffset(At.UtcDateTime.Date, TimeSpan.Zero).AddDays(1 - Days);
    }

    private enum Place
    {
        Working,
        Controller,
        Unplaced,
        Other,
    }

    /// <param name="Hints">How many of its errors prove nothing alone.</param>
    private sealed record Group(Place Place, string Name, bool Enough, int Hints, string Text)
    {
        internal bool Warns => Enough && Place is (Place.Working or Place.Controller);
    }

    private static Verdict Judged(StorageEvents events, Disks disks, Window window, int count, string limit)
    {
        var groups = events.Groups.Where(g => g.Day >= window.First && WordOf(g) is not null).GroupBy(g => PlaceOf(g, disks))
            .Select(g => new Group(g.Key.Place, g.Key.Name, Enough([.. g], count), g.Where(e => !Serious.ContainsKey(KeyOf(e))).Sum(e => e.Count), TextOf(g)))
            .OrderByDescending(g => g.Warns).ThenBy(g => g.Place).ThenBy(g => g.Name, StringComparer.Ordinal).ToList();
        var value = groups.Count == 0 ? $"none in {VerdictText.Number(window.Days)} days" : string.Join("; ", groups.Select(g => $"{g.Name}: {g.Text}"));
        var warns = groups.Where(g => g.Warns).ToList();
        if (warns.Count > 0)
        {
            return new(Id, Level.Warn, value, limit, WarnReason(warns));
        }

        var open = OpenQuestion(events, groups, disks.Working, window, count);
        return open.Length > 0 ? new(Id, Level.Unknown, value, limit, open) : new(Id, Level.Ok, value, limit, OkReason(groups));
    }

    private static string WarnReason(IReadOnlyList<Group> warns) => string.Join("; ", new[]
    {
        string.Join(", ", warns.Where(g => g.Place == Place.Working).Select(g => g.Name)) is { Length: > 0 } names ? $"{names}, matched by today's disk number: copy its data to another disk, then check its cable, its firmware and its health" : string.Empty,
        warns.Any(g => g.Place == Place.Controller) ? "a controller reset its disks and Windows names none of them: have a copy of the data of every internal disk, then check their cables and the firmware" : string.Empty,
    }.Where(t => t.Length > 0));

    /// <summary>Why "no warning" can not be said; empty when it can. Errors without a place can be those of the disk that has the most.</summary>
    private static string OpenQuestion(StorageEvents events, IReadOnlyList<Group> groups, WorkingDisks working, Window window, int count)
    {
        var unplaced = groups.Where(g => g.Place == Place.Unplaced).ToList();
        if (unplaced.Any(g => g.Enough) || (unplaced.Count > 0 && unplaced.Sum(g => g.Hints) + groups.Where(g => g.Place == Place.Working).Select(g => g.Hints).DefaultIfEmpty().Max() >= count))
        {
            return working.Complete ? "the events name no disk" : $"the events can be those of a working disk ({working.Unmapped})";
        }

        // Newest first, so only a day BEFORE the window proves that the window was read whole.
        return (events.Capped || events.GroupsCut) && !events.Groups.Any(g => g.Day < window.First)
            ? "there are more events than one look reads (disk.eventsMaxRead, disk.eventGroupsMax), so the older ones of these days are not known"
            : string.Empty;
    }

    private static string OkReason(IReadOnlyList<Group> groups) =>
        groups.Any(g => g.Place == Place.Other)
            ? "storage errors in Windows' System log; those of a disk without a working volume do not warn"
            : "storage errors in Windows' System log";

    private static (Place Place, string Name) PlaceOf(StorageEventGroup group, Disks disks) => group.Disk switch
    {
        Reading<int>.Available { Value: var n } when disks.Working.Numbers.Contains(n) => (Place.Working, disks.NameOf(n)),
        Reading<int>.Available { Value: var n } => (disks.Working.Complete ? Place.Other : Place.Unplaced, disks.NameOf(n)),
        _ when group.Id == ResetId => (Place.Controller, "a controller"),
        _ => (Place.Unplaced, "no disk named"),
    };

    private static bool Enough(IReadOnlyList<StorageEventGroup> groups, int count) =>
        groups.Any(g => Serious.ContainsKey(KeyOf(g))) || groups.Sum(g => g.Count) >= count;

    private static string TextOf(IEnumerable<StorageEventGroup> groups) =>
        string.Join(", ", groups.GroupBy(WordOf).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{VerdictText.Number(g.Sum(e => e.Count))} × {g.Key}"));

    private static string? WordOf(StorageEventGroup group) => Serious.GetValueOrDefault(KeyOf(group)) ?? Repeated.GetValueOrDefault(KeyOf(group));

    private static (string Provider, int Id) KeyOf(StorageEventGroup group) => (group.Provider.ToLowerInvariant(), group.Id);

    private static string LimitText(int days, int count, int read) =>
        $"warn: one bad block, hardware error or predicted failure, or {VerdictText.Number(count)} other errors (disk.eventsWarnCount), on one working disk in {(read < days ? $"{VerdictText.Number(read)} days, all that disk.eventsSinceDays reads" : $"{VerdictText.Number(days)} days (disk.eventsWarnDays)")}";
}
