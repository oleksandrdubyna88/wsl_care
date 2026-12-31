using FluentAssertions;

using WslCare.Core.Archive;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Archive;

/// <summary>
/// Plan §15r *E9.S2b own review round* — the correctness review of 34891b5, each finding red first.
/// </summary>
public sealed partial class ArchiveProtocolTests
{

    /// <summary>Security M-1, the place itself: the agent folder became a link (to a folder in no repository) — phase 2 never acts
    /// where the selection would refuse to walk: it does not even start the quarantine.</summary>
    [Fact]
    [Additional]
    public void A_session_whose_agent_folder_became_a_link_is_never_touched()
    {
        var entry = Copied(Run("r1"), Session("s53"));
        var moved = On("/home/me/elsewhere/.claude");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(On(Layout), moved);
        Assert.SkipUnless(DirectoryLinks.TryCreate(On(Layout), moved), "this machine cannot make a directory link");
        _steps.Clear();

        var (_, outcome) = RemoveLater(entry);

        outcome.Should().BeOfType<RemoveOutcome.Kept>().Which.Why.Should().Contain("selection may walk");
        _steps.Should().NotContain(MoveSteps.QuarantineStart, "nothing is touched behind a link");
        File.ReadAllText(Path.Combine(moved, "projects/p/s53.jsonl")).Should().Be("the transcript");
    }

    /// <summary>Security M-1, the git check on the REAL path: the home itself is a link (allowed — the selection judges below the home's
    /// real path) into a folder whose parent is a working tree. The spelled path has no <c>.git</c> above it; the real one has.</summary>
    [Fact]
    [Critical]
    public void A_session_whose_home_really_lies_in_a_git_tree_is_never_removed()
    {
        var entry = Copied(Run("r1"), Session("s44"));
        var real = On("/data/me");
        Directory.CreateDirectory(Path.GetDirectoryName(real)!);
        Directory.Move(On("/home/me"), real);
        Write("/data/.git/HEAD", "ref: refs/heads/main");
        Assert.SkipUnless(DirectoryLinks.TryCreate(On("/home/me"), real), "this machine cannot make a directory link");

        var (_, outcome) = RemoveLater(entry);

        outcome.Should().BeOfType<RemoveOutcome.Superseded>().Which.Why.Should().Contain(".git");
        File.ReadAllText(Path.Combine(real, ".claude/projects/p/s44.jsonl")).Should().Be("the transcript");
    }

    /// <summary>Security review M-2: phase 2 asks the open-file scan again — Claude Code working in the session's project keeps the
    /// whole unit untouched (Claude keeps no transcript open, so only its working directory says it is there).</summary>
    [Fact]
    [Critical]
    public void Phase_2_never_touches_a_session_whose_project_claude_code_works_in()
    {
        var entry = Copied(Run("r1"), Session("s46"));
        _inUse = InUseView.Complete(new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "p" });

        var (later, outcome) = RemoveLater(entry);

        outcome.Should().BeOfType<RemoveOutcome.Kept>().Which.Why.Should().Contain("working in the project p");
        File.ReadAllText(Source("projects/p/s46.jsonl")).Should().Be("the transcript");
        Directory.EnumerateFiles(On(Layout), "*" + ArchiveNames.QuarantineMark + "*", SearchOption.AllDirectories).Should().BeEmpty();
        later.Book.Entries.Should().ContainSingle().Which.State.Should().Be(InflightStates.Archived);
    }
}
