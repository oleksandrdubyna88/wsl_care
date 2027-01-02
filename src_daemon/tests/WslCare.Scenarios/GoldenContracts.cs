using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using FluentAssertions;

using WslCare.Cli;
using WslCare.Core.Docker;
using WslCare.Core.Health;
using WslCare.Core.Hosting;
using WslCare.Core.Systemd;
using WslCare.FakeTool;
using WslCare.TestSupport;

using static System.FormattableString;

namespace WslCare.Scenarios;

/// <summary>One volatile JSON path and what it is replaced with.</summary>
/// <param name="Pattern">A path over property names and <c>[*]</c> array elements, dot-separated; a leading <c>**.</c> matches
/// at any depth (<c>**.sampledAt</c>), otherwise the whole path (<c>vm.disk.usedBytes</c>).</param>
/// <param name="Why">Why the value differs between two runs of the same build over the same fixtures.</param>
internal sealed record GoldenRule(string Pattern, string Why, Func<JsonNode, JsonNode> Replace)
{
    public bool Matches(string path) =>
        Pattern.StartsWith("**.", StringComparison.Ordinal)
            ? path == Pattern[3..] || path.EndsWith("." + Pattern[3..], StringComparison.Ordinal)
            : path == Pattern;
}

/// <summary>One object picked out by a key member (<c>"id": "disk.root"</c>), whose named members are volatile.</summary>
internal sealed record GoldenObjectRule(string KeyMember, string KeyValue, string Why, IReadOnlyDictionary<string, Func<string, string>> Members)
{
    public string Name => $"{KeyMember}:{KeyValue}";
}

/// <summary>A volatile fragment INSIDE a sentence (a run id quoted in a reason), rewritten in every string.</summary>
internal sealed record GoldenTextRule(string Name, string Why, Regex Fragment, string Replacement);

/// <summary>
/// The golden JSON of the read-only verbs the extension calls (plan §15f #10, §15g m7): the BUILT CLI's answers over the
/// captured fixtures — <c>collect</c> first, then <c>status --json</c>, <c>preview --all --json</c> and <c>doctor --json</c> —
/// with every value that differs between two runs replaced by a fixed value OF THE SAME TYPE, so the extension's client
/// tests can replay them as real answers. The files live in <c>contracts/golden/head/</c>; the set frozen at a daemon tag
/// (<c>contracts/golden/daemon-0.1.0/</c>) is made at the E5 live gate, never here.
/// </summary>
/// <remarks>Linux only: the Linux binary reads the captured procfs tree; the Windows binary answers for another side. Every
/// age limit is 0 (<see cref="PreviewFlows.AllAges"/>) so the cleanup rows do not move as the fixtures age.</remarks>
internal static partial class GoldenContracts
{
    /// <summary>Set to <c>1</c> to WRITE the goldens instead of only comparing them (run in WSL or on a Linux leg).</summary>
    public const string WriteVariable = "WSL_CARE_WRITE_GOLDENS";

    public const string FixedInstant = "2000-01-01T00:00:00+00:00";

    public const string FixedRunId = "20000101T000000Z-1";

    /// <summary>The fixed root every sandbox path is rewritten under.</summary>
    public const string FixedRoot = "/golden-root";

    /// <summary>What a moving version is replaced with: the contract's own value for a build with no stamped version (plan
    /// §6, §15g M2), which a client renders rather than refuses.</summary>
    public const string FixedVersion = "unknown";

    /// <summary>The answers, in the order the files are written: the file name, and the argv that produces it.</summary>
    public static IReadOnlyList<(string File, string[] Argv)> Answers =>
    [
        ("status.json", ["status", "--json"]),
        ("preview.json", ["preview", "--all", "--json"]),
        ("doctor.json", ["doctor", "--json"]),
        ("agents-list.json", ["agents", "list", "--json"]),
    ];

    public static string HeadDirectory => Path.Combine(ReleaseFiles.Root, "contracts", "golden", "head");

    /// <summary>
    /// THE normalisation list, part 1 — paths. Every rule names a value that moves between two runs of one build over one
    /// fixture set (the clock, the CLI's pid, the temporary sandbox, the runner's own disk, the commit and the release
    /// number) and nothing else: a rule that matches nothing fails <c>GoldenContractTests</c>, and a value that moves without
    /// a rule makes the checked-in files stale, which fails it too.
    /// </summary>
    public static IReadOnlyList<GoldenRule> Rules { get; } =
    [
        new("**.sampledAt", "the instant the sample or a slow part was taken", _ => FixedInstant),
        new("**.sampleMilliseconds", "how long the fast sample took", _ => 0),
        new("**.ageSeconds", "the age of a slow part, the folder sample or a carried verdict at the time of the answer", AgeSeconds),
        new("**.ageSeconds.value", "a process's age is now minus its start", _ => 0),
        new("**.cpuIntervalSeconds.value", "an MCP server's CPU window is the LONGER of the configured second and the real wait (plan E14 S1), which a loaded runner stretches", _ => 1),
        new("**.evaluatedAt", "when a verdict was evaluated (this sample, or the end of the full run)", _ => FixedInstant),
        new("**.runId", "a run's id is its start instant and the CLI's pid", _ => FixedRunId),
        new("checkedAt", "the instant doctor answered", _ => FixedInstant),
        new("answeredAt", "the instant agents list and archive preview answered (E7.S1, E9.S1)", _ => FixedInstant),
        new("sideFolder", "the archive's side folder names this machine and its distribution (plan §15r D4)", _ => "wsl-host-distro"),
        new("zone", "the archive preview's months are in this machine's time zone", _ => "UTC"),
        new("productVersion", "the commit after +, and the release number, which every release-please bump moves (a golden pinned to it would turn the release pull request red)", _ => FixedVersion),
        new("source.id", "the random id of the sandbox's installation (#285)", _ => "00000000-0000-4000-8000-000000000001"),
        new("source.bootId", "this machine's boot (#285)", _ => "00000000-0000-4000-8000-000000000002"),
        new("vm.disk.path", "df / is the sandbox's filesystem", _ => FixedRoot),
        new("vm.disk.totalBytes", "df / is the runner's own disk", _ => 100_000_000_000L),
        new("vm.disk.usedBytes", "df / is the runner's own disk", _ => 13_000_000_000L),
        new("vm.disk.availableBytes", "df / is the runner's own disk", _ => 87_000_000_000L),
        new("vm.disk.usedPercent", "df / is the runner's own disk", _ => 13.0),
        new("slow.windowsClock.offsetSeconds", "the fake clock probe answers a captured instant, so the offset is that instant minus now", _ => 0),
        new("containerStarts.from", "the 24-hour window ends now", _ => FixedInstant),
        new("containerStarts.to", "the 24-hour window ends now", _ => FixedInstant),
        new("containerStarts.gaps[*].from", "the gap spans the window, which ends now", _ => FixedInstant),
        new("containerStarts.gaps[*].to", "the gap spans the window, which ends now", _ => FixedInstant),
        new("running.pid", "a live or wedged run is staged on THIS test process's pid (E6.S0) — fixed to a pid that is not init's", _ => 4242),
        new("running.heartbeatAt", "a live or wedged run's heartbeat is staged relative to now — it is judged against the clock (E6.S0)", _ => FixedInstant),
        new("running.heartbeatAgeSeconds", "now minus the staged heartbeat: fresh for live (0), ten minutes for wedged (600)", age => age.GetValue<double>() >= 30 ? 600 : 0),
        new("run.startedAt", "runs show: the confirmed act started now (E6.S0)", _ => FixedInstant),
        new("startedUtc", "archive run: the run started now (E9.S2b)", _ => FixedInstant),
        new("endedUtc", "archive run: the run ended now (E9.S2b)", _ => FixedInstant),
        new("filesPerSecond", "archive run: the rate this machine measured (E9.S2b)", _ => 0),
        new("megabytesPerSecond", "archive run: the rate this machine measured (E9.S2b)", _ => 0),
        new("inflight[*].archivedAtUtc", "archive status: the entry was archived by the run just before (E9.S2b)", _ => FixedInstant),
        new("lastRun.startedUtc", "archive status: the last run started now (E9.S2b)", _ => FixedInstant),
        new("lastRun.endedUtc", "archive status: the last run ended now (E9.S2b)", _ => FixedInstant),
        new("entries[*].entryId", "archive list: an entry id hashes this machine's side name (E9.S3)", _ => "0123456789abcdef"),
        new("restore.sessions[*].entryId", "archive restore: an entry id hashes this machine's side name (E9.S3 own review round C-8a)", _ => "0123456789abcdef"),
        new("entries[*].archivedAtUtc", "archive list: the entry was archived by the run just before (E9.S3)", _ => FixedInstant),
        new("run.endedAt", "runs show: the confirmed act ended now (E6.S0)", _ => FixedInstant),
    ];

    /// <summary>THE normalisation list, part 2 — objects picked out by a key member, whose figure is the runner's or the
    /// clock's rather than the fixtures'.</summary>
    public static IReadOnlyList<GoldenObjectRule> ObjectRules { get; } =
    [
        new("id", "disk.root", "df / of the runner's own disk — judged as the fixed disk above would be (13 % used: ok)", new Dictionary<string, Func<string, string>>
        {
            ["level"] = _ => "ok",
            ["value"] = _ => "13.0 %",
        }),
        new("id", "journal.history", "now minus the captured oldest journal entry: its days grow every day, and at 7 days the level turns ok — fixed as it was AT THE CAPTURE: the health capture's instant minus that entry (0.8 days, warn)", new Dictionary<string, Func<string, string>>
        {
            ["level"] = _ => "warn",
            ["value"] = value => LeadingDays().Replace(value, Invariant($"{JournalDaysAtCapture:0.0} days")),
        }),
        new("id", "clock.drift", "the captured Windows clock minus now — fixed as it was AT THE CAPTURE: the clock probe's process start minus the capture's instant (+0.19 s, within the limit, so ok with the product's own sentence for that case)", new Dictionary<string, Func<string, string>>
        {
            ["level"] = _ => "ok",
            ["value"] = value => LeadingOffset().Replace(value, Invariant($"{ClockOffsetAtCapture:+0.00;-0.00} s")),
            ["reason"] = _ => "the distro's clock agrees with Windows'",
        }),
        new("component", "wsl-care", "doctor's own version: the release number every release-please bump moves", new Dictionary<string, Func<string, string>>
        {
            ["version"] = _ => FixedVersion,
        }),
    ];

    /// <summary>THE normalisation list, part 3 — fragments inside sentences.</summary>
    public static IReadOnlyList<GoldenTextRule> TextRules { get; } =
    [
        new("runIdInText", "a run id quoted in a reason or a basis (its start instant and the CLI's pid)", RunIdInText(), FixedRunId),
        new("pidInText", "a pid quoted in a running state's reason — a live or wedged run is staged on THIS test process (E6.S0)", PidInText(), "pid 4242"),
        new("heartbeatAgeInText", "a wedged run's heartbeat age quoted in its reason: now minus the staged heartbeat (E6.S0)", HeartbeatAgeInText(), "heartbeat is 600 s old"),
        new("detailDayInText", "a run detail's day folder in its path: the UTC day the confirmed act ran (E6.S0)", DetailDayInText(), "runs/2000-01-01/"),
    ];

    /// <summary>The identity mappings, learnt once from the checked-in captured fixtures.</summary>
    public static FixtureIdentity Identity => IdentityOnce.Value;

    private static readonly Lazy<FixtureIdentity> IdentityOnce = new(() => FixtureIdentity.LearnFrom(Path.Combine(ReleaseFiles.Root, "src_daemon", "tests", "fixtures")));

    /// <summary>The journal's span at the health capture: its instant minus the oldest entry the captured boots list names.</summary>
    private static double JournalDaysAtCapture =>
        (HealthFixture.CapturedAt - HealthParsers.OldestJournalEntry(HealthFixture.Read("journalctl-list-boots.out")).ValueOr(HealthFixture.CapturedAt)).TotalDays;

    /// <summary>The Windows clock offset at the health capture: the captured probe's process start minus the capture's
    /// instant (the launch instant the live collection used).</summary>
    private static double ClockOffsetAtCapture =>
        HealthParsers.WindowsClock(HealthFixture.Read("powershell-clock.out")).ValueOr(new WindowsClockAnswer(HealthFixture.CapturedAt, HealthFixture.CapturedAt, string.Empty))
            .ProcessStartedAt.Subtract(HealthFixture.CapturedAt).TotalSeconds;

    private static JsonNode AgeSeconds(JsonNode node) => node is JsonObject ? node : 0;

    /// <summary>Runs the built CLI over the captured fixtures and answers each file's normalised text, plus which rules
    /// matched.</summary>
    public static async Task<(IReadOnlyList<(string File, string Text)> Files, IReadOnlySet<string> Matched)> ProduceAsync()
    {
        using var home = CollectFlows.Captured("golden");
        home.Script(DockerCommands.Executable, DockerCommands.Version.Arguments, 0, $"docker/{DockerFixture.Name}/version.out");
        Directory.CreateDirectory(Path.GetDirectoryName(home.Paths.UserConfigFile)!);
        await File.WriteAllTextAsync(home.Paths.UserConfigFile, PreviewFlows.AllAges, TestContext.Current.CancellationToken);
        ProcfsFixture.CopyTo(home.SandboxRoot);
        PlantAgent(home);
        (await home.RunAsync("collect")).Exit.Should().Be((int)ExitCode.Ok, "the goldens follow one recorded full run");

        var matched = new HashSet<string>(StringComparer.Ordinal);
        var files = new List<(string, string)>();
        foreach (var (file, argv) in Answers)
        {
            var result = await home.RunAsync(argv);
            result.Exit.Should().Be((int)ExitCode.Ok, result.Stderr);
            files.Add((file, Normalise(result.Stdout, home.SandboxRoot, matched)));
        }

        files.AddRange(await ReadContractAsync(matched));
        return (files, matched);
    }

    /// <summary>A Claude Code folder in the sandbox's home for <c>agents-list.json</c> (E7.S1): two sessions written at fixed
    /// instants (their dates are in the answer) and a memory file that is never entered.</summary>
    private static void PlantAgent(ScenarioHome home)
    {
        var projects = Path.Combine(home.Paths.Home, ".claude", "projects", "p");
        Directory.CreateDirectory(Path.Combine(projects, "memory"));
        foreach (var (name, bytes, day) in new[] { ("s1.jsonl", 100, 1), ("s2.jsonl", 300, 2) })
        {
            var file = Path.Combine(projects, name);
            File.WriteAllText(file, new string('x', bytes));
            File.SetLastWriteTimeUtc(file, new DateTime(2000, 1, day, 0, 0, 0, DateTimeKind.Utc));
        }

        File.WriteAllText(Path.Combine(projects, "memory", "notes.md"), new string('m', 5000));
    }

    /// <summary>
    /// <c>status --json</c> in every running state a scenario stages against the real
    /// process table (each over an otherwise EMPTY sandbox — the running block is what differs; the main <c>status.json</c>
    /// is the <c>none</c> state over the captured tree), <c>act A4 --preview --json</c> over the 387 synthetic volumes,
    /// <c>runs show</c> of a confirmed act (done), of the dead run it swept (interrupted) and of a stranger (unknown), and
    /// <c>runs</c> / <c>logs</c> over a local day that crosses UTC midnight.
    /// </summary>
    private static async Task<IReadOnlyList<(string File, string Text)>> ReadContractAsync(ISet<string> matched)
    {
        var files = new List<(string, string)>();
        foreach (var state in ReadContractScenes.StagedRunningStates)
        {
            using var staged = new ScenarioHome($"golden-running-{state}");
            ReadContractScenes.Stage(staged, state);
            files.Add(Answered($"status-running-{state}.json", staged, await staged.RunAsync("status", "--json"), matched));
        }

        var (morning, _) = ReadContractScenes.A4Morning("golden-a4");
        using (morning)
        {
            files.Add(Answered("act-a4-preview.json", morning, await morning.RunAsync("act", "A4", "--preview", "--json"), matched));
        }

        // E10.S1b: A13's line when a session is due — produced by the daemon's own ArchiveAction (A13PreviewGolden says why not the CLI).
        files.Add((A13PreviewGolden.File, await A13PreviewGolden.TextAsync()));

        // S7b.2b: A21's line with two client-gone relays selected — produced by the daemon's own InteropRelayStop (A21PreviewGolden says why not the CLI).
        files.Add((A21PreviewGolden.File, await A21PreviewGolden.TextAsync(matched)));
        // A26's line with images and A27's with files of two volumes to choose from — the daemon's own VolumeFileCleanup (A27PreviewGolden says why not the CLI).
        files.Add((A26PreviewGolden.File, await A26PreviewGolden.TextAsync(matched)));
        files.Add((A27PreviewGolden.File, await A27PreviewGolden.TextAsync(matched)));
        // E10.S2b: A20's line when the panel showed one verified entry removed at its source — the daemon's own RestoreAction
        // (A20PreviewGolden says why not the CLI): the shown list the extension pipes back, and the items its modal names.
        files.Add((A20PreviewGolden.File, await A20PreviewGolden.TextAsync()));

        // E6.S1: the answer a detach hands the panel — the run id it follows and the unit systemd runs it in.
        using (var detach = new ScenarioHome("golden-detach") { ClaimsRoot = true })
        {
            detach.Answer(new FakeAnswer(SystemdCommands.Systemctl, ["start", "--no-block"], 0, string.Empty, string.Empty) { Prefix = true });
            Directory.CreateDirectory(((LinuxHostPaths)detach.Paths).DistroPath("/run/systemd/system"));
            files.Add(Answered("act-detach-accepted.json", detach, await detach.RunAsync("act", "A10", "--confirm", "--manual", "--detach", "--json"), matched));
        }

        using var journal = ReadContractScenes.Journal("golden-runs-show");
        ReadContractScenes.Running(journal, ReadContractScenes.Dead());
        var act = await journal.RunAsync("act", "A10", "--confirm", "--json");
        act.Exit.Should().Be((int)ExitCode.Ok, act.Stderr);
        var runId = JsonNode.Parse(act.Stdout)!["runId"]!.GetValue<string>();
        files.Add(Answered("runs-show-done.json", journal, await journal.RunAsync("runs", "show", runId, "--json"), matched));
        files.Add(Answered("runs-show-interrupted.json", journal, await journal.RunAsync("runs", "show", ReadContractScenes.Dead().RunId.Text, "--json"), matched));
        files.Add(Answered("runs-show-unknown.json", journal, await journal.RunAsync("runs", "show", ReadContractScenes.StrangerRunId, "--json"), matched));

        // E9.S0: where the archive may live — a Windows drive path placed at its drvfs mount (the owner's network drive, observed).
        using (var archive = new ScenarioHome("golden-archive-check-base"))
        {
            var paths = (LinuxHostPaths)archive.Paths;
            var mountInfo = paths.DistroPath("/proc/self/mountinfo");
            Directory.CreateDirectory(Path.GetDirectoryName(mountInfo)!);
            File.WriteAllText(mountInfo, "523 504 8:96 / / rw,relatime - ext4 /dev/sdg rw\n479 523 0:154 / /mnt/v rw,relatime - 9p V: rw,aname=drvfs;path=V:;uid=1000;gid=1000;metadata;symlinkroot=/mnt/\n");
            Directory.CreateDirectory(paths.DistroPath("/mnt/v/ai-archive"));
            files.Add(Answered("archive-check-base.json", archive, await archive.RunAsync("archive", "check-base", @"V:\ai-archive", "--json"), matched));

            // E9.S0 review round: a REFUSED folder is an answer too — inside an agent's folder, with its rule and the filesystem it lies on.
            Directory.CreateDirectory(paths.DistroPath("/home/me/.claude/archive"));
            files.Add(Answered("archive-check-base-refused.json", archive, await archive.RunAsync("archive", "check-base", "/home/me/.claude/archive", "--json"), matched));

            // E9.S1: what the archive would move — one Claude Code session with a companion, due, at a mid-month noon so no time
            // zone moves its month.
            foreach (var file in new[] { "/home/me/.claude/projects/p/s1.jsonl", "/home/me/.claude/projects/p/s1/subagents/a.jsonl" })
            {
                var path = paths.DistroPath(file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, new string('x', 100));
                File.SetLastWriteTimeUtc(path, new DateTime(2000, 1, 15, 12, 0, 0, DateTimeKind.Utc));
            }

            files.Add(Answered("archive-preview.json", archive, await archive.RunAsync("archive", "preview", "--json"), matched));

            // E9.S2b: one run over that session (its answer is the LAST line — the lines before it are progress), then the status.
            (await archive.RunAsync("config", "set", "archive.baseFolder", "/mnt/v/ai-archive")).Exit.Should().Be((int)ExitCode.Ok);

            // E10.S2c: the answers A13's children get in the run goldens below — the real CLI's, with the base set.
            var childPreview = ArchiveRunGoldens.Answer(await archive.RunAsync("archive", "preview", "--json"), archive.SandboxRoot);
            var childReach = ArchiveRunGoldens.Answer(await archive.RunAsync("archive", "reach", "--json"), archive.SandboxRoot);
            var run = await archive.RunAsync("archive", "run", "--agent", "claude-code", "--json");
            files.Add(Answered("archive-run.json", archive, run with { Stdout = run.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1] }, matched));
            files.Add(Answered("archive-status.json", archive, await archive.RunAsync("archive", "status", "--json"), matched));

            // The extension's Settings page: every setting with its value, one of them the user's.
            files.Add(Answered("config-get.json", archive, await archive.RunAsync("config", "get", "--json"), matched));

            // E9.S3: the list of that side's index.
            files.Add(Answered("archive-list.json", archive, await archive.RunAsync("archive", "list", "--json"), matched));

            // E9.S3 own review round C-8a: a restore answering one session restored and one already there — a second session
            // archived, both removed by later runs, the first put back by its path, then both asked for by id.
            var second = paths.DistroPath("/home/me/.claude/projects/p/s2.jsonl");
            File.WriteAllText(second, new string('y', 50));
            File.SetLastWriteTimeUtc(second, new DateTime(2000, 1, 15, 12, 0, 0, DateTimeKind.Utc));
            foreach (var _ in new[] { 1, 2 })
            {
                ArchiveRunFlows.ADayLater(archive);
                (await archive.RunAsync("archive", "run", "--agent", "claude-code", "--json")).Exit.Should().Be((int)ExitCode.Ok);
            }

            File.Exists(second).Should().BeFalse("the second session was removed before the restore");
            // E10.S2c: A20's children in the run golden below — what the list offers now (both sessions), and the restore of exactly the
            // one entry it then restores (the own review's #2: the answer A20 gets is the answer to what it asked).
            var restorable = await archive.RunAsync("archive", "list", "--restorable", "--json");
            var pathRestore = await archive.RunAsync("archive", "restore", "--agent", "claude-code", "--session", "projects/p/s1.jsonl", "--json");
            pathRestore.Exit.Should().Be((int)ExitCode.Ok, pathRestore.Stderr);
            var ids = JsonNode.Parse((await archive.RunAsync("archive", "list", "--json")).Stdout)!["entries"]!.AsArray().Select(e => (string)e!["entryId"]!);
            var restore = await archive.RunAsync("archive", "restore", "--entry", string.Join(',', ids), "--json");
            files.Add(Answered("archive-restore.json", archive, restore with { Stdout = restore.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1] }, matched));

            // E10.S2c: an A13 run and an A20 run, run by the daemon's ENGINE over those answers and read back by `runs show`.
            var restored = JsonNode.Parse(restorable.Stdout)!["entries"]!.AsArray().Where(e => (string)e!["key"]! == "projects/p/s1.jsonl").Select(e => (string)e!["entryId"]!).ToList();
            var answers = new ArchiveRunGoldens.ChildAnswers(childPreview, childReach, ArchiveRunGoldens.Answer(run, archive.SandboxRoot),
                ArchiveRunGoldens.Answer(restorable, archive.SandboxRoot), ArchiveRunGoldens.Answer(pathRestore, archive.SandboxRoot), restored);
            var (archiveShow, restoreShow, runs) = await ArchiveRunGoldens.RunAsync(answers);
            using (runs)
            {
                files.Add(Answered(ArchiveRunGoldens.ArchiveFile, runs, archiveShow, matched));
                files.Add(Answered(ArchiveRunGoldens.RestoreFile, runs, restoreShow, matched));
            }
        }

        using var day = new ScenarioHome("golden-local-day");
        ReadContractScenes.LocalDayHistory(day);
        files.Add(Answered("runs-local-day.json", day, await day.RunAsync(["runs", .. ReadContractScenes.LocalDay, "--json"]), matched));
        files.Add(Answered("logs-local-day.json", day, await day.RunAsync(["logs", .. ReadContractScenes.LocalDay, "--detail", "--json"]), matched));

        using var temp = new ScenarioHome("golden-temp-cleanup");
        files.Add(Answered("runs-show-temp.json", temp, await temp.RunAsync("runs", "show", ReadContractScenes.TempCleanup(temp), "--json"), matched));
        return files;
    }

    private static (string File, string Text) Answered(string file, ScenarioHome home, ChildResult result, ISet<string> matched)
    {
        result.Exit.Should().Be((int)ExitCode.Ok, $"{file}: {result.Stderr}");
        return (file, Normalise(result.Stdout, home.SandboxRoot, matched));
    }

    /// <summary>Every rule's name as <see cref="Normalise"/> records a match of it.</summary>
    public static IReadOnlyList<string> AllRuleNames =>
        [.. Rules.Select(r => r.Pattern), .. ObjectRules.Select(r => r.Name), .. TextRules.Select(r => r.Name)];

    /// <summary>The answer with the rules applied and every sandbox path rewritten under <see cref="FixedRoot"/>, indented
    /// with LF line ends and a final newline; <paramref name="matched"/> collects the name of every rule that applied.</summary>
    public static string Normalise(string json, string sandboxRoot, ISet<string> matched)
    {
        var root = JsonNode.Parse(json) ?? throw new InvalidOperationException("the answer is JSON null");
        var normalised = Walk(root, string.Empty, new Context(sandboxRoot, matched));
        var text = normalised.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return text.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
    }

    private sealed record Context(string SandboxRoot, ISet<string> Matched);

    private static JsonNode Walk(JsonNode node, string path, Context context) => node switch
    {
        JsonObject o => Object(o, path, context),
        JsonArray a => new JsonArray([.. a.Select(item => item is null ? null : Walk(item, path + "[*]", context))]),
        JsonValue v => Value(v, context),
        _ => node.DeepClone(),
    };

    private static JsonObject Object(JsonObject source, string path, Context context)
    {
        var result = new JsonObject();
        foreach (var (name, child) in source)
        {
            var childPath = path.Length == 0 ? name : $"{path}.{name}";
            result[name] = child is null ? null : Member(child, childPath, context);
        }

        return ObjectRules.Aggregate(result, (o, rule) => Keyed(o, rule, context.Matched));
    }

    private static JsonNode Member(JsonNode child, string path, Context context)
    {
        var rule = Rules.FirstOrDefault(r => r.Matches(path));
        if (rule is null)
        {
            return Walk(child, path, context);
        }

        context.Matched.Add(rule.Pattern);
        var replaced = rule.Replace(child);
        return ReferenceEquals(replaced, child) ? Walk(child, path, context) : replaced;
    }

    private static bool IsKeyed(JsonObject candidate, GoldenObjectRule rule) =>
        candidate[rule.KeyMember] is JsonValue key && key.TryGetValue<string>(out var value) && value == rule.KeyValue;

    private static JsonObject Keyed(JsonObject candidate, GoldenObjectRule rule, ISet<string> matched)
    {
        if (!IsKeyed(candidate, rule))
        {
            return candidate;
        }

        matched.Add(rule.Name);
        foreach (var (member, replace) in rule.Members.Where(m => candidate[m.Key] is JsonValue))
        {
            candidate[member] = replace(candidate[member]!.GetValue<string>());
        }

        return candidate;
    }

    private static JsonNode Value(JsonValue value, Context context)
    {
        if (!value.TryGetValue<string>(out var text))
        {
            return value.DeepClone();
        }

        var rewritten = TextRules.Aggregate(text, (current, rule) => Rewrite(current, rule, context.Matched));
        return Identity.Apply(rewritten.Replace(context.SandboxRoot, FixedRoot, StringComparison.Ordinal));
    }

    private static string Rewrite(string text, GoldenTextRule rule, ISet<string> matched)
    {
        if (!rule.Fragment.IsMatch(text))
        {
            return text;
        }

        matched.Add(rule.Name);
        return rule.Fragment.Replace(text, rule.Replacement);
    }

    /// <summary>The first line where two texts differ, for a failure message a person can act on.</summary>
    public static string FirstDifference(string expected, string actual)
    {
        var e = expected.Split('\n');
        var a = actual.Split('\n');
        var line = Enumerable.Range(0, Math.Max(e.Length, a.Length)).FirstOrDefault(i => i >= e.Length || i >= a.Length || e[i] != a[i], -1);
        return line < 0
            ? "no difference"
            : $"line {line + 1}: checked in '{(line < e.Length ? e[line] : "<end>")}', the CLI answers '{(line < a.Length ? a[line] : "<end>")}'";
    }

    [GeneratedRegex(@"\b\d{8}T\d{6}Z-\d+\b")]
    private static partial Regex RunIdInText();

    [GeneratedRegex(@"\bpid \d+\b")]
    private static partial Regex PidInText();

    [GeneratedRegex(@"heartbeat is \d+ s old")]
    private static partial Regex HeartbeatAgeInText();

    [GeneratedRegex(@"\bruns/\d{4}-\d{2}-\d{2}/")]
    private static partial Regex DetailDayInText();

    [GeneratedRegex(@"^\d+(\.\d+)? days")]
    private static partial Regex LeadingDays();

    [GeneratedRegex(@"^[+-]\d+(\.\d+)? s")]
    private static partial Regex LeadingOffset();
}
