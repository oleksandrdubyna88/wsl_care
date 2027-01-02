using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Files;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Actions;

/// <summary>
/// Review M8 and B2 (plan §15q R2.1, R2.2): every user-scoped action DECLARES the home folders it cleans — by delete or by a
/// command the deletion policy cannot see into — and an action whose folder overlaps an AI agent's folder (a catalogue one, or
/// a manual one, accepted or not) refuses; a manual agent's folder is protected by the run's deletion policy.
/// </summary>
public sealed partial class ActionHomeRootsTests : IDisposable
{
    /// <summary>User-scoped actions that clean no home folder, each with why.</summary>
    private static readonly IReadOnlyDictionary<string, string> NoHomeFolder = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["A3"] = "it shuts down build servers by their own command; no folder is cleaned",
        ["A18"] = "it ends orphaned AI-agent processes by pid and start; no folder is cleaned",
        ["A19"] = "it stops idle MCP servers by pid and start; no folder is cleaned",
        ["A21"] = "it stops client-gone interop relays by pid and start; no folder is cleaned",
        ["A13"] = "its child — the target user's own process — moves sessions out of the agents' folders under the archive's own rules (the selection, the seam, the archive permits of the deletion policy); root cleans no folder",
        ["A20"] = "its child — the target user's own process — puts archived sessions back, never replacing a file; root cleans no folder",
        ["A24"] = "its child — the target user's own process — removes bin and obj of .NET projects under ~/git, where no agent folder is accepted; the deletion policy opens nothing else there",
    };

    private readonly LinuxSandbox _sandbox = new("home-roots");

    public void Dispose() => _sandbox.Dispose();

    [Fact]
    [Additional]
    public void Every_user_scoped_action_declares_the_home_folders_it_cleans()
    {
        var undeclared = ActionRegistry.Product.Actions
            .Where(a => a.Scope == CommandScope.User && a.HomeRoots.Count == 0 && !NoHomeFolder.ContainsKey(a.Id.Text))
            .Select(a => a.Id.Text);

        undeclared.Should().BeEmpty("a user-home action that does not say what it cleans cannot be kept off an AI agent's folder (review M8)");
        NoHomeFolder.Keys.Should().OnlyContain(id => ActionRegistry.Product.Find(ActionId.Find(id)!)!.HomeRoots.Count == 0, "a declared exception that now declares folders is stale");
    }

    /// <summary>Review B2: an action whose cleanup folder overlaps an AI agent's folder — here a manual agent's, inside A12's
    /// Playwright folder — refuses with the overlap named, and never runs.</summary>
    [Fact]
    [Critical]
    public async Task An_action_whose_folder_overlaps_an_agent_folder_refuses_and_does_not_run()
    {
        _sandbox.Write("/etc/passwd", "root:x:0:0::/root:/bin/bash\nme:x:1000:1000::/home/me:/bin/bash\n");
        _sandbox.Load(0.1, 0.1, 0.1, cpus: 4);
        var journal = new List<string>();
        var a12 = new ScriptedAction("A12", journal) { Scope = CommandScope.User, HomeRoots = [HomeFolder.Of(".cache", "ms-playwright")] };
        var paths = _sandbox.Paths.WithExtraAgentRoots([_sandbox.Paths.DistroPath("/home/me/.cache/ms-playwright/agent-data")]);
        var clock = new FixedTimeProvider();
        var context = new EngineContext(paths, _sandbox.Files, new RecordingCommandRunner { Policy = CommandPolicy.Product }, clock, new LinuxProbe(_sandbox.Files, paths, clock),
            ConfigLoader.Load(paths, _sandbox.Files), new FakeProcessTable().Alive(4242, FixedTimeProvider.DefaultNow.AddMinutes(-1)), 4242, new ActionRegistry([a12]));

        var result = await new ActionEngine(context).ExecuteAsync(new ActRequest([ActionId.Find("A12")!], RunTrigger.Cli, Execute: true), CancellationToken.None);

        var outcome = result.Should().BeOfType<ActResult.Done>().Subject.Detail.Actions.Single();
        outcome.Status.Should().Be(ActionStatus.Refused);
        outcome.Reason.Should().Contain("~/.cache/ms-playwright overlaps the AI agent folder").And.Contain("agent-data");
        journal.Should().NotContain("run A12");
    }

    /// <summary>Review B2 / M1: the run's deletion policy holds a manual agent's folder — a delete under it is refused, the same
    /// delete without the extra is not.</summary>
    [Fact]
    [Critical]
    public void The_deletion_policy_built_over_the_extras_refuses_a_delete_under_a_manual_agent_folder()
    {
        var inside = _sandbox.Write("/home/me/.cache/ms-playwright/agent-data/x/file.bin", "x");
        var folder = Path.GetDirectoryName(inside)!;
        var root = _sandbox.Paths.DistroPath("/home/me/.cache/ms-playwright");
        var withExtra = new PhysicalFileSystem(_sandbox.Paths.WithExtraAgentRoots([_sandbox.Paths.DistroPath("/home/me/.cache/ms-playwright/agent-data")])) { OwnersAreThisProcess = true };

        withExtra.DeleteDirectory(folder, new DeletionScope(root, "A12")).Should().BeOfType<DeletionVerdict.Refused>();
        Directory.Exists(folder).Should().BeTrue();
        _sandbox.Files.DeleteDirectory(folder, new DeletionScope(root, "A12")).Should().NotBeOfType<DeletionVerdict.Refused>("without the extra the same delete is allowed — the refusal above is the extra's");
    }
}
