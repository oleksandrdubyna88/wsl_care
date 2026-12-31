using FluentAssertions;

using WslCare.Core.Agents;
using WslCare.Core.Archive;

namespace WslCare.Core.Tests.Archive;

/// <summary>
/// Plan §15r D6, E9.S3 — the restore over the real disk: an archived and removed session created back under its original names with
/// the archived bytes and the restore time; refused whole when a line is unverified (without <c>--accept-unverified</c>), a copy is
/// damaged, a file of that name holds other bytes, a file lies outside the unit or names what never moves, or the entry is on its
/// way; the copies stay; a restored session archived again is an EVENT only, and the next run removes it against the same copies.
/// </summary>
public sealed partial class ArchiveProtocolTests
{
    private static AgentEntry Claude => AgentCatalogue.Agents.Single(a => a.Id == Agent);

    private ArchiveTarget Target => new(Claude, On(Layout), string.Empty);

    /// <summary>A session copied in one run and removed in the next, as the protocol leaves it.</summary>
    private IndexEntry Removed(string id)
    {
        var entry = Copied(Run("r1"), Session(id));
        var (later, outcome) = RemoveLater(entry);
        outcome.Should().BeOfType<RemoveOutcome.Removed>();
        return Index(later).Single(e => e.EntryId == entry.EntryId);
    }

    private RestoreReport Restore(IndexEntry entry, bool accept = false, string runId = "r5") =>
        ArchiveRestore.Restore(Run(runId), [new ArchiveRestore.Candidate(Target, entry)], accept);

    [Fact]
    [Critical]
    public void A_removed_session_is_restored_byte_identical_with_the_restore_time_and_its_copies_stay()
    {
        var indexed = Removed("s60");
        _clock.Advance(TimeSpan.FromDays(3));

        var report = Restore(indexed);

        report.Restored.Should().Be(1, report.Sessions.Single().Note);
        File.ReadAllText(Source("projects/p/s60.jsonl")).Should().Be("the transcript");
        File.ReadAllText(Source("projects/p/s60/subagents/a.jsonl")).Should().Be("a subagent");
        File.GetLastWriteTimeUtc(Source("projects/p/s60.jsonl")).Should().Be(_clock.GetUtcNow().UtcDateTime, "the restore time, so Claude's own sweep does not delete it at once (D6, Q3)");
        File.ReadAllText(Archived("projects/p/s60.jsonl")).Should().Be("the transcript", "the archived copy stays");
        Index(Run("r6")).Single(e => e.EntryId == indexed.EntryId).Status.Should().Be(ArchiveIndex.Events.Restored);
        State.Restored().Should().ContainSingle().Which.EntryId.Should().Be(indexed.EntryId);
    }

    /// <summary>D4/D6: an entry with a line this side did not sign is restored only with <c>--accept-unverified</c>.</summary>
    [Fact]
    [Critical]
    public void An_unverified_entry_is_restored_only_when_accepted()
    {
        var indexed = Removed("s61") with { Verified = false };

        Restore(indexed).Sessions.Single().Should().Match<RestoredSession>(s => s.Outcome == RestoreOutcomes.Refused && s.Note.Contains("--accept-unverified"));
        File.Exists(Source("projects/p/s61.jsonl")).Should().BeFalse();

        Restore(indexed, accept: true).Restored.Should().Be(1);
        File.ReadAllText(Source("projects/p/s61.jsonl")).Should().Be("the transcript");
    }

    /// <summary>Never overwrite: a live file of that name with other bytes refuses the WHOLE session — not one file of it is created.</summary>
    [Fact]
    [Critical]
    public void A_live_file_of_that_name_with_other_bytes_refuses_the_whole_session()
    {
        var indexed = Removed("s62");
        Write($"{Layout}/projects/p/s62.jsonl", "a new session at that name");

        var report = Restore(indexed);

        report.Sessions.Single().Should().Match<RestoredSession>(s => s.Outcome == RestoreOutcomes.Refused && s.Note.Contains("other bytes"));
        File.ReadAllText(Source("projects/p/s62.jsonl")).Should().Be("a new session at that name");
        File.Exists(Source("projects/p/s62/subagents/a.jsonl")).Should().BeFalse("nothing of the session is restored");
    }

    /// <summary>D6: the archived copy is hashed first — a damaged copy is never restored, and nothing of its session is.</summary>
    [Fact]
    [Critical]
    public void A_damaged_copy_is_never_restored_nor_anything_of_its_session()
    {
        var indexed = Removed("s63");
        File.WriteAllText(Archived("projects/p/s63/subagents/a.jsonl"), "rotten");

        Restore(indexed).Sessions.Single().Should().Match<RestoredSession>(s => s.Outcome == RestoreOutcomes.Refused && s.Note.Contains("damaged"));
        File.Exists(Source("projects/p/s63.jsonl")).Should().BeFalse();
    }

    /// <summary>Review M4: an index line naming a file outside the agent's layout — beside the unit, or under what never moves — is
    /// never restored, nor anything of its entry.</summary>
    [Theory]
    [Critical]
    [InlineData("settings.json")]
    [InlineData("projects/p/other.jsonl")]
    [InlineData("projects/p/s64/memory/MEMORY.md")]
    public void An_index_line_pointing_outside_the_agents_layout_is_never_restored(string stray)
    {
        var indexed = Removed("s64");
        var forged = indexed with { Files = [.. indexed.Files, indexed.Files[0] with { Original = stray }] };

        Restore(forged).Sessions.Single().Outcome.Should().Be(RestoreOutcomes.Refused);
        File.Exists(Source("projects/p/s64.jsonl")).Should().BeFalse();
        File.Exists(Source(stray)).Should().BeFalse();
    }
}
