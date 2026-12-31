using FluentAssertions;

using WslCare.Core.Docker;

namespace WslCare.Core.Tests.Docker;

/// <summary><c>volume-seen.json</c> (plan §5, §15 #0/#4, §15b #3): first sighting kept, new ones stamped now,
/// vanished ones dropped; written atomically when the state directory is writable, read-only when it is not.</summary>
public sealed class VolumeSeenTests
{
    private static readonly DateTimeOffset Monday = new(2026, 9, 28, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Friday = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly string A = new('a', 64);
    private static readonly string B = new('b', 64);
    private static readonly string C = new('c', 64);

    [Fact]
    [Critical]
    public void A_name_still_unattached_keeps_its_first_sighting_a_new_one_is_stamped_now_and_a_vanished_one_is_dropped()
    {
        var monday = VolumeSeenRecord.Empty.Observe([A, B], Monday);

        var friday = monday.Observe([B, C], Friday);

        friday.Volumes.Should().Equal(new VolumeSighting(B, Monday), new VolumeSighting(C, Friday));
        friday.FirstSeen(A).IsAvailable.Should().BeFalse("A was removed or attached again: its age restarts if it comes back");
        friday.UpdatedAt.Should().Be(Friday);
    }
}
