using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Health;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Health;

/// <summary>
/// E15.S1b, story S2 (PLAN_disk_health.md, <i>E15.S1b design</i> §2): the PURE judgement — the MSI PowerShell 7 ONLY when the
/// known folder is exactly <c>C:\Program Files</c>, the environment agrees, the item is a real file and it is signed by
/// Microsoft; everything else, a failed probe and a probe from before the tags give Windows PowerShell 5.1 with the reason.
/// Never the Store package or the alias.
/// </summary>
public sealed class PwshEngineTests
{
    private const string ProgramFiles = @"C:\Program Files";

    private static readonly DateTimeOffset Now = PwshEngineFixture.CapturedAt;

    private static WindowsClockSample Sample(PwshProbe probe) => new(Now, 0.1, 0.5, string.Empty) { Pwsh = Reading.Of(probe) };

    private static WindowsClockSample Sample(string knownFolder, string env, string msi, string signature) => Sample(new PwshProbe(knownFolder, env, msi, signature));

    [Theory]
    [Critical]
    [InlineData(ProgramFiles, @"D:\Evil", "file", "signed", @"D:\Evil")]
    [InlineData(@"D:\PF", @"D:\PF", "file", "signed", @"D:\PF")]
    [InlineData(@"C:\Program Files (x86)", @"C:\Program Files (x86)", "file", "signed", "(x86)")]
    [InlineData("", "", "", "", "known folder")]
    [InlineData(ProgramFiles, ProgramFiles, "absent", "", "absent")]
    [InlineData(ProgramFiles, ProgramFiles, "link", "", "link")]
    [InlineData(ProgramFiles, ProgramFiles, "empty", "", "empty")]
    [InlineData(ProgramFiles, ProgramFiles, "directory", "", "directory")]
    [InlineData(ProgramFiles, ProgramFiles, "error:ItemNotFoundException", "", "error:ItemNotFoundException")]
    [InlineData(ProgramFiles, ProgramFiles, "", "", "pwsh.msi")]
    [InlineData(ProgramFiles, ProgramFiles, "file", "unsigned:NotSigned|", "NotSigned")]
    [InlineData(ProgramFiles, ProgramFiles, "file", "unsigned:HashMismatch|CN=Microsoft Corporation, O=Microsoft Corporation", "HashMismatch")]
    [InlineData(ProgramFiles, ProgramFiles, "file", "unsigned:Valid|CN=Contoso Ltd, O=Contoso", "Contoso")]
    [InlineData(ProgramFiles, ProgramFiles, "file", "", "signature")]
    public void Anything_short_of_a_verified_msi_pwsh_is_windows_powershell_with_the_reason(string knownFolder, string env, string msi, string signature, string reason)
    {
        var engine = PwshEngine.Choose(Sample(knownFolder, env, msi, signature));

        engine.Kind.Should().Be(InteropEngineKind.WindowsPowerShell);
        engine.Program.Should().Be(HealthCommands.PowerShell);
        engine.Reason.Should().Contain(reason);
    }
}
