using FluentAssertions;

using WslCare.Core.Archive;

namespace WslCare.Core.Tests.Archive;

/// <summary>Plan §15r *E9.S3 own review round* — which entries a restore takes: planted lines, repeated ids, the newest of a session,
/// what was asked and not found, an index that cannot be read.</summary>
public sealed partial class ArchiveRunTests
{

    private ArchiveRunReport RestoreRun(RestoreRequest asked, string runId = "r3") => ArchiveRun.Run(Input(Config(), runId: runId) with { Restore = asked });

    /// <summary>C-2: restored, resumed, archived again as a NEW entry, removed again — a restore of the session takes its NEWEST entry.</summary>
    [Fact]
    [Additional]
    public void A_session_restore_takes_the_newest_entry_of_that_session()
    {
        var source = ArchivedAndRemoved("s1");
        RestoreRun(new RestoreRequest([], "claude-code", string.Empty, "projects/p/s1.jsonl", false)).Restore.Restored.Should().Be(1);
        File.WriteAllText(source, "the transcript, resumed");
        File.SetLastWriteTimeUtc(source, Now.AddDays(-40).UtcDateTime);
        ArchiveRun.Run(Input(Config(), runId: "r4")).Agents.Single().Copied.Should().Be(1);
        _clock.Advance(TimeSpan.FromHours(25));
        ArchiveRun.Run(Input(Config(), runId: "r5")).Agents.Single().Removed.Should().Be(1);

        var report = RestoreRun(new RestoreRequest([], "claude-code", string.Empty, "projects/p/s1.jsonl", false), "r6");

        report.Restore.Restored.Should().Be(1, string.Join("; ", report.Restore.Sessions.Select(s => s.Note)));
        File.ReadAllText(source).Should().Be("the transcript, resumed", "the newest entry, never the older snapshot");
    }
}
