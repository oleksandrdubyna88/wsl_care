using System.Globalization;
using System.Text.Json;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Actions.WslContainers;
using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Records;
using WslCare.Core.WslContainers;

namespace WslCare.TestSupport;

/// <summary>
/// A PC with WSL containers, held in memory: it answers every command of A25 to A27 under the PRODUCT's policy, in the form that the real
/// programs answer in, and a removal changes it. Nothing real is asked. A test says what is there, and <see cref="Before"/> changes it in the
/// middle of a run.
/// </summary>
public sealed class WslcWorld
{
    public static readonly DateTimeOffset Now = FixedTimeProvider.DefaultNow;

    public const string Account = "me";

    public const string Session = "wslc-cli-me";

    public const string Options = """{ "dryRun": false, "wslContainers": { "volumes": ["models"] } }""";

    public static readonly IReadOnlyList<CommandTemplate> Templates =
        [.. WslcCommands.Reads, WslcCleanupCommands.OpenDefault, WslcCleanupCommands.ContainerRemove, WslcCleanupCommands.ImageRemove, WslcCleanupCommands.FileList, WslcCleanupCommands.FileRemove];

    public WslcWorld()
        : this(new RecordingCommandRunner { Policy = CommandPolicy.Product })
    {
    }

    /// <param name="runner">A runner that answers other commands itself.</param>
    public WslcWorld(RecordingCommandRunner runner) => Runner = runner.ScriptEffect(argv => Find(argv) is not null, Answer);

    public RecordingCommandRunner Runner { get; }

    public bool Installed { get; set; } = true;

    public bool Elevated { get; set; }

    public bool MachineRuns { get; set; } = true;

    public List<string> Sessions { get; } = [Session];

    public List<WslcContainer> Containers { get; } = [];

    public List<WslcImage> Images { get; } = [];

    public Dictionary<string, LayerUse> Layers { get; } = new(StringComparer.Ordinal);

    public List<WslcVolume> Volumes { get; } = [];

    /// <summary>The files of each volume.</summary>
    public Dictionary<string, List<WslcFile>> Files { get; } = new(StringComparer.Ordinal);

    public List<WslcEventContainer> Events { get; } = [];

    public WslcSpace Space { get; set; } = new(1000, 900, 100);

    /// <summary>The symbolic links of each volume.</summary>
    public Dictionary<string, List<WslcLink>> Links { get; } = new(StringComparer.Ordinal);

    public const string FirstEngine = "00000000-0000-4000-8000-000000000001";

    /// <summary>Docker's own id: another one is another disk.</summary>
    public string Engine { get; set; } = FirstEngine;

    /// <summary>When a container was last made or removed.</summary>
    public DateTimeOffset ContainersChanged { get; set; } = Ago(300);

    public string MountOptions { get; set; } = "rw,relatime";

    /// <summary>The clock inside the session, against <see cref="Now"/>.</summary>
    public TimeSpan ClockGap { get; set; }

    /// <summary>How much time passed inside since the run began: <see cref="Before"/> moves it on.</summary>
    public TimeSpan Elapsed { get; set; }

    /// <summary>The time inside the session.</summary>
    public DateTimeOffset Inside => Now + ClockGap + Elapsed;

    /// <summary>Called with the name of each template before its answer.</summary>
    public Action<string> Before { get; set; } = static _ => { };

    /// <summary>Commands that do not answer as usual, by the name of their template.</summary>
    public Dictionary<string, CommandOutcome> Broken { get; } = new(StringComparer.Ordinal);

    /// <summary>What was asked, by the names of the templates.</summary>
    public IReadOnlyList<string> Asked => [.. Runner.Requests.Select(r => Find(r.Argv)?.Name ?? "?" + r.Display)];

    public static string Id(int n) => n.ToString("x64", CultureInfo.InvariantCulture);

    public static string ImageId(int n) => "sha256:" + Id(n);

    public static DateTimeOffset Ago(double days) => Now.AddDays(-days);

    public WslcContainer Container(int n, double days, string state = "exited", int image = 90, params WslcMount[] mounts)
    {
        var container = new WslcContainer(Id(n), $"box-{n}", ImageId(image), state, Ago(days + 1), Ago(days), Ago(days), mounts, new Dictionary<string, string>(StringComparer.Ordinal));
        Containers.Add(container);
        return container;
    }

    /// <summary>A pulled image whose top layer was last read <paramref name="readDays"/> days ago.</summary>
    public WslcImage Image(int n, double readDays, double writtenDays = 400)
    {
        var image = new WslcImage(ImageId(n), [$"example/app-{n}:1"], [$"example/app-{n}@sha256:{Id(n)}"], Ago(writtenDays), 1_000_000_000L * n, $"layer{n}", new Dictionary<string, string>(StringComparer.Ordinal));
        Images.Add(image);
        Layers[image.Layer] = new LayerUse(Ago(readDays), Ago(writtenDays));
        return image;
    }

    /// <summary>The last image, changed.</summary>
    public void LastImage(Func<WslcImage, WslcImage> change) => Images[^1] = change(Images[^1]);

    public void Volume(string name, params WslcFile[] files)
    {
        Volumes.Add(new WslcVolume(name, "local", WslcPlaces.FolderOf(name), false, new Dictionary<string, string>(StringComparer.Ordinal)));
        Files[name] = [.. files];
        Links[name] = [];
    }

    /// <summary>A file of <paramref name="mb"/> MB, last read <paramref name="readDays"/> days ago and written a year ago.</summary>
    public static WslcFile File(long inode, string path, double readDays, long mb = 500) => new(inode, 1, mb * 1_000_000, Ago(readDays), Ago(365), Ago(365), path);

    public ActionContext Context(LinuxSandbox sandbox, string config = Options, RunTrigger trigger = RunTrigger.Timer, string runId = "run-1", DateTimeOffset? now = null)
    {
        sandbox.Write("/home/me/.config/wsl-care/config.json", config);
        var loaded = ConfigLoader.Load(sandbox.Paths, sandbox.Files);
        if (loaded.IsObserveOnly)
        {
            throw new InvalidOperationException("the test configuration must pass the real validator");
        }

        return new ActionContext(sandbox.Paths, sandbox.Files, new FixedTimeProvider(now ?? Now), loaded.Config, trigger, new TargetUserResult.None("machine-scoped")) { RunId = runId };
    }

    public ActionCommands Commands(ICleanupAction action, ActionContext context) => new(action, Runner, context.TargetUser, []);

    /// <summary>A PC that was watched for long, without anything seen but what a test adds.</summary>
    public static WslcState Watched { get; } = WslcState.Empty with { Engine = FirstEngine, LookedAt = Ago(1), ContainersChanged = Ago(300) };

    /// <summary>The state file of a PC that was watched for long, as if the timer's first week were over for <paramref name="names"/>.</summary>
    public static void WeekOver(LinuxSandbox sandbox, params string[] names) =>
        new WslcStateStore(sandbox.Paths, sandbox.Files).Write(Watched with { FirstLooks = [.. names.Select(n => new WslcFirstLook(n, Ago(8), Ago(1)))] });

    /// <summary>As if a look had noticed every unseen use of the images on the day of it.</summary>
    public void Noticed(LinuxSandbox sandbox) => new WslcStateStore(sandbox.Paths, sandbox.Files).Write(State(sandbox) with
    {
        Unseen = [.. Images.Select(i => (Image: i, Layers[i.Layer].Read)).Select(u => new WslcUnseenUse(u.Image.Layer, u.Image.Shown, u.Read, u.Read.AddHours(1), u.Read))],
        Accounted = [.. Layers.Select(l => new WslcLayerDate(l.Key, l.Value.Read))],
    });

    public static WslcState State(LinuxSandbox sandbox) => new WslcStateStore(sandbox.Paths, sandbox.Files).Read().State;

    private static CommandTemplate? Find(IReadOnlyList<string> argv) => Templates.FirstOrDefault(t => t.Executable == argv[0] && t.Matches([.. argv.Skip(1)]));

    private CommandOutcome Answer(CommandRequest request)
    {
        var name = Find(request.Argv)!.Name;
        Before(name);
        if (Broken.TryGetValue(name, out var broken))
        {
            return broken;
        }

        return name switch
        {
            WslcHostCommands.Name => Said($"wslc.program={Installed}\nwslc.elevated={Elevated}\nwslc.account={Account}\n{(MachineRuns ? "wslc.machine=vmmem" + Session + "\n" : string.Empty)}end=1\n"),
            "wslc-sessions" => Said("ID  Creator PID  Display Name\r\n" + string.Concat(Sessions.Select((s, i) => $"{i + 1}   {100 + i}          {s}\r\n"))),
            "wslc-open-default" => Opened(),
            "wslc-clock" => Said(Inside.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) + "\n"),
            "wslc-engine" => Said(Engine + "\n"),
            "wslc-containers-changed" => Said(Time(ContainersChanged)),
            "wslc-mounts" => Said($"22 1 8:0 / / ro,relatime - ext4 /dev/sda ro\n30 22 8:16 / /var/lib/docker {MountOptions} - ext4 /dev/sdb rw,discard\n"),
            "wslc-free-space" => Said($"1B-blocks Used Avail\n{Space.Total} {Space.Used} {Space.Free}\n"),
            "wslc-containers" => Lines(Containers.Select(c => c.Id)),
            "wslc-container-inspect" => Inspected(request, Containers.Select(c => (c.Id, Row(c)))),
            "wslc-images" => Lines(Images.Select(i => i.Id)),
            "wslc-image-inspect" => Inspected(request, Images.Select(i => (i.Id, Row(i)))),
            "wslc-layer-uses" => Said(string.Concat(Layers.Select(l => $"{Time(l.Value.Read)}|{Time(l.Value.Written)}|{l.Key}/link\0"))),
            "wslc-volumes" => Lines(Volumes.Select(v => v.Name)),
            "wslc-volume-inspect" => Inspected(request, Volumes.Select(v => (v.Name, Row(v)))),
            "wslc-events" => Lines(Events.SelectMany(Rows).Where(e => e.At <= Until(request)).Select(e => e.Line)),
            "wslc-disk-use" => Said(DiskUse()),
            "wslc-volume-files" => Said(FileList(request)),
            "wslc-volume-file-remove" => RemoveFiles(request),
            "wslc-container-remove" => RemoveContainer(request.Argv[^1]),
            "wslc-image-remove" => Remove(Images.RemoveAll(i => i.Id == request.Argv[^1]), request.Argv[^1]),
            _ => throw new InvalidOperationException($"the world does not know {name}"),
        };
    }

    private CommandOutcome Opened()
    {
        Sessions.Add(Session);
        return Said("CONTAINER ID  NAME\r\n");
    }

    private CommandOutcome RemoveContainer(string id)
    {
        ContainersChanged = Inside;
        Events.Add(new WslcEventContainer(id, string.Empty, null, Inside, []));
        return Remove(Containers.RemoveAll(c => c.Id == id), id);
    }

    private CommandOutcome Remove(int removed, string id)
    {
        Space = Space with { Used = Space.Used - (removed * 10), Free = Space.Free + (removed * 10) };
        return removed > 0 ? Said(id + "\r\n") : RecordingCommandRunner.Exited(1, string.Empty, "No such object\r\n");
    }

    /// <summary>What the real <c>find</c> would do: every condition again, for each file that is named.</summary>
    private CommandOutcome RemoveFiles(CommandRequest request)
    {
        var (argv, volume) = (request.Argv, VolumeOf(request));
        var (size, days) = (Number(argv, "-size"), Number(argv, "-atime"));
        var gone = Files[volume].Where(f =>
            f.Links == 1 && f.Bytes > size && new[] { f.Read, f.Written, f.Changed }.All(t => Math.Floor((Inside - t).TotalDays) > days)
            && Enumerable.Range(0, argv.Count - 3).Any(i => argv[i] == "-inum" && argv[i + 1] == f.Inode.ToString(CultureInfo.InvariantCulture) && argv[i + 3] == WslcPlaces.PatternOf(volume, f.Path))).ToList();
        Files[volume].RemoveAll(gone.Contains);
        return Said(string.Concat(gone.Select(f => $"{f.Inode}|{f.Bytes}|{f.Path}\0")));
    }

    private static long Number(IReadOnlyList<string> argv, string option) =>
        long.Parse(argv[argv.ToList().IndexOf(option) + 1].Trim('+', 'c'), CultureInfo.InvariantCulture);

    /// <summary>What the real <c>find</c> prints: large files and those with an asked name, every link, and the folders with an asked name.</summary>
    private string FileList(CommandRequest request)
    {
        var (volume, argv) = (VolumeOf(request), request.Argv.ToList());
        var folders = argv.LastIndexOf("-type") is var type && argv[type + 1] == "d" ? argv[type..] : [];
        var files = argv[..(argv.Count - folders.Count)];
        var size = Number(files, "-size");
        bool Asked(List<string> part, string path) => path[(path.LastIndexOf('/') + 1)..] is var name
            && Enumerable.Range(0, part.Count).Any(i => part[i] is "-name" or "-iname" && System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(part[i + 1], name, part[i] == "-iname"));
        var above = Files[volume].Select(f => f.Path).Concat(Links[volume].Select(l => l.Path)).SelectMany(p => Enumerable.Range(0, p.Length).Where(i => p[i] == '/').Select(i => p[..i])).Distinct(StringComparer.Ordinal);
        return string.Concat(Files[volume].Where(f => f.Bytes > size || Asked(files, f.Path)).Select(Listed)
            .Concat(Links[volume].Select(l => $"l|{l.Path}\0{l.Target}\0"))
            .Concat(above.Where(p => Asked(folders, p)).Select(p => $"d|{p}\0")));
    }

    private static string VolumeOf(CommandRequest request) => WslcPlaces.VolumeOf(request.Argv.First(a => a.StartsWith(WslcPlaces.VolumesFolder, StringComparison.Ordinal)))!;

    private static CommandOutcome Inspected(CommandRequest request, IEnumerable<(string Key, string Row)> rows)
    {
        var asked = request.Argv.SkipWhile(a => a != "--format").Skip(2).ToHashSet(StringComparer.Ordinal);
        var found = rows.Where(r => asked.Contains(r.Key)).ToList();
        return RecordingCommandRunner.Exited(found.Count == asked.Count ? 0 : 1, string.Concat(found.Select(r => r.Row + "\n")), found.Count == asked.Count ? string.Empty : "No such object\r\n");
    }

    private static string Row(WslcContainer c) => Array(
        Json(c.Id), Json("/" + c.Name), Json(c.Image), Json(Instant(c.Created)),
        $$"""{"Status":{{Json(c.State)}},"StartedAt":{{Json(c.Started is { } started ? Instant(started) : Never)}},"FinishedAt":{{Json(c.Stopped ? Instant(c.LastChange) : Never)}}}""",
        Array([.. c.Mounts.Select(m => m.Volume == WslcMount.Every ? $$"""{"Type":"bind","Source":"/var/lib/docker/volumes","Destination":"/backup","RW":{{(m.ReadOnly ? "false" : "true")}}}""" : $$"""{"Type":"volume","Name":{{Json(m.Volume)}},"Destination":{{Json(m.Destination)}},"RW":{{(m.ReadOnly ? "false" : "true")}}}""")]),
        Labels(c.Labels));

    private static string Row(WslcImage i) => Array(
        Json(i.Id), Array([.. i.Names.Select(Json)]), Array([.. i.Digests.Select(Json)]), Json(i.Tagged is { } at ? Instant(at) : Never), i.Bytes.ToString(CultureInfo.InvariantCulture),
        $$"""{"Name":"overlay2","Data":{"UpperDir":{{Json($"{WslcCommands.LayersFolder}/{i.Layer}/diff")}} } }""",
        Labels(i.Labels));

    private static string Row(WslcVolume v) => Array(Json(v.Name), Json(v.Driver), Json(v.Folder), Labels(v.Labels), v.HasOptions ? """{"type":"nfs"}""" : "null");

    /// <summary>As Docker reads it: a second of the epoch, or a duration before its own now.</summary>
    private DateTimeOffset Until(CommandRequest request) => request.Argv[request.Argv.ToList().IndexOf("--until") + 1] switch
    {
        var text when text.EndsWith('s') => Inside.AddSeconds(-long.Parse(text[..^1], CultureInfo.InvariantCulture)),
        var text => DateTimeOffset.FromUnixTimeSeconds(long.Parse(text, CultureInfo.InvariantCulture)),
    };

    private IEnumerable<(DateTimeOffset At, string Line)> Rows(WslcEventContainer e)
    {
        (DateTimeOffset, string) Event(string type, string action, string id, DateTimeOffset at, string attributes) =>
            (at, $$"""{"Type":"{{type}}","Action":"{{action}}","Actor":{"ID":{{Json(id)}},"Attributes":{{attributes}}},"timeNano":{{(at - DateTimeOffset.UnixEpoch).Ticks * 100}}}""");
        var image = $$"""{"image":{{Json(e.ImageName)}}}""";
        if (e.Created is { } created)
        {
            yield return Event("container", "create", e.Id, created, image);
        }

        foreach (var mount in e.Mounts)
        {
            yield return Event("volume", "mount", mount.Volume, e.LastSeen, $$"""{"container":{{Json(e.Id)}},"destination":{{Json(mount.Destination)}},"read/write":"{{(mount.ReadOnly ? "false" : "true")}}"}""");
        }

        yield return Event("container", Containers.Any(c => c.Id == e.Id) ? "start" : "destroy", e.Id, e.LastSeen, image);
    }

    private string DiskUse()
    {
        var images = Array([.. Images.Select(i => $$"""{"UniqueSize":"{{i.Bytes}}B"}""")]);
        var volumes = Array([.. Volumes.Select(v => $$"""{"Name":{{Json(v.Name)}},"Size":"{{Files[v.Name].Sum(f => f.Bytes)}}B"}""")]);
        return $$"""{"Images":{{images}},"Volumes":{{volumes}} }""";
    }

    private const string Never = "0001-01-01T00:00:00Z";

    private static string Json(string text) => $"\"{JsonEncodedText.Encode(text)}\"";

    private static string Array(params string[] parts) => $"[{string.Join(',', parts)}]";

    private static string Labels(IReadOnlyDictionary<string, string> labels) => "{" + string.Join(',', labels.Select(l => $"{Json(l.Key)}:{Json(l.Value)}")) + "}";

    private static string Listed(WslcFile f) => $"f|{f.Inode}|{f.Links}|{f.Bytes}|{Time(f.Read)}|{Time(f.Written)}|{Time(f.Changed)}|{f.Path}\0";

    private static string Instant(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);

    private static string Time(DateTimeOffset at) => ((decimal)(at - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerSecond).ToString("0.0000000000", CultureInfo.InvariantCulture);

    private static CommandOutcome Lines(IEnumerable<string> lines) => Said(string.Concat(lines.Select(l => l + "\n")));

    private static CommandOutcome Said(string text) => RecordingCommandRunner.Exited(0, text);
}
