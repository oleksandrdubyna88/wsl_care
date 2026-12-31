using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Thresholds;

/// <summary>The disk of WSL containers (#272), from the script's lines to the verdict: 930 GiB on the Windows drive that no check named.</summary>
public sealed class WslcTests : IDisposable
{
    private readonly SandboxHost _sandbox = new("wslc");

    public void Dispose() => _sandbox.Dispose();

    private const string Small = "wslc.disk=1067450368|0|2026-11-25T18:14:09Z|C:\\u\\wslc\\sessions\\one\\storage.vhdx|one\n";
    private const string Large = "wslc.disk=998681608192|0|2026-12-31T13:59:09Z|C:\\u\\wslc\\sessions\\two\\storage.vhdx|two\n";

    private static WindowsDiskFacts Facts(string section) =>
        ((Reading<WindowsDiskFacts>.Available)WindowsDiskParsers.Parse(WindowsDiskFixture.Answer.Replace("end=1", section + "end=1", StringComparison.Ordinal), 5000, 60)).Value;

    private Verdict Judge(string section, int warnGib = 200)
    {
        _sandbox.WriteUserConfig($$"""{ "disk": { "wslcWarnGib": {{warnGib}} } }""");
        return WslcVerdict.Evaluate(Reading.Of(Facts(section).Wslc), ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config);
    }

    [Theory]
    [Critical]
    [InlineData(Small + Large + "wslc.disks=2\nwslc.vms=2|1932735283\n", 200, Level.Warn, "one 0.9 GiB + two 930.0 GiB; 2 virtual machines hold 1.7 GiB")]
    [InlineData(Small + Large + "wslc.disks=2\nwslc.vms=0|0\n", 0, Level.Ok, "one 0.9 GiB + two 930.0 GiB; no virtual machine runs")]
    [InlineData(Small + "wslc.disks=1\nwslc.vms=0|0\n", 1, Level.Ok, "one 0.9 GiB; no virtual machine runs")]
    [InlineData(Large + "wslc.disks=1\nwslc.vms.error=Win32Exception\n", 200, Level.Warn, "two 930.0 GiB; the memory of the virtual machines was not read")]
    [InlineData("wslc.disks=0\nwslc.vms=0|0\n", 200, Level.Ok, "none")]
    public void The_largest_disk_file_is_judged_and_a_machine_that_was_not_read_is_not_called_stopped(string section, int warnGib, Level level, string value) =>
        Judge(section, warnGib).Should().Match<Verdict>(v => v.Level == level && v.Value == value);

    /// <summary>The small file was printed, then the large one could not be opened: "1.0 GiB, ok" would be the old silence again.</summary>
    [Theory]
    [Critical]
    [InlineData("", "printed no wslc.disks line")]
    [InlineData(Small + "wslc.disks.error=UnauthorizedAccessException\nwslc.vms=0|0\n", "UnauthorizedAccessException")]
    [InlineData(Small + "wslc.disks=2\nwslc.vms=0|0\n", "counted 2")]
    public void A_list_that_is_not_whole_is_unknown_and_the_other_sections_still_read(string section, string reason)
    {
        var facts = Facts(section);

        Judge(section).Should().Match<Verdict>(v => v.Level == Level.Unknown && v.Reason.Contains(reason));
        facts.Distros.ValueOr([]).Should().HaveCount(3);
        facts.Volumes.ValueOr([]).Should().HaveCount(4);
    }
}
