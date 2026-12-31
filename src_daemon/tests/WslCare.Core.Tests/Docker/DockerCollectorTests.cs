using FluentAssertions;

using WslCare.Core.Docker;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Docker;

/// <summary>The collector over the recording runner: what it asks Docker, and what each failure leaves behind.</summary>
public sealed class DockerCollectorTests
{
    private static readonly FixedTimeProvider Clock = new(DockerFixture.CapturedAt);

    [Fact]
    [Critical]
    public void The_inspect_template_names_its_fields_and_never_the_environment_or_the_command()
    {
        DockerCommands.InspectTemplate.Should().NotContain(".Config.Env").And.NotContain(".Config.Cmd").And.NotContain(".Path").And.NotContain("Source");
        var act = () => DockerCommands.ContainerInspect([.. Enumerable.Repeat(new string('a', 64), DockerCommands.InspectBatch + 1)]);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>E21.S1: the compose project label is read INSIDE the docker CLI like every other field — the template names that one
    /// label (never the others, which carry host paths), between <c>keep</c> and <c>mounts</c>, as the live capture of 2026-10-15 ran it.</summary>
    [Fact]
    [Critical]
    public void The_inspect_template_reads_the_compose_label()
    {
        DockerCommands.InspectTemplate.Should().Contain("\"keep\":{{json (index .Config.Labels \"wsl-care.keep\")}},\"compose\":{{json (index .Config.Labels \"com.docker.compose.project\")}},\"mounts\":[");
        DockerCommands.InspectTemplate.Should().Contain(DockerLabels.ComposeProject).And.NotContain("compose.project.", "only the project name is read, never the config-file or working-directory labels");
    }

    [Fact]
    [Additional]
    public async Task More_containers_than_one_batch_are_inspected_in_batches_of_one_hundred()
    {
        var ids = Enumerable.Range(0, 150).Select(i => i.ToString("x64", System.Globalization.CultureInfo.InvariantCulture)).ToList();
        // SYNTHETIC: a system df -v of 150 bare containers, in the captured file's field names.
        var dfv = "{\"Images\":[],\"Containers\":[" + string.Join(',', ids.Select(id => $"{{\"ID\":\"{id}\",\"Names\":\"c{id[..4]}\",\"State\":\"exited\",\"CreatedAt\":\"2026-10-01 10:00:00 +0000 UTC\",\"Size\":\"0B\",\"Labels\":\"\"}}")) + "],\"Volumes\":[],\"BuildCache\":[]}";
        var runner = DockerFixture.Runner()
            .Script(DockerCommands.SystemDfVerbose.Argv, 0, dfv)
            .Script(DockerCommands.ContainerInspect(ids[..100]).Argv, 0, string.Concat(ids[..100].Select(Inspected)))
            .Script(DockerCommands.ContainerInspect(ids[100..]).Argv, 0, string.Concat(ids[100..].Select(Inspected)));

        var snapshot = await new DockerCollector(new DockerCli(runner), Clock).CollectAsync(CancellationToken.None);

        runner.Requests.Count(r => r.Argv.Contains("inspect")).Should().Be(2);
        snapshot.Details.ValueOr([]).Should().HaveCount(150);
    }

    private static string Inspected(string id) =>
        $"{{\"id\":\"{id}\",\"name\":\"/c\",\"created\":\"2026-10-01T10:00:00Z\",\"state\":\"exited\",\"finishedAt\":\"2026-10-01T11:00:00Z\",\"image\":\"sha256:x\",\"logDriver\":\"json-file\",\"mounts\":[]}}\n";
}
