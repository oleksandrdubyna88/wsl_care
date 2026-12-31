using FluentAssertions;

using static WslCare.Scenarios.WorkflowShape;

namespace WslCare.Scenarios;

/// <summary>
/// The release pipeline's STRUCTURE (plan §9, §15 #12, §15e #0/#2/#5; E4.S2), read from the workflow files with
/// <see cref="WorkflowYaml"/> and held on every OS: who may sign, who may write, what the publish job waits for, which
/// RIDs ship on which runners, and that the released binary is smoked by the same script as every pull request. A
/// release runs rarely and expensively, so a mistake here would otherwise be found on a release day (testing rule, "a
/// check that only runs during a release has never run").
/// </summary>
public sealed partial class ReleaseWorkflowTests
{
    private const string Release = "release.yml";
    private const string ExtensionRelease = "release-extension.yml";

    private static YamlMap Load(string name) => WorkflowYaml.Load(ReleaseFiles.Workflow(name));

    private static YamlMap Job(string workflow, string id) => Jobs(Load(workflow))[id].Map;

    /// <summary>Every job of every workflow, as (file, id, job).</summary>
    private static IEnumerable<(string File, string Id, YamlMap Job)> AllJobs() =>
        ReleaseFiles.AllWorkflows.SelectMany(path => Jobs(WorkflowYaml.Load(path)).Entries.Select(e => (Path.GetFileName(path), e.Key, e.Value.Map)));

    [Fact]
    [Additional]
    public void Only_the_signing_and_publishing_jobs_get_an_identity_token_and_they_write_nothing_to_the_repository()
    {
        var signers = AllJobs().Where(j => SignsWith(Permissions(j.Job))).Select(j => $"{j.File}/{j.Id}").ToList();
        var workflowLevel = ReleaseFiles.AllWorkflows.Where(p => SignsWith(Permissions(WorkflowYaml.Load(p)))).ToList();

        signers.Should().BeEquivalentTo([$"{Release}/attest", $"{ExtensionRelease}/attest", $"{ExtensionRelease}/publish-marketplace"],
            "the first two sign what is released; the third exchanges its token for the Marketplace credential");
        Permissions(Job(ExtensionRelease, "publish-marketplace")).Keys.Should().BeEquivalentTo(["contents", "id-token"], "it publishes and cannot attest");
        workflowLevel.Should().BeEmpty("no workflow grants a signing scope to all its jobs");
        Permissions(Job(Release, "attest")).Should().Equal(new Dictionary<string, string>
        {
            ["contents"] = "read",
            ["id-token"] = "write",
            ["attestations"] = "write",
        });
    }

    /// <summary>A bad package's code runs in the job that restores it. install.sh and the daemon's own update install as root what is signed, so
    /// that job must not be the one that signs (#222).</summary>
    [Fact]
    [Critical]
    public void The_job_that_signs_the_daemon_builds_nothing_signs_every_archive_and_is_waited_for()
    {
        var attest = Job(Release, "attest");
        var steps = Steps(attest);

        attest["runs-on"].Text.Should().Be("ubuntu-24.04", "the installer refuses what a self-hosted runner signed");
        attest["needs"].Items.Select(i => i.Text).Should().Equal("guard", "build");
        steps[0]["with"].Map["sparse-checkout"].Text.Should().Be(".github/scripts", "nothing else of the tree is there to be run");

        steps.Select(Run).Where(r => r.Length > 0).Should().Equal(["bash .github/scripts/verify-release-assets.sh \"$VERSION\" from-build"], "it checks the archives and runs nothing else");
        steps.Select(s => s.Find("uses")?.Text ?? string.Empty).Where(u => u.Length > 0).Select(u => u.Split('@')[0]).Distinct()
            .Should().Equal("actions/checkout", "actions/download-artifact", "actions/attest-build-provenance");
        steps.Select(s => s.Find("with")?.Map.Find("subject-path")?.Text).OfType<string>()
            .Should().Equal(ReleaseFiles.DaemonRids.Select(rid => $"from-build/wsl-care-${{{{ env.VERSION }}}}-{rid}{(rid.StartsWith("win", StringComparison.Ordinal) ? ".zip" : ".tar.gz")}"));
        Job(Release, "publish")["needs"].Items.Select(i => i.Text).Should().Contain("attest");
    }

    /// <summary>The tag prefix release.yml triggers on (<c>daemon-v</c>), read from the file.</summary>
    internal static string TagPrefix() => Load(Release)["on"].Map["push"].Map["tags"].Items.Single().Text.TrimEnd('*');

    private static bool SignsWith(IReadOnlyDictionary<string, string> permissions) =>
        permissions.Any(p => p.Key is "id-token" or "attestations" or "*" && p.Value.Contains("write", StringComparison.Ordinal));
}
