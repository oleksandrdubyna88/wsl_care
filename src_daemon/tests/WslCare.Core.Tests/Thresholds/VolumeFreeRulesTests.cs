using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Thresholds;

/// <summary>
/// E19.S1 (PLAN_disk_hygiene_windows.md §3.2): <c>disk.volumeFree</c> over every lettered Windows volume, at its edges — OR per
/// volume with critical first, percent alone on a volume under the absolute-size floor, a size floor and an ignore list for what is
/// not judged, <c>critical &gt; warn &gt; unknown &gt; ok</c> across volumes, the worst volume named first, and an unread figure
/// never <c>ok</c>.
/// </summary>
public sealed class VolumeFreeRulesTests : IDisposable
{
    private const long Gib = 1L << 30;
    private readonly SandboxHost _sandbox = new("volume-free-rules");

    public void Dispose() => _sandbox.Dispose();

    private EffectiveConfig Config(string userJson = "")
    {
        if (userJson.Length > 0)
        {
            _sandbox.WriteUserConfig(userJson);
        }

        return ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config;
    }

    private static WindowsVolume Volume(string letter, double sizeGib, double freeGib, string fileSystem = "NTFS") =>
        new(letter, Reading.Of(0), fileSystem, Reading.Of((long)(sizeGib * Gib)), Reading.Of((long)(freeGib * Gib)), string.Empty);

    private static WindowsVolume Unread(string letter, double sizeGib, string why) =>
        new(letter, Reading.Of(0), "ReFS", Reading.Of((long)(sizeGib * Gib)), Reading.Missing<long>(why), string.Empty);

    private static Reading<IReadOnlyList<WindowsVolume>> Volumes(params WindowsVolume[] volumes) => Reading.Of<IReadOnlyList<WindowsVolume>>(volumes);

    private VolumeFreeAssessment Evaluate(Reading<IReadOnlyList<WindowsVolume>> volumes, string config = "") =>
        VolumeFreeRules.Evaluate(volumes, VolumeFreeLimits.From(Config(config)));

    private VolumeFreeAssessment Evaluate(params WindowsVolume[] volumes) => Evaluate(Volumes(volumes));

    private static VolumeJudgement Of(VolumeFreeAssessment assessment, string letter) => assessment.Volumes.Single(v => v.Letter == letter);

    [Fact]
    [Critical]
    public void A_volume_below_the_critical_gib_is_critical_whatever_its_percent()
    {
        // 9 GiB of 200 is 4.5 % — above the critical 3 % — yet under the critical 10 GiB: OR, never AND.
        var assessment = Evaluate(Volume("D", 200, 9));

        assessment.Verdict.Level.Should().Be(Level.Critical);
        Of(assessment, "D").Level.Should().Be(Level.Critical);
    }

    [Fact]
    [Additional]
    public void A_volume_below_the_critical_percent_is_critical_whatever_its_gib()
    {
        // 50 GiB of 2400 is 2.1 % — far above the critical 10 GiB, under the critical 3 %.
        Evaluate(Volume("C", 2400, 50)).Verdict.Level.Should().Be(Level.Critical);
    }

    [Fact]
    [Critical]
    public void An_unread_free_is_unknown_never_ok()
    {
        var assessment = Evaluate(Volume("C", 2400, 1000), Unread("D", 195, "Get-Volume gave no free space"));

        assessment.Verdict.Level.Should().Be(Level.Unknown, "one unread volume never lets the rest read ok");
        assessment.Verdict.Reason.Should().Contain("Get-Volume gave no free space");
        Of(assessment, "D").Level.Should().Be(Level.Unknown);
        Of(assessment, "D").JudgedBy.Should().StartWith("not judged: ").And.Contain("Get-Volume gave no free space");
        assessment.Verdict.Value.Should().Contain("D: free not read");
    }
}
