using FluentAssertions;
using WslCare.Core.Health;
using WslCare.Core.Processes.Policy;

namespace WslCare.Core.Tests.Processes.Policy;

/// <summary>
/// E15.S1 (PLAN_disk_health.md §3.1): PowerShell is a CLOSED set — the clock probe and the Windows disk script, each EXACTLY
/// (program and arguments, under the configuration in force). Anything else a PowerShell would run is refused by the
/// never-list before any template is asked: a third script, a variant of one of the two, <c>-File</c>, the right arguments
/// under another PowerShell program. Since E15.S1b the set has a THIRD member: the same disk script under the bare
/// <c>pwsh.exe</c> (the MSI PowerShell 7) — never the clock probe under pwsh, never pwsh spelled another way.
/// </summary>
public sealed class PowerShellClosedSetTests
{

    private static string? Broken(IReadOnlyList<string> argv) => NeverList.FirstBroken(argv)?.Id;

    [Theory]
    [Critical]
    [InlineData("pwsh")]
    [InlineData("PWSH.EXE")]
    [InlineData("/mnt/c/Program Files/PowerShell/7/pwsh.exe")]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe")]
    [InlineData("/mnt/c/Users/user/AppData/Local/Microsoft/WindowsApps/pwsh.exe")]
    public void The_disk_script_under_a_pwsh_spelled_any_other_way_is_refused(string program) =>
        Broken([program, .. WindowsDiskCommands.WindowsDisk.Arguments]).Should().Be("powershell", "only the bare pwsh.exe, which the resolver finds in its one folder on the drive");

    [Fact]
    [Critical]
    public void The_disk_script_with_one_word_changed_is_refused()
    {
        var changed = WindowsDiskCommands.Script.Replace("Get-PhysicalDisk", "Get-Disk", StringComparison.Ordinal);
        changed.Should().NotBe(WindowsDiskCommands.Script, "the word is in the script");

        Broken([HealthCommands.PowerShell, "-NoProfile", "-NonInteractive", "-Command", changed]).Should().Be("powershell");
    }
}
