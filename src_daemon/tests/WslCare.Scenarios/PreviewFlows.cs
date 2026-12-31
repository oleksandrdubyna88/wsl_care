using System.Text.Json;

using FluentAssertions;

using WslCare.Cli;
using WslCare.Core;
using WslCare.Core.Docker;
using WslCare.Core.Json;
using WslCare.Core.Preview;
using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// <c>wsl-care preview --all [--json]</c> end to end (plan §6, §15b #2/#3/#7): the BUILT CLI with a fake
/// <c>docker</c> on its PATH that replays the answers the live contract CAPTURED from this machine on 2026-10-02
/// (<see cref="DockerFixture"/>) — for exactly the argv the product sends, built by the product's own
/// <see cref="DockerCommands"/> — and each way Docker fails to answer.
/// </summary>
public sealed class PreviewFlows
{
    /// <summary>Every age limit at 0: what a button pressed "for everything unused" would take — the one-time
    /// cleanup's own choice — and the only setting whose rows do not move as the fixture ages.</summary>
    internal const string AllAges = """{ "volumes": { "anonymousOlderThanDays": 0 }, "containers": { "stoppedOlderThanDays": 0, "testcontainersOlderThanHours": 0 }, "images": { "unusedOlderThanDays": 0 }, "buildCache": { "olderThanDays": 0 } }""";

    private static ScenarioHome Captured(string purpose)
    {
        var home = new ScenarioHome(purpose);
        foreach (var (command, file) in DockerFixture.Answers)
        {
            home.Script(DockerCommands.Executable, command.Arguments, 0, $"docker/{DockerFixture.Name}/{file}");
        }

        return home;
    }

    private static PreviewReport Report(ChildResult result)
    {
        result.Exit.Should().Be((int)ExitCode.Ok, result.Stderr);
        return JsonSerializer.Deserialize(result.Stdout, WslCareJsonContext.Default.PreviewReport) ?? throw new InvalidOperationException("preview printed null");
    }

    private static PreviewRowReport Row(PreviewReport report, string id) => report.Rows.Single(r => r.Id == id);

    private static void WriteUserLayer(ScenarioHome home, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(home.Paths.UserConfigFile)!);
        File.WriteAllText(home.Paths.UserConfigFile, json);
    }

    [Fact]
    [Critical]
    public async Task Preview_over_the_captured_docker_at_limit_zero_reproduces_its_rows_and_starts_docker_read_verbs_only()
    {
        using var home = Captured("preview-captured");
        WriteUserLayer(home, AllAges);
        var totals = DockerTotal.Parse(DockerFixture.Read("system-df.out")).ValueOr([]).ToDictionary(t => t.Type);

        var report = Report(await home.RunAsync("preview", "--all", "--json"));

        report.SchemaVersion.Should().Be(SchemaVersion.Current);
        report.Docker.Available.Should().BeTrue();
        Row(report, "A4").Should().BeEquivalentTo(new { Count = 3, ReclaimableBytes = 641_400_000L, Available = true });
        Row(report, "A5").Count.Should().Be(12, "13 containers are stopped; one belongs to a compose project (E21.S1) and A5 keeps it");
        Row(report, "A5Testcontainers").Count.Should().Be(0);
        Row(report, "A6").Count.Should().Be(0);
        Row(report, "A6Unused").Count.Should().Be(10);
        Row(report, "A6Unused").ReclaimableBytes!.Value.Should().BeCloseTo(totals[DockerTotal.Images].ReclaimableBytes.ValueOr(-1), 5_000_000, "Docker's own images reclaimable");
        Row(report, "A7").ReclaimableBytes!.Value.Should().BeCloseTo(totals[DockerTotal.BuildCache].ReclaimableBytes.ValueOr(-1), 100_000, "Docker's own build-cache reclaimable");
        (Row(report, "A4").ReclaimableBytes!.Value + report.Kept.Bytes!.Value).Should().BeCloseTo(totals[DockerTotal.Volumes].ReclaimableBytes.ValueOr(-1), 50_000_000, "A4 + the kept named volumes = Docker's volumes reclaimable");
        report.Kept.Count.Should().Be(13);
        report.Totals.Types!.Single(t => t.Type == DockerTotal.Containers).TotalCount.Should().Be(29);
        report.Hygiene.UnboundedLogs.Count.Should().Be(28);
        report.VolumeSeen.Recorded.Should().BeFalse("preview only reads the state, even in the privileged (writable) case");
        File.Exists(new VolumeSeenStore(home.Paths, new Core.Files.PhysicalFileSystem(home.Paths)).File).Should().BeFalse();

        home.Calls.Should().OnlyContain(c => c.Tool == DockerCommands.Executable && DockerCommands.IsReadVerb(c.Argv), "preview runs Docker READ commands only");
        home.Calls.Select(c => c.Argv).Should().Equal(DockerFixture.Answers.Select(a => a.Command.Arguments), (a, b) => a.SequenceEqual(b));
    }
}
