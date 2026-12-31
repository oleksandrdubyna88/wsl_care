using FluentAssertions;

using WslCare.Core.Archive;

namespace WslCare.Core.Tests.Archive;

/// <summary>Plan §15r *E9.S2b own review round* — the month index's reader against lines no writer of ours produces.</summary>
public sealed partial class ArchiveIndexTests
{

    /// <summary>Correctness review M5 (A): a line this side did not sign — planted, or edited — with the id of a verified entry never
    /// changes it: neither its status nor its files, and the entry stays verified.</summary>
    [Fact]
    [Additional]
    public void An_unverified_line_never_changes_a_verified_entry()
    {
        var archived = ArchiveIndex.Line(Line(ArchiveIndex.Events.Archived, files: Files), Key);
        var planted = ArchiveIndex.Line(Line(ArchiveIndex.Events.Restored), [.. Key.Select(b => (byte)(b ^ 0xFF))]);

        var entry = ArchiveIndex.Merge(ArchiveIndex.Read(Bytes(archived, planted), Key).Records).Single();

        entry.Verified.Should().BeTrue();
        entry.Status.Should().Be(ArchiveIndex.Events.Archived);
        entry.Files.Should().HaveCount(2);
    }

    /// <summary>Correctness M7 / security M-3 (plan D4): a <c>recovered</c> line — what <c>reconcile --scan</c> writes for a copy no
    /// line named, a file someone may have planted on a shared base — is unverified even with this side's MAC, and a later status
    /// line does not make it verified.</summary>
    [Fact]
    [Critical]
    public void A_recovered_entry_is_unverified_even_signed_by_this_side()
    {
        var recovered = ArchiveIndex.Line(Line(ArchiveIndex.Events.Recovered, files: Files), Key);
        var restored = ArchiveIndex.Line(Line(ArchiveIndex.Events.Restored), Key);

        ArchiveIndex.Merge(ArchiveIndex.Read(Bytes(recovered), Key).Records).Single().Verified.Should().BeFalse();
        ArchiveIndex.Merge(ArchiveIndex.Read(Bytes(recovered, restored), Key).Records).Single().Verified.Should().BeFalse();
    }
}
