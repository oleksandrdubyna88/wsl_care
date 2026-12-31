using FluentAssertions;

using WslCare.Core.Archive;

namespace WslCare.Core.Tests.Archive;

/// <summary>Plan §15r E9.S3 — <c>archive restore</c> and <c>archive list</c> end to end over the sandboxed layout: a session archived and
/// removed is listed, restored by its month, its session path or its entry id under the side's lock and lease, listed as restored;
/// the list reads only the months asked, skips a torn line, marks an unverified entry and names an index it cannot read.</summary>
public sealed partial class ArchiveRunTests
{
    private string Month1 => "2026-08";

    /// <summary>A session copied by one run and removed by a run a day later; its source path.</summary>
    private string ArchivedAndRemoved(string id)
    {
        var source = Session(id);
        ArchiveRun.Run(Input(Config())).Agents.Single().Copied.Should().Be(1);
        _clock.Advance(TimeSpan.FromHours(25));
        ArchiveRun.Run(Input(Config(), runId: "r2")).Agents.Single().Removed.Should().Be(1);
        File.Exists(source).Should().BeFalse();
        return source;
    }

    private ArchiveListReport List(string month = "", string runId = "") =>
        ArchiveList.List(Input(Config()), new ArchiveListRequest("claude-code", month, runId));

    [Theory]
    [Additional]
    [InlineData("month")]
    [InlineData("session")]
    [InlineData("entry")]
    public void A_removed_session_is_restored_by_its_month_its_path_or_its_entry_id(string by)
    {
        var source = ArchivedAndRemoved("s1");
        var entryId = List().Entries.Single().EntryId;
        var asked = by switch
        {
            "month" => new RestoreRequest([], "claude-code", Month1, string.Empty, false),
            "session" => new RestoreRequest([], "claude-code", string.Empty, "projects/p/s1.jsonl", false),
            _ => new RestoreRequest([entryId], string.Empty, string.Empty, string.Empty, false),
        };

        var report = ArchiveRun.Run(Input(Config(), runId: "r3") with { Restore = asked });

        report.Outcome.Should().Be(RunOutcomes.Done, report.Stop);
        report.Restore.Restored.Should().Be(1, string.Join("; ", report.Restore.Sessions.Select(s => s.Note)));
        File.ReadAllText(source).Should().Be("the transcript");
        List().Entries.Single().Status.Should().Be(ArchiveIndex.Events.Restored);
        File.Exists(On($"{Base}/.wsl-care/sides/{SideName.OfThisProcess(Core.Hosting.HostSide.Wsl)}.lease")).Should().BeFalse("the lease goes with the restore");
    }
}
