using System.Globalization;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Records;
using WslCare.Core.WslContainers;

namespace WslCare.Core.Actions.WslContainers;

/// <summary>A27: large files with an old read date, only in the volumes that <c>wslContainers.volumes</c> names.</summary>
/// <remarks>
/// <para>A read through a read-only mount leaves no date. The TIMER leaves a volume alone when such a read was seen or cannot be ruled out. A
/// person may still choose files there: the answer of the preview says what is not known, and the run removes only the files whose keys the
/// person sent back, each still what it was (<see cref="WslcRules.Key"/>).</para>
/// <para>Files go by one <c>find</c> that asks every condition again (<see cref="VolumeFileRemoval"/>). Right before each of them the
/// containers are read: a running one that has the volume keeps it.</para>
/// </remarks>
public sealed class VolumeFileCleanup() : WslcAction("A27", "large files with an old read date in the volumes of WSL containers that the settings name", [WslcCommands.Volumes, WslcCommands.VolumeDetails, WslcCleanupCommands.FileList, WslcCleanupCommands.FileRemove]), IBoundToShownList
{
    public const string NeedsShownList = "a run of A27 that is not the timer's must pass the files that its preview showed (--only): A27 removes only those, judged again";

    /// <summary>How many files of the shown list are not what they were any more, or may not go.</summary>
    public const string ShownNotCandidatesFact = "shownNotCandidates";

    private const long Mb = 1_000_000;

    public IReadOnlyList<string> Shown(ActionPreview preview) => [.. preview.Targets.Select(t => t.Key).Take(ShownList.MaxNames)];

    protected override string What(EffectiveConfig config)
    {
        var keep = new KeepPatterns(config.TextList(ConfigKeys.WslContainers.KeepFiles)).Used;
        var never = keep.Count == 0 ? string.Empty : $"; never what matches {string.Join(", ", keep)} (the name of a file, of a folder above it or of a link to it; a store that names its models only inside a list file, as Ollama does, is not covered)";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"files of {config.Int(ConfigKeys.WslContainers.MinFileMb)} MB or more without a recorded read or change for {config.Int(ConfigKeys.WslContainers.UnreadDays)} days, in the volumes of WSL containers {string.Join(", ", config.TextList(ConfigKeys.WslContainers.Volumes))}{never}");
    }

    protected override ActionPreview? Stopped(ActionContext context, string what)
    {
        if (context.Config.TextList(ConfigKeys.WslContainers.Volumes).Count == 0)
        {
            return ActionPreview.NotHere("large files with an old read date in volumes of WSL containers", $"no volume is named in {ConfigKeys.WslContainers.Volumes.Name}");
        }

        return context.RunId.Length > 0 && context.Trigger != RunTrigger.Timer && context.ShownVolumes.Names.Count == 0
            ? ActionPreview.Of(what, 0, null, string.Empty, new Dictionary<string, long>(StringComparer.Ordinal), NeedsShownList, [])
            : null;
    }

    private protected override async Task<ActionPreview> SelectAsync(ActionContext context, string what, WslcEntry.Open open, ActionCommands commands, CancellationToken cancellationToken)
    {
        var (look, names) = (open.Look, context.Config.TextList(ConfigKeys.WslContainers.Volumes));
        var there = (await open.Ask.AskAsync(WslcCommands.Volumes, [], WslcAnswers.VolumeNames, cancellationToken).ConfigureAwait(false)).Map(all => names.Where(n => all.Contains(n, StringComparer.Ordinal)).ToList());
        var details = there is Reading<List<string>>.Available { Value: var known }
            ? await open.Ask.AskEachAsync(WslcCommands.VolumeDetails, known, WslcAnswers.Volumes, cancellationToken).ConfigureAwait(false)
            : Reading.Missing<IReadOnlyList<WslcVolume>>(there.ReasonOrEmpty);
        if (details is not Reading<IReadOnlyList<WslcVolume>>.Available { Value: var volumes })
        {
            return ActionPreview.Unavailable(what, details.ReasonOrEmpty);
        }

        var looks = new List<VolumeLook>();
        foreach (var name in names.Distinct(StringComparer.Ordinal))
        {
            looks.Add(volumes.FirstOrDefault(v => v.Name == name) is { } volume
                ? await LookAsync(context, look, volume, commands, cancellationToken).ConfigureAwait(false)
                : VolumeLook.Left(name, "does not exist"));
        }

        var timer = context.Trigger == RunTrigger.Timer;
        // A week begins when the timer first shows files that it would remove, not while it leaves the volume alone for another reason.
        IReadOnlyList<string> Names(Func<VolumeLook, bool> which) => [.. looks.Where(which).Select(v => FirstLookOf(v.Name))];
        if (WslcEntry.Record(context, look, s => timer ? s.WithFirstLooks(Names(v => v.Stop.Length == 0 && v.Files.Count > 0 && TimerStop(context, look, v).Length == 0), Names(v => v.Existed), FirstLookOf(string.Empty), look.At) : s) is { Length: > 0 } problem)
        {
            return ActionPreview.Unavailable(what, problem);
        }

        return Preview(context, what, look, looks);
    }

    private static string FirstLookOf(string volume) => "A27:" + volume;

    /// <summary>One listed volume: why none of its files may go, or its files as they were judged.</summary>
    private sealed record VolumeLook(string Name, bool Existed, string Stop, VolumeReads Reads, IReadOnlyList<WslcFile> Files, string Kept)
    {
        public static VolumeLook Left(string name, string why, bool existed = false) => new(name, existed, why, new VolumeReads(ReadsKnown.Yes, null, [], string.Empty), [], string.Empty);
    }

    private static async Task<VolumeLook> LookAsync(ActionContext context, WslcLook look, WslcVolume volume, ActionCommands commands, CancellationToken cancellationToken)
    {
        if (WslcRules.Volume(volume, look.Mounts, look.Containers, look.State) is { Length: > 0 } why)
        {
            return VolumeLook.Left(volume.Name, why, existed: true);
        }

        var (days, least) = (context.Config.Int(ConfigKeys.WslContainers.UnreadDays), context.Config.Int(ConfigKeys.WslContainers.MinFileMb) * Mb);
        var reads = WslcRules.Reads(volume.Name, look, days, context.Config.TextList(ConfigKeys.WslContainers.WritableVolumes).Contains(volume.Name, StringComparer.Ordinal));
        var size = string.Create(CultureInfo.InvariantCulture, $"+{least - 1}c");
        // Its own questions: a volume that cannot be listed says nothing about the next one.
        var listed = await new WslcQuestions(commands.AsRunner(), look.Session).AskAsync(WslcCleanupCommands.FileList, [volume.Folder, size], WslcAnswers.Listing, cancellationToken).ConfigureAwait(false);
        if (listed is not Reading<WslcListing>.Available { Value: var (files, links) })
        {
            return VolumeLook.Left(volume.Name, listed.ReasonOrEmpty, existed: true);
        }

        if (files.Select(f => f.Path).Concat(links.Select(l => l.Path)).FirstOrDefault(WslcRules.IsDatabase) is { } database)
        {
            return VolumeLook.Left(volume.Name, $"it is recognised as a database, by {database}", existed: true);
        }

        var keep = new KeepPatterns(context.Config.TextList(ConfigKeys.WslContainers.KeepFiles));
        // A person is told of a use that nobody saw; the timer counts it against each file that it can have held open.
        var facts = new WslcRules.VolumeFacts(volume.Name, new VolumeLinks(links, WslcRules.Destinations(look.State, volume.Name)), look.State, context.Trigger == RunTrigger.Timer ? look.State.Unseen : []);
        var judged = files.Select(f => (File: f, Judgement: WslcRules.File(f, facts, look.At, days, least, keep))).ToList();
        return new VolumeLook(volume.Name, true, string.Empty, reads, [.. judged.Where(j => j.Judgement.Goes).Select(j => j.File)], Counted(judged.Select(j => j.Judgement.Kept)));
    }

    private static ActionPreview Preview(ActionContext context, string what, WslcLook look, IReadOnlyList<VolumeLook> looks)
    {
        var timer = context.Trigger == RunTrigger.Timer;
        var open = looks.Where(v => v.Stop.Length == 0).Select(v => (Look: v, Why: timer ? TimerStop(context, look, v) : string.Empty, Dry: timer ? StillDry(context, look.State.FirstLook(FirstLookOf(v.Name), look.At), look.At) : null)).ToList();
        var usable = open.Where(v => v.Why.Length == 0).ToList();
        // A volume whose week is over does not wait for one that was named later.
        var (ripe, dry) = (usable.Where(v => v.Dry is null).ToList(), usable.Where(v => v.Dry is not null && v.Look.Files.Count > 0).ToList());
        var onlyRecords = ripe.All(v => v.Look.Files.Count == 0) && dry.Count > 0;
        var chosen = onlyRecords ? dry : ripe;
        var files = chosen.SelectMany(v => v.Look.Files.Select(f => Listed(v.Look, f))).OrderByDescending(f => f.Bytes).ThenBy(f => f.Volume, StringComparer.Ordinal).ThenBy(f => f.Path, StringComparer.Ordinal).ToList();
        var facts = new Dictionary<string, long>(Facts(look), StringComparer.Ordinal);
        if (context.ShownVolumes.Given)
        {
            files = [.. files.Where(f => context.ShownVolumes.Names.Contains(f.Key))];
            facts[ShownNotCandidatesFact] = context.ShownVolumes.Names.Count - files.Count;
        }

        var basis = Joined(
        [
            "the dates and sizes that the disk of WSL containers has now; a read through a read-only mount (:ro) leaves no date",
            .. looks.Where(v => v.Stop.Length > 0).Select(v => $"volume {v.Name} is left alone: {v.Stop}"),
            .. open.Where(v => v.Why.Length > 0).Select(v => $"volume {v.Look.Name} is left alone: {v.Why}"),
            .. onlyRecords ? [] : dry.Select(v => $"volume {v.Look.Name}: {DryWeek(v.Dry!.Value)}: {Named(v.Look.Files)}"),
            .. looks.Where(v => v.Kept.Length > 0).Select(v => $"kept in {v.Name}: {v.Kept}"),
        ]);
        return ActionPreview.Of(what, files.Count, files.Sum(f => f.Bytes), basis, facts, string.Empty, [.. files.Select(Item)]) with
        {
            Skip = files.Count == 0 ? Joined("nothing to remove", basis) : string.Empty,
            OwnDryWeek = onlyRecords ? DryWeek(dry.Min(v => v.Dry!.Value)) : string.Empty,
            Carry = Carry(look),
            VolumeFiles = new VolumeFileList([.. chosen.Select(v => Listed(v.Look.Name, v.Look.Reads))], [.. files.Take(ShownList.MaxNames)], ShownList.Truncates(files.Count)),
        };
    }

    /// <summary>The files of a volume that waits, in words: how many, how much, and the largest by name.</summary>
    private static string Named(IReadOnlyList<WslcFile> files)
    {
        var shown = files.OrderByDescending(f => f.Bytes).ThenBy(f => f.Path, StringComparer.Ordinal).Take(ActionPreview.MaxItems).Select(f => $"{f.Path} ({Size(f.Bytes)})").ToList();
        return string.Create(CultureInfo.InvariantCulture, $"{files.Count} file(s), {Size(files.Sum(f => f.Bytes))}: {string.Join(", ", shown)}{(files.Count > shown.Count ? $" and {files.Count - shown.Count} more" : string.Empty)}");
    }

    private static string Size(long bytes) => bytes >= 1000 * Mb ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (1000.0 * Mb):0.0} GB") : string.Create(CultureInfo.InvariantCulture, $"{bytes / Mb} MB");

    /// <summary>Why the timer leaves a volume: some read of it may have left no date.</summary>
    private static string TimerStop(ActionContext context, WslcLook look, VolumeLook volume) => volume.Reads switch
    {
        { Known: ReadsKnown.SeenReadOnly, Newest: var at } => $"a container opened it read-only{On(at)}, so the dates of its files may be too old; the timer does not remove files there, you can choose them yourself",
        { Known: ReadsKnown.No, UnknownBefore: { } day } =>
            $"{Unknown(volume.Reads)}, so a read without a date is possible; the timer can judge it from {Day(day + TimeSpan.FromDays(context.Config.Int(ConfigKeys.WslContainers.UnreadDays) + 1))} on, and you can choose the files yourself",
        { Known: ReadsKnown.No } =>
            $"{Unknown(volume.Reads)}, so a read without a date is possible; choose the files yourself, or mount the volume writable and name it in {ConfigKeys.WslContainers.WritableVolumes.Name}",
        _ => string.Empty,
    };

    /// <summary>What a person must read before choosing files of a volume; empty when its reads are known.</summary>
    private static string Warning(string volume, VolumeReads reads) => reads switch
    {
        { Known: ReadsKnown.SeenReadOnly, Newest: var at } =>
            $"A container opened volume {volume} read-only{On(at)}. Files that it read then kept their old dates. Delete only files that you know you do not need.",
        { Known: ReadsKnown.No } =>
            $"AI OS Care cannot tell whether a container read the files of volume {volume}: {Unknown(reads)}. If it was opened read-only, the recorded dates may be too old. Delete only files that you know you do not need.",
        _ => string.Empty,
    };

    /// <summary>What is not known about the reads of a volume.</summary>
    private static string Unknown(VolumeReads reads)
    {
        var ran = reads switch
        {
            { Ran: false } => string.Empty,
            { Images: { Count: > 0 } images } => $"{Named(images)} was used{On(reads.Newest)} by a container or a build that nobody saw",
            _ => $"a container that nobody saw ran{(reads.Newest is { } day ? " after " + Day(day) : string.Empty)}",
        };
        var before = reads.UnknownBefore is { } since ? $"what used it before {Day(since)} is not known, because it was not watched" : string.Empty;
        return ran.Length + before.Length == 0 ? "the uses of images leave no dates there" : string.Join(", and ", new[] { ran, before }.Where(t => t.Length > 0));
    }

    private static string On(DateTimeOffset? at) => at is { } day ? " on " + Day(day) : string.Empty;

    private static string Named(IReadOnlyList<string> images) =>
        string.Join(", ", images.Take(3)) + (images.Count > 3 ? string.Create(CultureInfo.InvariantCulture, $" and {images.Count - 3} more") : string.Empty);

    private static ListedVolume Listed(string name, VolumeReads reads) => new(
        name,
        reads.Known switch { ReadsKnown.Yes => "known", ReadsKnown.No => "unknown", _ => "seenReadOnly" },
        reads.Newest ?? reads.UnknownBefore,
        reads.Images,
        Warning(name, reads));

    private static ListedFile Listed(VolumeLook volume, WslcFile file) =>
        new(WslcRules.Key(volume.Name, file, volume.Reads), volume.Name, file.Path, file.Bytes, file.Read) { Inode = file.Inode };

    private static ActionItem Item(ListedFile file) => new("file", $"{file.Volume}: {file.Path}", file.Bytes, $"last recorded read {Day(file.LastRecordedRead)}") { Key = file.Key };

    private protected override async Task<ActionRun> RemoveAsync(ActionContext context, ActionPreview preview, WslcRemoval removal, ActionCommands commands, string session, CancellationToken cancellationToken)
    {
        var list = preview.VolumeFiles!;
        var items = preview.Targets.ToDictionary(t => t.Key, StringComparer.Ordinal);
        var most = context.Config.Int(ConfigKeys.WslContainers.MaxFiles);
        foreach (var volume in list.Files.Take(most).GroupBy(f => f.Volume, StringComparer.Ordinal))
        {
            var byFile = volume.ToDictionary(f => new FileToRemove(f.Inode, f.Path));
            foreach (var batch in VolumeFileRemoval.Batches(volume.Key, byFile.Keys))
            {
                await RemoveBatchAsync(context, commands, removal, session, preview.Carry, volume.Key, batch, f => items[byFile[f].Key], cancellationToken).ConfigureAwait(false);
            }
        }

        return await removal.EndAsync(preview, removal.Removed.Sum(r => r.Bytes ?? 0), [.. Notes(preview, list, removal, most)], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Why a batch stays: something may have read the volume since the look, also through a read-only mount; empty when nothing can.</summary>
    private static string UsedSince(IReadOnlyDictionary<string, string> carry, string volume, Reading<IReadOnlyList<WslcContainer>> containers, Reading<DateTimeOffset> changed)
    {
        if (containers is not Reading<IReadOnlyList<WslcContainer>>.Available { Value: var now } || changed is not Reading<DateTimeOffset>.Available { Value: var at })
        {
            return $"kept: {(containers.IsAvailable ? changed.ReasonOrEmpty : containers.ReasonOrEmpty)}";
        }

        var users = now.Where(c => WslcRules.Has(c.Mounts, volume)).ToList();
        return users.Any(c => !c.Stopped) ? "kept: a container that uses the volume runs now"
            : users.Any(c => c.LastChange.UtcTicks >= long.Parse(carry[LookedAtCarry], CultureInfo.InvariantCulture)) ? "kept: a container used the volume since the look"
            : Ticks(at) != carry[ChangedCarry] ? "kept: a container was made or removed since the look, and it may have read the volume"
            : string.Empty;
    }

    private static async Task RemoveBatchAsync(
        ActionContext context, ActionCommands commands, WslcRemoval removal, string session, IReadOnlyDictionary<string, string> carry, string volume, IReadOnlyList<FileToRemove> batch, Func<FileToRemove, ActionItem> item, CancellationToken cancellationToken)
    {
        IReadOnlyList<ActionItem> targets = [.. batch.Select(item)];
        if (removal.Ended(targets))
        {
            return;
        }

        var containers = await removal.AskAsync(
            () => WslcLook.ContainersAsync(new WslcQuestions(commands.AsRunner(), session), cancellationToken), Reading.Missing<IReadOnlyList<WslcContainer>>("interrupted"), cancellationToken).ConfigureAwait(false);
        var changed = containers.IsAvailable ? await removal.ContainersChangedAsync(cancellationToken).ConfigureAwait(false) : Reading.Missing<DateTimeOffset>(containers.ReasonOrEmpty);
        if (UsedSince(carry, volume, containers, changed) is { Length: > 0 } why)
        {
            removal.Keep(targets, why);
            return;
        }

        var values = VolumeFileRemoval.Values(volume, context.Config.Int(ConfigKeys.WslContainers.MinFileMb) * Mb, context.Config.Int(ConfigKeys.WslContainers.UnreadDays), batch);
        await removal.RunAsync(
            WslcCleanupCommands.FileRemove,
            WslcQuestions.Values(WslcCleanupCommands.FileRemove, session, values),
            targets,
            exited => [.. WslcAnswers.Removed(exited.Stdout.Text).Select(r => r.File).Where(batch.Contains).Select(item)],
            cancellationToken).ConfigureAwait(false);
    }

    private static IEnumerable<string> Notes(ActionPreview preview, VolumeFileList list, WslcRemoval removal, int most)
    {
        if (preview.Count > most)
        {
            yield return string.Create(CultureInfo.InvariantCulture, $"{preview.Count - most} file(s) left: one run removes at most {most} ({ConfigKeys.WslContainers.MaxFiles.Name})");
        }

        var cleaned = removal.Removed.Select(r => r.Name[..r.Name.IndexOf(':', StringComparison.Ordinal)]).ToHashSet(StringComparer.Ordinal);
        foreach (var volume in list.Volumes.Where(v => v.Warning.Length > 0 && cleaned.Contains(v.Name)))
        {
            yield return $"volume {volume.Name}: files were chosen by a person although {(volume.Reads == "seenReadOnly" ? "a container had opened it read-only" : "it is not known whether a container read them")}";
        }
    }
}
