using System.Reflection;

using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Health;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Health;

/// <summary>
/// E15.S1: the second fixed interop script — its text (one line of ASCII, two clamped integers, every tag the parser reads)
/// and its parser over the answer CAPTURED on 2026-10-10 (<see cref="WindowsDiskFixture"/>): read by tag, a cut answer
/// unavailable as a whole, a malformed line counted and skipped, every figure a reading that is never a silent 0.
/// </summary>
public sealed class WindowsDiskTests
{
    private const int MaxRead = 5000;
    private const int SinceDays = 60;

    private static T Value<T>(Reading<T> reading)
    {
        reading.Should().BeOfType<Reading<T>.Available>(reading.ReasonOrEmpty);
        return ((Reading<T>.Available)reading).Value;
    }

    private static WindowsDiskFacts Parse(string stdout) => Value(WindowsDiskParsers.Parse(stdout, MaxRead, SinceDays));

    [Fact]
    [Critical]
    public void The_captured_answer_reads_as_the_owners_machine_was_that_evening()
    {
        var facts = Parse(WindowsDiskFixture.Answer);

        facts.MalformedLines.Should().Be(0);
        var distros = Value(facts.Distros);
        distros.Select(d => d.Name).Should().Equal("Ubuntu", "docker-desktop", "Ubuntu-26.04");
        var ubuntu = distros[0];
        ubuntu.Path.Should().EndWith(@"\CanonicalGroupLimited.Ubuntu_79rhkp1fndgsc\LocalState\ext4.vhdx");
        Value(ubuntu.SizeBytes).Should().Be(255_195_086_848, "237.7 GiB on the host (D2)");
        Value(ubuntu.Sparse).Should().BeFalse();
        Value(ubuntu.LastWriteUtc).Should().Be(new DateTimeOffset(2026, 10, 10, 18, 29, 9, TimeSpan.Zero).AddTicks(3902750));
        var docker = Value(facts.DockerDataDisk);
        docker.Name.Should().Be(WindowsDiskParsers.DockerDataDiskName);
        Value(docker.SizeBytes).Should().Be(132_338_679_808);
        var volumes = Value(facts.Volumes);
        volumes.Select(v => v.Letter).Should().Equal("E", "D", "C", "F");
        volumes.Single(v => v.Letter == "D").Should().Match<WindowsVolume>(v => v.FileSystem == "ReFS" && v.Label == "git");
        Value(volumes.Single(v => v.Letter == "D").DiskNumber).Should().Be(0);
        Value(volumes.Single(v => v.Letter == "D").SizeBytes).Should().Be(209_715_200_000);
        Value(volumes.Single(v => v.Letter == "D").FreeBytes).Should().Be(24_833_069_056);
        volumes.Single(v => v.Letter == "C").Label.Should().BeEmpty("C: has no label");
        Value(volumes.Single(v => v.Letter == "E").DiskNumber).Should().Be(1, "E: is the USB keyboard's storage function (D1)");
        Value(facts.PhysicalDisks).Should().Equal(
            new WindowsPhysicalDisk(1, "USB", "Healthy", "OK", "1.6", "ClawsKey ClawsKeyboard"),
            new WindowsPhysicalDisk(0, "NVMe", "Healthy", "OK", "G70YG252", "SOLIDIGM SB5PH27X038T"));
        facts.Reliability.ReasonOrEmpty.Should().Contain("refused").And.Contain("CimException").And.Contain("elevation");
        var events = Value(facts.Events);
        events.Should().Match<StorageEvents>(e => e.Read == 63 && e.MaxRead == MaxRead && e.SinceDays == SinceDays && !e.Capped);
        events.Groups.Should().HaveCount(4).And.OnlyContain(g => g.Provider == "disk" && g.Id == 11);
        events.Groups.Select(g => Value(g.Disk)).Should().OnlyContain(n => n == 1, "all 63 are on Harddisk1, the keyboard, not the NVMe (D4)");
        events.Groups.Sum(g => g.Count).Should().Be(63);
        events.Groups[0].Day.Should().Be(new DateTimeOffset(2026, 10, 10, 0, 0, 0, TimeSpan.Zero), "a calendar day is stamped UTC, never converted");
        Value(facts.CommitBytes).Should().Be(110_976_245_760);
        Value(facts.CommitLimitBytes).Should().Be(156_356_161_536);
        Value(facts.CompressionBytes).Should().Be(10_582_515_712);
        Value(facts.Identity.Edition).Should().Be("Professional");
        Value(facts.Identity.DisplayVersion).Should().Be("26H2");
        Value(facts.Identity.Build).Should().Be("26300.9550");
        Value(facts.Identity.InstalledAt).Should().Be(DateTimeOffset.FromUnixTimeSeconds(1_784_190_275));
        Value(facts.Identity.MachineGuid).Should().Be("00000000-0000-4000-8000-000000000002");
        Value(facts.Identity.Account).Should().Be("S-1-5-21-0-0-0-1001", "the account the script ran as is recorded (E15.S1's plan round: HKCU is that account's hive)");
        var adapters = Value(facts.Adapters);
        adapters.Select(a => Value(a.ProblemCode)).Should().Equal(0, 22);
        adapters[1].Name.Should().Be("AMD Radeon AI PRO R9700");
        adapters[1].PnpDeviceId.Should().StartWith(@"PCI\VEN_1002&DEV_7551");
    }

    [Theory]
    [Critical]
    [InlineData("")]
    [InlineData("distro=1|0|2026-10-10T18:29:09Z|C:\\x\\ext4.vhdx|Ubuntu\n")]
    public void An_answer_without_its_end_line_was_cut_and_is_unavailable_as_a_whole(string stdout)
    {
        var reading = WindowsDiskParsers.Parse(stdout, MaxRead, SinceDays);

        reading.IsAvailable.Should().BeFalse();
        reading.ReasonOrEmpty.Should().Contain("cut").And.Contain(WindowsDiskCommands.EndLine);
    }

    [Fact]
    [Critical]
    public void The_script_opens_a_registry_named_file_only_on_a_local_fixed_drive()
    {
        var script = WindowsDiskCommands.Script;

        script.Should().Contain("DriveType").And.Contain("'Fixed'", "a UNC or mapped path would send the user's credentials to that host (code round)");
        script.IndexOf("DriveType", StringComparison.Ordinal).Should().BeLessThan(script.IndexOf("Get-Item -LiteralPath", StringComparison.Ordinal), "the drive is judged BEFORE the file is opened");
    }

    /// <summary>Every type reachable through the public properties of <paramref name="type"/>, generic arguments included.</summary>
    private static HashSet<Type> Wire(Type type, HashSet<Type> seen)
    {
        var inner = Nullable.GetUnderlyingType(type) ?? type;
        if (!seen.Add(inner) || inner.Namespace?.StartsWith("System", StringComparison.Ordinal) == true && !inner.IsGenericType)
        {
            return seen;
        }

        foreach (var next in inner.GetGenericArguments().Concat(inner.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.PropertyType)))
        {
            Wire(next, seen);
        }

        return seen;
    }
}
