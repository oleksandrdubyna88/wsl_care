using System.Text.RegularExpressions;

using FluentAssertions;

using static WslCare.Scenarios.WorkflowShape;

namespace WslCare.Scenarios;

/// <summary>
/// The EXTENSION release pipeline's structure (plan §15g M4/M5 and §15h #0; E5.S3), read from
/// <c>release-extension.yml</c> with <see cref="WorkflowYaml"/>: a tag-only trigger, exactly what each job may do, the
/// Marketplace secret's Environment on one job alone, the order draft upload → Marketplace → public (so a Marketplace
/// success never leaves the rollback source missing), the idempotent Marketplace skip, a guard that includes the minimum
/// daemon and POST_DEPLOY's stamp, and one package that is checked, attested and published. Released rarely and
/// expensively, so a mistake here would otherwise surface on a release day. The every-workflow rules — SHA-pinned
/// actions, no expression pasted into a <c>run:</c>, a ceiling per job, no token left in a checkout — are
/// <see cref="ReleaseWorkflowTests"/>' and cover this file too.
/// </summary>
public sealed partial class ReleaseExtensionWorkflowTests
{
    private const string Workflow = "release-extension.yml";

    private static YamlMap Load() => WorkflowYaml.Load(ReleaseFiles.Workflow(Workflow));

    private static YamlMap Job(string id) => Jobs(Load())[id].Map;

    /// <summary>The tag prefix this file triggers on (<c>extension-v</c>), read from it.</summary>
    internal static string TagPrefix() => Load()["on"].Map["push"].Map["tags"].Items.Single().Text.TrimEnd('*');

    [Fact]
    [Additional]
    public void The_marketplace_secret_lives_in_one_Environment_on_one_job_and_nowhere_else()
    {
        foreach (var (id, job) in Jobs(Load()).Entries.Select(e => (e.Key, e.Value.Map)))
        {
            if (id == "publish-marketplace")
            {
                job["environment"].Text.Should().Be("marketplace", "the protected Environment: a required reviewer, extension-v* tags only");
            }
            else
            {
                job.Has("environment").Should().BeFalse($"{id} must not reach the marketplace Environment");
            }
        }

        var holders = ReleaseFiles.AllWorkflows.SelectMany(path => Jobs(WorkflowYaml.Load(path)).Entries
                .Where(e => JobText(path, e.Key).Contains("VSCE_PAT", StringComparison.Ordinal))
                .Select(e => $"{Path.GetFileName(path)}/{e.Key}"))
            .ToList();
        holders.Should().Equal([$"{Workflow}/publish-marketplace"], "only the Marketplace job names the secret — never a daemon job, never a pull request");
        Steps(Job("publish-marketplace")).Single(s => s.Find("env") is YamlMap env && env.Has("VSCE_PAT"))["env"].Map["VSCE_PAT"].Text
            .Should().Be("${{ secrets.VSCE_PAT }}", "reaches the step through env:, never pasted into the shell");
    }

    /// <summary>The source text of one job — from its key line to the next job's, so a secret named in any form is seen.</summary>
    private static string JobText(string path, string id)
    {
        var lines = File.ReadAllLines(path);
        var start = Array.FindIndex(lines, l => l == $"  {id}:");
        var end = start < 0 ? -1 : Array.FindIndex(lines, start + 1, l => JobKeyLine().IsMatch(l));
        return start < 0 ? string.Empty : string.Join('\n', lines[start..(end < 0 ? lines.Length : end)]);
    }

    [GeneratedRegex("""^  [a-z][a-z0-9-]*:\s*$""")]
    private static partial Regex JobKeyLine();
}
