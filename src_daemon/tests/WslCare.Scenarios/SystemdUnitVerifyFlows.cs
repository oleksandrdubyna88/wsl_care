using System.Runtime.Versioning;

using FluentAssertions;

using WslCare.Core.Processes;
using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// The CI gate on the units a release ships (<c>.github/scripts/verify-systemd-units.sh</c>, daemon 0.1.1): systemd's own
/// parser over EVERY file of the units folder, each template through an instance name, each unit with the drop-in the
/// built binary renders. Until 0.1.1 the workflow step named three units by hand, so the detached-run template — added
/// after the list was written — was never read, and its <c>CollectMode=</c> shipped under <c>[Service]</c>, where systemd
/// 255 ignores it with a warning and exit 0 (POST_DEPLOY item 7). The flows run the real script against the real
/// <c>systemd-analyze</c> on a Linux leg; the binary that renders drop-ins is a stand-in, because the subject here is the
/// script and the parser, not the CLI (its drop-ins are <c>ShippedFilesTests</c>' and the CI step's).
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class SystemdUnitVerifyFlows
{
    private const string Script = "verify-systemd-units.sh";

    private static void LinuxWithSystemd()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "systemd-analyze is Linux's: covered on the Linux legs (and by hand in WSL)");
        Assert.SkipUnless(ExecutableResolver.Resolve("systemd-analyze") is ResolvedExecutable.Found, "no systemd-analyze on PATH here");
    }

    /// <summary>A unit folder of <paramref name="files"/> (name → text).</summary>
    private static string Units(TempRoot root, params (string Name, string Text)[] files)
    {
        var dir = root.Dir("units");
        foreach (var (name, text) in files)
        {
            root.File($"units/{name}", text);
        }

        return dir;
    }

    private const string Plain = "[Unit]\nDescription=fixture\n\n[Service]\nType=oneshot\nExecStart=/bin/true\n";

    /// <summary>The 0.1.0 template, shipped text and all, with its <c>CollectMode=</c> where 0.1.0 had it — the end of
    /// <c>[Service]</c>. Read from the shipped file, so the defect is planted into what ships rather than retyped.</summary>
    private static string TemplateOf010()
    {
        var shipped = File.ReadAllText(Path.Combine(ShippedFiles.SystemdDirectory, "wsl-care-act@.service"));
        return shipped.Replace("CollectMode=inactive-or-failed\n", string.Empty, StringComparison.Ordinal).TrimEnd('\n') + "\nCollectMode=inactive-or-failed\n";
    }

    [Fact]
    [Additional]
    public async Task A_template_unit_in_the_folder_is_verified_and_a_key_in_the_wrong_section_fails_the_gate()
    {
        LinuxWithSystemd();
        using var root = new TempRoot("verify-units-template");
        var units = Units(root, ("wsl-care.service", Plain), ("wsl-care-act@.service", TemplateOf010()));

        var result = await ReleaseScripts.RunAsync(Script, [units], root.Path);

        result.Exit.Should().Be(1, $"systemd ignores the key with exit 0; the gate must not:\n{result.Stdout}{result.Stderr}");
        result.Stdout.Should().Contain($"{units}/wsl-care-act@.service:").And.MatchRegex(@"Unknown key (name )?'CollectMode' in section \W?Service",
            "the template is read through an instance, and the line names the shipped file");
    }
}
