using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Thresholds;

/// <summary>
/// The checks of Windows' disks and display adapters, over the recorded answer of a real machine with one section changed. On that
/// machine disk 0 holds C:, D: and F:, and disk 1 is a keyboard's USB stick of 30 MB with 63 controller errors. Its newest day is the day
/// of the sample, 2026-10-10.
/// </summary>
public sealed class WindowsHardwareTests : IDisposable
{
    private const string NotMapped = "volume=C|!CimException|NTFS|2632775102464|1084754046976|\nvolume=D|1|ReFS|209715200000|24833069056|git\n";

    private readonly SandboxHost _sandbox = new("windows-hardware");

    public void Dispose() => _sandbox.Dispose();

    private EffectiveConfig Config(string json = "{}")
    {
        _sandbox.WriteUserConfig(json);
        return ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config;
    }

    /// <summary>The recorded answer with each line that starts with <paramref name="tag"/> taken out and <paramref name="section"/> in their place.</summary>
    private static string Changed(string answer, string tag, string section) =>
        string.Concat(answer.Split('\n').Where(l => l.Length > 0 && !l.StartsWith(tag, StringComparison.Ordinal) && l != "end=1").Select(l => l + "\n")) + section + "end=1\n";

    private static Reading<WindowsDiskFacts> Facts(string answer, int maxRead = 5000, int sinceDays = 60) => WindowsDiskParsers.Parse(answer, maxRead, sinceDays);

    private static string WithEvents(string events, string groups = "") =>
        Changed(WindowsDiskFixture.Answer, "event", $"events.read={events.Split('\n').Length - 1}\n{groups}{events}");

    private Verdict Events(string answer, string config = "{}", int maxRead = 5000, int sinceDays = 60) => Events(Facts(answer, maxRead, sinceDays), Config(config));

    private static Verdict Events(Reading<WindowsDiskFacts> facts, EffectiveConfig config) =>
        DiskEventsVerdict.Evaluate(new WindowsDiskSample(WindowsDiskFixture.CapturedAt, Reading.Of(TimeSpan.Zero), facts), config);

    [Fact]
    [Critical]
    public void The_errors_of_a_small_stick_do_not_warn_and_are_named()
    {
        Events(WindowsDiskFixture.Answer).Should().Match<Verdict>(v => v.Level == Level.Ok && v.Value == "disk 1 (ClawsKey ClawsKeyboard): 63 × controller error");

        Events(WindowsDiskFixture.Answer.Replace("|Harddisk1|", "|Harddisk0|", StringComparison.Ordinal)).Should().Match<Verdict>(v =>
            v.Level == Level.Warn && v.Value.StartsWith("disk 0 (SOLIDIGM") && v.Reason.Contains("today's disk number"), "the same errors on the disk of C:");
    }

    /// <summary>Seven calendar days with the day of the sample are 10-04 to 10-10.</summary>
    [Theory]
    [Critical]
    [InlineData("event=2026-10-04|disk|7|Harddisk0|1\n", Level.Warn)]
    [InlineData("event=2026-10-10|disk|52|Harddisk0|1\n", Level.Warn)]
    [InlineData("event=2026-10-10|Disk|154|Harddisk0|1\n", Level.Warn)]
    [InlineData("event=2026-10-10|disk|154|Harddisk1|1\n", Level.Ok)]
    [InlineData("event=2026-10-03|disk|7|Harddisk0|9\n", Level.Ok)]
    [InlineData("event=2026-10-10|disk|11|Harddisk0|1\nevent=2026-10-09|disk|51|Harddisk0|1\nevent=2026-10-04|disk|153|Harddisk0|1\n", Level.Warn)]
    [InlineData("event=2026-10-10|disk|11|Harddisk0|2\nevent=2026-10-03|disk|11|Harddisk0|1\n", Level.Ok)]
    [InlineData("event=2026-10-10|stornvme|129||3\n", Level.Warn)]
    [InlineData("event=2026-10-10|stornvme|129||2\nevent=2026-10-10|disk|11|Harddisk0|2\n", Level.Ok)]
    [InlineData("event=2026-10-10|disk|11||3\n", Level.Unknown)]
    [InlineData("event=2026-10-10|disk|11||1\n", Level.Ok)]
    [InlineData("event=2026-10-10|disk|11|Harddisk0|2\nevent=2026-10-10|disk|11||1\n", Level.Unknown)]
    [InlineData("event=2026-10-10|disk|157|Harddisk0|9\nevent=2026-10-10|Ntfs|7|Harddisk0|9\nevent=2026-10-10|volmgr|129||9\n", Level.Ok)]
    [InlineData("", Level.Ok)]
    public void One_proof_or_three_hints_on_one_working_disk_in_the_last_days_warn(string events, Level level) =>
        Events(WithEvents(events)).Level.Should().Be(level);

    /// <summary>The list is newest first and its oldest day can be half read, so only a day before the window proves the window whole.</summary>
    [Theory]
    [Critical]
    [InlineData("event=2026-10-10|disk|157|Harddisk0|1\nevent=2026-10-04|disk|157|Harddisk0|1\n", Level.Unknown)]
    [InlineData("event=2026-10-10|disk|157|Harddisk0|1\nevent=2026-10-03|disk|157|Harddisk0|1\n", Level.Ok)]
    [InlineData("event=2026-10-10|disk|7|Harddisk0|1\nevent=2026-10-10|disk|157|Harddisk0|1\n", Level.Warn)]
    public void A_read_that_was_cut_inside_the_window_is_not_ok(string events, Level level)
    {
        Events(WithEvents(events), maxRead: 2).Level.Should().Be(level, "the cap on the events");
        Events(WithEvents(events, "events.groups=900\n")).Level.Should().Be(level, "the cap on the groups");
    }

    [Fact]
    [Critical]
    public void A_log_that_was_not_read_is_unknown_and_a_shorter_read_says_its_own_days()
    {
        Events(Changed(WindowsDiskFixture.Answer, "event", "events.error=UnauthorizedAccessException\n")).Should().Match<Verdict>(v => v.Level == Level.Unknown && v.Reason.Contains("UnauthorizedAccessException"));

        Events(WithEvents("event=2026-10-08|disk|7|Harddisk0|1\n"), sinceDays: 2).Should().Match<Verdict>(v => v.Level == Level.Ok && v.Limit.Contains("2 days, all that disk.eventsSinceDays reads"));
        Events(WithEvents("event=2026-10-10|disk|11|Harddisk0|2\n"), """{ "disk": { "eventsWarnCount": 2 } }""").Level.Should().Be(Level.Warn, "the count is a setting");
    }

    /// <summary>C: did not name its disk, so an error on a disk without a known volume can be C:'s.</summary>
    [Fact]
    [Critical]
    public void A_large_volume_without_a_disk_number_leaves_the_question_open()
    {
        Events(Changed(WithEvents("event=2026-10-10|disk|7|Harddisk0|1\n"), "volume=", NotMapped)).Should().Match<Verdict>(v => v.Level == Level.Unknown && v.Reason.Contains("C:"));
        Events(Changed(WithEvents(string.Empty), "volume=", NotMapped)).Level.Should().Be(Level.Ok, "there is no error to place");

        Disks("disk=0|NVMe|Unknown|OK|1|Inner\ndisk=1|USB|Healthy|OK|1|Stick\n", NotMapped).Level.Should().Be(Level.Unknown);
        Events(Changed(WithEvents("event=2026-10-10|disk|7|Harddisk0|1\n"), "volume=", string.Empty)).Level.Should().Be(Level.Unknown, "no volume at all was listed");
        Events(Changed(WithEvents("event=2026-10-10|disk|7|Harddisk1|1\n"), "volume=E", "volume=E|1|FAT|||TITAN L\n")).Level.Should().Be(Level.Unknown, "a stick without a size is not proven to be a working disk");
    }

    /// <summary>A person copies what the text names, so it names the disk that warns first, and no disk when Windows named none.</summary>
    [Fact]
    [Critical]
    public void The_warning_names_the_disk_to_save_and_resets_name_none()
    {
        Events(WithEvents("event=2026-10-10|disk|11|Harddisk1|63\nevent=2026-10-10|disk|7|Harddisk0|1\n")).Should().Match<Verdict>(v => v.Value.StartsWith("disk 0 (SOLIDIGM") && v.Reason.StartsWith("disk 0 (SOLIDIGM"));
        Events(WithEvents("event=2026-10-10|storahci|129||3\nevent=2026-10-10|disk|11|Harddisk0|1\n")).Should().Match<Verdict>(v => v.Value.StartsWith("a controller: 3 × reset") && !v.Reason.Contains("SOLIDIGM"));
    }

    private Verdict Disks(string disks, string volumes = "") =>
        DiskHealthVerdict.Evaluate(Facts(Changed(volumes.Length == 0 ? WindowsDiskFixture.Answer : Changed(WindowsDiskFixture.Answer, "volume=", volumes), "disk=", disks)), Config());

    [Theory]
    [Critical]
    [InlineData("disk=0|NVMe|Healthy|OK|1|Inner\ndisk=1|USB|Healthy|OK|1|Stick\n", Level.Ok, "2 healthy")]
    [InlineData("disk=0|NVMe|Healthy|OK|1|Inner\ndisk=1|USB|Unknown|OK|1|Stick\n", Level.Ok, "1 healthy")]
    [InlineData("disk=0|NVMe|Unknown|OK|1|Inner\ndisk=1|USB|Healthy|OK|1|Stick\n", Level.Unknown, "disk 0 (Inner): Unknown, OK")]
    [InlineData("disk=0|NVMe||OK|1|Inner\n", Level.Unknown, "disk 0 (Inner): no answer, OK")]
    [InlineData("disk=0|NVMe|Unknown|OK|1|Inner\ndisk=1|USB|Warning|Degraded|1|Stick\n", Level.Warn, "disk 1 (Stick): Warning, Degraded")]
    [InlineData("disk=0|NVMe|Warning|OK|1|Inner\ndisk=1|USB|Unhealthy|Lost Communication|1|Backup\n", Level.Critical, "disk 1 (Backup): Unhealthy, Lost Communication; disk 0 (Inner): Warning, OK")]
    [InlineData("disk=1|USB|Unknown|OK|1|Stick\n", Level.Unknown, "")]
    [InlineData("", Level.Unknown, "")]
    [InlineData("disks.error=CimException\n", Level.Unknown, "")]
    public void The_worst_disk_decides_and_an_unknown_health_counts_where_a_working_volume_can_be(string disks, Level level, string value) =>
        Disks(disks).Should().Match<Verdict>(v => v.Level == level && v.Value == value);

    [Theory]
    [Critical]
    [InlineData("adapter=0|PCI\\1|One\nadapter=22|PCI\\2|Two\n", Level.Critical, "Two: code 22, it is disabled")]
    [InlineData("adapter=|PCI\\1|One\nadapter=99|PCI\\2|Two\n", Level.Critical, "Two: code 99, a code that wsl-care does not know")]
    [InlineData("adapter=|PCI\\1|One\nadapter=0|PCI\\2|Two\n", Level.Unknown, "")]
    [InlineData("adapter=0|PCI\\1|One\n", Level.Ok, "1 working")]
    [InlineData("", Level.Ok, "none")]
    [InlineData("adapters.error=CimException\n", Level.Unknown, "")]
    public void A_display_adapter_with_a_problem_code_is_critical_and_one_not_read_is_never_ok(string adapters, Level level, string value) =>
        AdapterVerdict.Evaluate(Facts(Changed(WindowsDiskFixture.Answer, "adapter", adapters)).Bind(f => f.Adapters)).Should().Match<Verdict>(v => v.Level == level && v.Value == value);

    [Fact]
    [Critical]
    public void The_script_asks_Windows_for_each_event_that_is_judged()
    {
        var config = Config();
        var judged = from provider in new[] { "disk", "stornvme", "storahci" }
                     from id in Enumerable.Range(1, 200)
                     where Events(Facts(WithEvents($"event=2026-10-10|{provider}|{id}|Harddisk0|9\n")), config).Level == Level.Warn
                     select id;

        judged.Distinct().Should().HaveCount(7).And.BeSubsetOf(WindowsDiskCommands.EventIds);
        WindowsDiskCommands.Script.Should().Contain($"Id={string.Join(',', WindowsDiskCommands.EventIds)};");
    }
}
