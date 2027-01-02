using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Health;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Collectors;

/// <summary>The native reading of the lettered Windows volumes (#239) over scripted drives; this machine's are never read.</summary>
public sealed class WindowsVolumesTests
{
    private static readonly TimeSpan Ceiling = TimeSpan.FromSeconds(2);

    private sealed class Drive(string name, Func<DriveType> type, Func<bool> ready) : IDrive
    {
        public Drive(string name, DriveType type, Func<bool> ready)
            : this(name, () => type, ready)
        {
        }

        public string Name => name;

        public DriveType DriveType => type();

        public bool IsReady => ready();

        public long TotalSize => 200;

        public long TotalFreeSpace => 50;
    }

    private static Reading<IReadOnlyList<WindowsVolume>> Read(params IDrive[] drives) => new WindowsVolumes(() => drives).Read(Ceiling, TestContext.Current.CancellationToken);

    [Fact]
    [Critical]
    public void Only_fixed_and_removable_drives_are_volumes_and_any_other_is_asked_nothing()
    {
        static Drive NeverAsked(string name, DriveType type) => new(name, type, () => throw new InvalidOperationException($"{type} was asked"));

        var read = Read(NeverAsked("Z:\\", DriveType.Network), NeverAsked("F:\\", DriveType.CDRom), NeverAsked("R:\\", DriveType.Ram), new Drive("D:\\", DriveType.Removable, () => true), new Drive("c:\\", DriveType.Fixed, () => true));

        read.ValueOr([]).Select(v => (v.Letter, v.SizeBytes.ValueOr(0), v.FreeBytes.ValueOr(0))).Should().Equal(("C", 200, 50), ("D", 200, 50));
    }

    /// <summary>An empty card reader, a disk that fails and a disk that never answers: none of them takes the others' figures away.</summary>
    [Fact]
    [Critical]
    public void A_drive_that_can_not_be_read_is_listed_unread_with_the_reason_and_hides_no_other()
    {
        using var never = new ManualResetEventSlim();

        var read = Read(
            new Drive("C:\\", DriveType.Fixed, () => true),
            new Drive("D:\\", DriveType.Removable, () => false),
            new Drive("E:\\", DriveType.Fixed, () => throw new IOException("the device is gone")),
            new Drive("F:\\", () => never.Wait(Timeout.InfiniteTimeSpan, TestContext.Current.CancellationToken) ? DriveType.Fixed : DriveType.Unknown, () => true));
        never.Set();

        var volumes = read.ValueOr([]);
        volumes.Select(v => v.FreeBytes.IsAvailable).Should().Equal(true, false, false, false);
        volumes.Select(v => v.FreeBytes.ReasonOrEmpty).Should().SatisfyRespectively(
            c => c.Should().BeEmpty(),
            d => d.Should().Contain("not ready"),
            e => e.Should().Contain("the device is gone"),
            f => f.Should().Contain("no answer within 2 s"));
    }
}
