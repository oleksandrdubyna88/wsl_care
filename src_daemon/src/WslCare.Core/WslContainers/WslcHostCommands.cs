using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Processes;

namespace WslCare.Core.WslContainers;

/// <summary>
/// The fixed interop script that looks at the caller of WSL containers, BEFORE <c>wslc.exe</c> is started: whether this caller is elevated
/// (an elevated one has another session), its account's name (the session is named after it), which of their virtual machines run, and
/// whether the program is installed. It starts nothing and no virtual machine. Like the other members of
/// <see cref="HealthCommands.FixedScripts"/> it has no slot, one line, and no double quote.
/// </summary>
public static class WslcHostCommands
{
    public const string Name = "powershell-wslc-host";

    public const string ProgramTag = "wslc.program=";
    public const string ElevatedTag = "wslc.elevated=";
    public const string AccountTag = "wslc.account=";
    public const string MachineTag = "wslc.machine=";
    public const string ErrorTag = "wslc.error=";

    /// <summary>The script's last line: an answer without it was cut and is not read.</summary>
    public const string EndLine = "end=1";

    private const string Clean = " -replace '[\\x00-\\x1f]','?'";

    public const string Script =
        HealthCommands.ModulePathPin + "; $o=[Collections.Generic.List[string]]::new(); "
        + "try { $o.Add('" + ProgramTag + "'+[IO.File]::Exists([IO.Path]::Combine([Environment]::GetFolderPath('ProgramFiles'),'WSL\\" + WslcArgv.Program + "'))); "
        + "$w=[Security.Principal.WindowsIdentity]::GetCurrent(); "
        + "$o.Add('" + ElevatedTag + "'+[Security.Principal.WindowsPrincipal]::new($w).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)); "
        + "$o.Add('" + AccountTag + "'+(($w.Name -split '\\\\')[-1]" + Clean + ")); "
        + "foreach($p in @(Get-Process | Where-Object { $_.ProcessName -like 'vmmemwslc*' })){ $o.Add('" + MachineTag + "'+($p.ProcessName" + Clean + ")) } } "
        + "catch { $o.Add('" + ErrorTag + "'+$_.Exception.GetType().Name) }; $o.Add('" + EndLine + "'); "
        + HealthCommands.Utf8WriteStart + "($o -join [char]10)+[char]10" + HealthCommands.Utf8WriteEnd;

    public static ToolCommand Host =>
        new(
            HealthCommands.PowerShell,
            Name,
            ["-NoProfile", "-NonInteractive", "-Command", Script],
            Tuning.Current.Seconds(ConfigKeys.Health.WindowsClockTimeoutSeconds),
            Tuning.Current.Int(ConfigKeys.Health.OutputCapBytes))
        {
            Summary = "powershell.exe (the look at the caller of WSL containers)",
        };
}
