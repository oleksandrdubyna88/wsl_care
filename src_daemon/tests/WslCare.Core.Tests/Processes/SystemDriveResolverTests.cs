using System.Diagnostics;

using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Actions.Clock;
using WslCare.Core.Collectors;
using WslCare.Core.Health;
using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Processes;

/// <summary>
/// The resolver's Windows system drive fallback and what the launcher does with its answer (plan §17 #1). Live finding
/// 2026-10-04: under <c>wsl-care.service</c>, whose PATH is <c>/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/snap/bin</c>,
/// <c>powershell.exe</c> was "not found on PATH (5 directories searched, executable files only)" — so <c>clock.drift</c> was
/// unknown and A16 refused on every machine. The lookup's four questions are answered by fakes here (the mountinfo rule is
/// <see cref="WindowsSystemDriveTests"/>, the file checks <see cref="SystemDriveFilesTests"/>), so every leg runs these.
/// </summary>
public sealed class SystemDriveResolverTests : IDisposable
{
    /// <summary>The PATH systemd hands <c>wsl-care.service</c> (no <c>Environment=PATH</c> in the unit).</summary>
    private const string ServicePath = "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/snap/bin";

    private static readonly SystemDriveMount DriveC = new("/mnt/c", 0, 159);

    private readonly TempRoot _root = new("system-drive-resolver");

    private int _asked;

    public void Dispose() => _root.Dispose();

    /// <summary>The program's folder as the PRODUCT names it, read back rather than retyped.</summary>
    private static string PowerShellFolder => WindowsSystemDrive.Programs[HealthCommands.PowerShell];

    private static string OnDriveC => Path.Combine(DriveC.MountPoint, PowerShellFolder, HealthCommands.PowerShell);

    /// <summary>A lookup answering from fixtures; every question counts in <see cref="_asked"/>.</summary>
    private SystemDriveLookup Lookup(
        string interop = "", string mountPoint = "", string inspect = "", Reading<SystemDriveMount>? mount = null, TimeSpan? ceiling = null, Func<string>? inspectWith = null) =>
        new(() => Ask(mount ?? Reading.Of(DriveC)), () => Ask(interop), _ => Ask(mountPoint), (_, _, _) => inspectWith is null ? Ask(inspect) : inspectWith(), ceiling ?? WindowsSystemDrive.Ceiling);

    private T Ask<T>(T answer)
    {
        Interlocked.Increment(ref _asked);
        return answer;
    }

    private static string Reason(ResolvedExecutable resolved) =>
        resolved.Should().BeOfType<ResolvedExecutable.NotFound>("the resolver answered {0}", resolved).Which.Reason;

    [Fact]
    [Critical]
    public void Under_a_services_minimal_path_the_windows_clock_probe_still_resolves_powershell_on_the_mounted_system_drive()
    {
        var resolved = ExecutableResolver.Resolve(HealthCommands.PowerShell, ServicePath, windows: false, Lookup(), TestContext.Current.CancellationToken);

        resolved.Should().Be(new ResolvedExecutable.Found(OnDriveC) { OnTheSystemDrive = true }, "the resolver answered {0}", resolved);
    }

    [Fact]
    [Critical]
    public void A_file_the_checks_refuse_is_not_started_and_the_reason_names_it()
    {
        Reason(ExecutableResolver.Resolve(HealthCommands.PowerShell, ServicePath, windows: false, Lookup(inspect: "x is not a Windows program (no MZ header)"), TestContext.Current.CancellationToken))
            .Should().Contain("not started from the Windows system drive").And.Contain("no MZ header");
    }

    [Fact]
    [Critical]
    public void A_share_that_does_not_answer_is_a_named_refusal_within_the_ceiling_never_a_hang()
    {
        using var blocked = new ManualResetEventSlim();
        try
        {
            var clock = Stopwatch.StartNew();
            var resolved = ExecutableResolver.Resolve(HealthCommands.PowerShell, ServicePath, windows: false,
                Lookup(ceiling: TimeSpan.FromMilliseconds(200), inspectWith: () => blocked.Wait(TimeSpan.FromMinutes(1)) ? string.Empty : "timed out"), TestContext.Current.CancellationToken);

            Reason(resolved).Should().Contain("did not answer within 0.2 s");
            clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        }
        finally
        {
            blocked.Set();
        }
    }

    [Fact]
    [Additional]
    public async Task The_launcher_starts_exactly_the_file_the_lookup_found_and_the_action_record_names_both()
    {
        // A program that runs on this leg stands in for the drive's powershell.exe; the policy is the PRODUCT's, so it sees
        // the bare name (it would refuse the path, above), and the launcher starts what the lookup returned, unchanged.
        var runnable = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "whoami.exe") : "/bin/true";
        var asked = new List<string>();
        var runner = ProcessCommandRunner.WithResolverForItsOwnTests(CommandPolicy.Product, (name, _) =>
        {
            asked.Add(name);
            return new ResolvedExecutable.Found(runnable) { OnTheSystemDrive = true };
        });
        var commands = new ActionCommands(new ClockFix(), runner, new TargetUserResult.None("machine-scoped"), []);

        var outcome = await commands.AsRunner().RunAsync(HealthCommands.WindowsClock.ToRequest(), TestContext.Current.CancellationToken);

        asked.Should().Equal([HealthCommands.PowerShell], "the lookup is asked for the bare program the request names");
        outcome.Should().BeOfType<CommandOutcome.Exited>("{0}", outcome).Which.StartedFrom.Should().Be(runnable);
        commands.Ran.Should().ContainSingle().Which.Display.Should().StartWith($"{HealthCommands.PowerShell} -NoProfile").And.EndWith($"(started from {runnable})");
    }
}
