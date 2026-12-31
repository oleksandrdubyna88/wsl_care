using System.Text;

using FluentAssertions;

using WslCare.Core.Archive;

namespace WslCare.Core.Tests.Archive;

/// <summary>
/// Plan §15r D2, D4 (coai G3, review M5) — the month index as UNTRUSTED input: readers merge an entry's events and keep the files of
/// its <c>archived</c> event; a repeated line is the same fact; a torn last line, a malformed or a hostile one is skipped and counted;
/// a line this side's key did not sign reads unverified, never invalid.
/// </summary>
public sealed partial class ArchiveIndexTests
{
    private static readonly byte[] Key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    private static readonly DateTimeOffset At = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Hash = new('a', 64);

    private static IndexLine Line(string @event, string entryId = "0123456789abcdef", IReadOnlyList<IndexFile>? files = null) =>
        new(ArchiveIndex.SchemaVersion, @event, entryId, "claude-code", "wsl-host-distro", "projects/p/s.jsonl", "2026/09", At, "UTC", "r1",
            files ?? [], string.Empty);

    private static IReadOnlyList<IndexFile> Files => [new("projects/p/s.jsonl", "projects/p/s.jsonl", 10, Hash, At), new("projects/p/s/subagents/a.jsonl", "projects/p/s/subagents/a~2.jsonl", 3, Hash, At)];

    private static byte[] Bytes(params byte[][] lines) => [.. lines.SelectMany(l => l)];

    [Fact]
    [Critical]
    public void A_torn_malformed_or_hostile_line_is_skipped_and_counted()
    {
        var good = ArchiveIndex.Line(Line(ArchiveIndex.Events.Archived, files: Files), Key);
        var outside = ArchiveIndex.Line(Line(ArchiveIndex.Events.Archived, "1123456789abcdef", [new("../../.ssh/id_rsa", "x", 1, Hash, At)]), Key);
        var rooted = ArchiveIndex.Line(Line(ArchiveIndex.Events.Archived, "2123456789abcdef", [new("/etc/shadow", "x", 1, Hash, At)]), Key);
        var badId = ArchiveIndex.Line(Line(ArchiveIndex.Events.Archived, "NOT-HEX"), Key);
        var unknownEvent = ArchiveIndex.Line(Line("deleteEverything"), Key);
        var torn = good[..(good.Length / 2)];

        var read = ArchiveIndex.Read(Bytes(good, outside, rooted, badId, unknownEvent, Encoding.UTF8.GetBytes("not json\n"), torn), Key);

        read.Records.Should().ContainSingle().Which.Line.EntryId.Should().Be("0123456789abcdef");
        read.Skipped.Should().Be(6);
    }
}
