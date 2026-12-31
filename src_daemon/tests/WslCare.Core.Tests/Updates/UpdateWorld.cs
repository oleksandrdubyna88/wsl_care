using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Updates;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Updates;

/// <summary>A machine with release 0.8.0 installed and 0.9.0 published: every download, the check of the origin and systemd are played, the
/// product's command policy is the real one, and the files are real.</summary>
internal sealed class UpdateWorld : IDisposable
{
    public const string OldProgram = "the old program";
    public const string NewProgram = "the new program";
    public const string Configuration = "// mine\n{ \"dryRun\": false, \"auto\": { \"A7\": true } }\n";

    private static readonly DateTimeOffset Published = new(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);

    private readonly LinuxSandbox _machine = new("update");

    public UpdateWorld()
    {
        _machine.Write("/opt/wsl-care/bin/wsl-care", OldProgram);
        _machine.Write("/etc/systemd/system/wsl-care.service", "[Service]\nType=oneshot\n# old\n");
        _machine.Write("/etc/systemd/system/wsl-care.timer", "[Timer]\n[Install]\n# old\n");
        _machine.Write("/etc/systemd/system/wsl-care-old.timer", "[Timer]\n[Install]\n");
        _machine.Write("/etc/systemd/system/wsl-care.service.d/50-wsl-care-config.conf", "# old drop-in\n");
        _machine.Write("/etc/wsl-care/config.json", Configuration);
        _machine.Write("/var/lib/wsl-care/history.jsonl", "{}\n");
        GhArchive = Tar((string.Empty, string.Empty), new() { [UpdateSource.GhMember] = "the GitHub CLI" });
        Release(new() { ["wsl-care"] = NewProgram, ["systemd/wsl-care.service"] = "[Service]\nType=oneshot\n# new\n", ["systemd/wsl-care.timer"] = "[Timer]\n[Install]\n# new\n", ["systemd/wsl-care-watch.timer"] = "[Timer]\n[Install]\n", ["systemd/wsl-care-recover.service"] = "[Service]\nType=oneshot\n[Install]\n" });
        Runner = new RecordingCommandRunner { Policy = CommandPolicy.Product }
            .ScriptEffect(argv => argv[0] == HealthCommands.Curl, Curl)
            .ScriptEffect(argv => argv[0] == UpdateCommands.GhName, r => File.ReadAllText(Path.Combine(r.WorkingDirectory!, UpdateCommands.BundleFile)) == "good" ? Said(string.Empty) : Exited(1))
            .ScriptEffect(argv => argv[0] == UpdateCommands.StagedName, r => Said(r.Argv[1] == "--version" ? StagedVersion : Doctor("0.9.0", healthy: true, observeOnly: StagedObserveOnly)))
            .ScriptEffect(argv => argv[0] == UpdateCommands.InstalledName, Installed)
            .ScriptEffect(argv => argv[0] == "systemctl", r => Systemctl(string.Join(' ', r.Argv.Skip(1))));
    }

    public RecordingCommandRunner Runner { get; }

    public ManualTimeProvider Clock { get; } = new(Published.AddDays(2)) { SteppedTimestamps = true };

    public byte[] Archive { get; set; } = [];

    private byte[] GhArchive { get; }

    /// <summary>systemd ends the update's unit.</summary>
    public CancellationTokenSource Stop { get; } = new();

    public string ReleaseDigest { get; set; } = string.Empty;

    public string Bundle { get; set; } = "good";

    public string StagedVersion { get; set; } = "0.9.0+abc";

    public bool StagedObserveOnly { get; set; }

    public bool NewIsHealthy { get; set; } = true;

    /// <summary>What systemctl does; a test throws here to play a cut.</summary>
    public Func<string, CommandOutcome> Systemctl { get; set; } = static _ => Said(string.Empty);

    public string PathOf(string distroPath) => _machine.Paths.DistroPath(distroPath);

    public string Read(string distroPath) => File.ReadAllText(PathOf(distroPath));

    public bool Has(string distroPath) => File.Exists(PathOf(distroPath));

    public UpdateRecord? Record => UpdateFiles.Read(_machine.Files, new UpdateLayout(_machine.Paths).Record, Core.Json.WslCareJsonContext.Default.UpdateRecord);

    /// <summary>Every file of the product, the units and the configuration that an update may touch, with its content.</summary>
    public Dictionary<string, string> Files() => new[] { "/opt/wsl-care/bin", "/etc/systemd/system", "/etc/wsl-care" }
        .SelectMany(f => Directory.GetFiles(PathOf(f), "*", SearchOption.AllDirectories)).ToDictionary(f => f, File.ReadAllText);

    public void Configure(string json) => _machine.Write("/etc/wsl-care/config.json", json);

    /// <param name="name"><c>wsl-care.lock</c>, a run's, or <c>wsl-care-update.lock</c>, another update's.</param>
    public FileStream Hold(string name)
    {
        var file = PathOf("/run/" + name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public string Switch(bool on) => UpdateSwitch.Set(_machine.Paths, _machine.Files, on);

    public ConfigLoadResult Loaded => ConfigLoader.Load(_machine.Paths, _machine.Files);

    public async Task<UpdateResult> RunAsync(bool byHand = false)
    {
        var loaded = Loaded;
        using var tuned = Tuning.Use(loaded.Config);
        return await Update(loaded).RunAsync(byHand, Stop.Token);
    }

    public Task<UpdateResult> RecoverAsync() => Update(Loaded).RecoverAsync(CancellationToken.None);

    private void Release(Dictionary<string, string> files)
    {
        var folder = UpdateSource.Folder("0.9.0");
        Archive = Tar((folder, string.Empty), files.ToDictionary(f => $"{folder}/{f.Key}", f => f.Value));
        ReleaseDigest = Hash(Archive);
    }

    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <param name="link">A folder entry, or a symbolic link when it has a target.</param>
    public static byte[] Tar((string Name, string Target) link, Dictionary<string, string> files)
    {
        using var buffer = new MemoryStream();
        using (var writer = new TarWriter(new GZipStream(buffer, CompressionLevel.Fastest)))
        {
            if (link.Name.Length > 0)
            {
                writer.WriteEntry(link.Target.Length > 0 ? new PaxTarEntry(TarEntryType.SymbolicLink, link.Name) { LinkName = link.Target } : new PaxTarEntry(TarEntryType.Directory, link.Name + "/"));
            }

            foreach (var (name, content) in files)
            {
                writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)) });
            }
        }

        return buffer.ToArray();
    }

    public void Dispose()
    {
        Stop.Dispose();
        _machine.Dispose();
    }

    private UpdateRun Update(ConfigLoadResult loaded) => new(new UpdateContext(_machine.Paths, _machine.Files, Runner, Clock, loaded, "0.8.0+old")
    {
        GhSha256 = KnownGh ?? Hash(GhArchive),
        Wait = (delay, token) =>
        {
            token.ThrowIfCancellationRequested();
            Clock.Advance(delay);
            return Task.CompletedTask;
        },
    });

    /// <summary>The pinned digest; by default that of the archive this world serves.</summary>
    public string? KnownGh { get; set; }

    private CommandOutcome Curl(CommandRequest request)
    {
        var url = request.Argv[^1];
        if (url == DaemonUpdates.ReleasesUrl)
        {
            return Said($$"""[{ "tag_name": "daemon-v0.9.0", "draft": false, "prerelease": false, "published_at": "{{Published:O}}" }]""");
        }

        var content = url == UpdateSource.GhUrl ? GhArchive
            : url == UpdateSource.ArchiveUrl("0.9.0") ? Archive
            : url == UpdateSource.DigestUrl("0.9.0") ? Encoding.UTF8.GetBytes($"{ReleaseDigest}  release.tar.gz\n")
            : url.StartsWith("https://api.github.com/", StringComparison.Ordinal) ? Encoding.UTF8.GetBytes("""{ "attestations": [{ "bundle": null, "bundle_url": "https://store.blob.core.windows.net/a/b.json.sn?sig=x" }] }""")
            : [(byte)Bundle.Length, (byte)((Bundle.Length - 1) << 2), .. Encoding.UTF8.GetBytes(Bundle)];
        File.WriteAllBytes(Path.Combine(request.WorkingDirectory!, request.Argv[^3]), content);
        return Said(string.Empty);
    }

    /// <summary>The installed program answers for what is installed at that moment.</summary>
    private CommandOutcome Installed(CommandRequest request)
    {
        var isNew = Read("/opt/wsl-care/bin/wsl-care") == NewProgram;
        return request.Argv[1] == "doctor" ? Said(Doctor(isNew ? "0.9.0" : "0.8.0", !isNew || NewIsHealthy, observeOnly: false))
            : request.Argv[^1] == "wsl-care-recover.service" ? Exited(2)
            : Said($"# new drop-in of {request.Argv[^1]}\n");
    }

    private static string Doctor(string version, bool healthy, bool observeOnly) =>
        $$"""
        { "schemaVersion": 1, "side": "wsl", "checkedAt": "2026-12-31T10:00:00Z", "healthy": {{(healthy ? "true" : "false")}}, "observeOnly": {{(observeOnly ? "true" : "false")}}, "configError": [],
          "checks": [{ "id": "eventsFollower", "state": "{{(healthy ? "ok" : "problem")}}", "detail": "it recorded nothing" }],
          "versions": [{ "component": "wsl-care", "available": true, "version": "{{version}}+abc", "reason": null }] }
        """;

    private static CommandOutcome Said(string text) => RecordingCommandRunner.Exited(0, text);

    private static CommandOutcome Exited(int code) => RecordingCommandRunner.Exited(code, string.Empty, "no");
}
