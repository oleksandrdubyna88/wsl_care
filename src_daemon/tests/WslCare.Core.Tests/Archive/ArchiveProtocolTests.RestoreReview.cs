using FluentAssertions;

using WslCare.Core.Archive;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Archive;

/// <summary>Plan §15r *E9.S3 own review round* — the restore against the security (S-) and correctness (C-) reviews, each red first.</summary>
public sealed partial class ArchiveProtocolTests
{
    /// <summary>S-B1 (owner rule 2026-10-07): the agent folder was stowed into a dotfiles repository after the archive run (a link on the
    /// way, a <c>.git</c> above its real path) — the restore writes nothing there.</summary>
    [Fact]
    [Additional]
    public void A_restore_into_an_agent_folder_stowed_into_a_git_tree_writes_nothing()
    {
        var indexed = Removed("s70");
        var stowed = On("/home/me/dotfiles/claude/.claude");
        Directory.CreateDirectory(Path.GetDirectoryName(stowed)!);
        Directory.Move(On(Layout), stowed);
        Write("/home/me/dotfiles/.git/HEAD", "ref: refs/heads/main");
        Assert.SkipUnless(DirectoryLinks.TryCreate(On(Layout), stowed), "this machine cannot make a directory link");

        var report = Restore(indexed);

        report.Sessions.Single().Outcome.Should().Be(RestoreOutcomes.Refused);
        File.Exists(Path.Combine(stowed, "projects/p/s70.jsonl")).Should().BeFalse("nothing is created inside a working tree");
    }

    /// <summary>S-B1, scenario 2: an unverified entry restored WITH --accept-unverified whose file names a <c>.git</c> segment would
    /// create a repository (a <c>.git/config</c> can run code on the next git command) — refused before any write.</summary>
    [Fact]
    [Additional]
    public void An_accepted_unverified_entry_naming_a_git_folder_is_never_restored()
    {
        var indexed = Removed("s71");
        var companion = indexed.Files.Single(f => f.Original != indexed.Key);
        var forged = indexed with { Verified = false, Files = [indexed.Files.Single(f => f.Original == indexed.Key), companion with { Original = "projects/p/s71/.git/config" }] };

        var report = Restore(forged, accept: true);

        report.Sessions.Single().Outcome.Should().Be(RestoreOutcomes.Refused);
        Directory.Exists(Source("projects/p/s71/.git")).Should().BeFalse();
        File.Exists(Source("projects/p/s71.jsonl")).Should().BeFalse("nothing of it is restored");
    }
}
