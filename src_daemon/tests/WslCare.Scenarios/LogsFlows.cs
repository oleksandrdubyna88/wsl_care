using System.Text.Json;

using FluentAssertions;

using WslCare.Cli;
using WslCare.Core.Files;
using WslCare.Core.Json;
using WslCare.Core.Records;
using WslCare.Core.Systemd;
using WslCare.FakeTool;
using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// E3.S3 end to end over the BUILT CLI: the TIMER's full run (<c>collect --timer</c>, as its unit starts it) measures,
/// then runs the action pass in its dry-run week and records <c>dryRun</c> results in its ONE run record — every fake call a
/// read; then <c>runs</c> and <c>logs</c> read that record back; and <c>logs</c> / <c>runs</c> over a seeded history (explicit
/// UTC dates, sums, a bad period). Nothing is written by <c>logs</c> / <c>runs</c>.
/// </summary>
public sealed class LogsFlows
{
    internal static ScenarioHome TimerHome(string purpose)
    {
        // A journal above A10's 1 GiB trigger, scripted BEFORE the captured 407 MB answer (the first match wins).
        var home = CollectFlows.Captured(purpose, first: h =>
            h.Answer(new FakeAnswer(SystemdCommands.Journalctl, SystemdCommands.JournalDiskUsage.Arguments, 0, h.WriteFile("journal-1.5G.out", "Archived and active journals take up 1.5G in the file system.\n"), string.Empty)));
        if (OperatingSystem.IsLinux())
        {
            ProcfsFixture.CopyTo(home.SandboxRoot);
            // PLAN_boot_settle.md: the captured /proc says the machine has been up 177 s — under timer.bootDelayMinutes — so a timer
            // run here would really wait ~12 min to settle. These flows are about other things: the machine layer turns the wait off
            // (BootSettleFlows holds the settle itself).
            SettleOff(home);
        }

        return home;
    }

    /// <summary>The machine layer that turns the timer run's settle step off — refused when a machine layer already exists, so no
    /// flow's own machine configuration is ever replaced silently.</summary>
    internal static void SettleOff(ScenarioHome home)
    {
        var machine = home.Paths.MachineConfigFile;
        if (File.Exists(machine))
        {
            throw new InvalidOperationException($"{machine} exists: merge the settle keys into it instead");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(machine)!);
        File.WriteAllText(machine, """{ "timer": { "bootDelayMinutes": 0, "busyWaitMinutes": 0 } }""");
    }

    [Fact]
    [Additional]
    public async Task A_collect_under_an_inherited_INVOCATION_ID_without_timer_is_a_cli_run_and_acts_on_nothing()
    {
        // Every descendant of a systemd unit carries INVOCATION_ID (ScenarioHome sets it for every scenario): a runner job, a
        // VS Code Server user service. Only the timer's own --timer makes a full run act; anything else is the person's run.
        using var home = TimerHome("inherited-invocation-id");

        var collect = await home.RunAsync("collect", "--json");

        collect.Exit.Should().Be((int)ExitCode.Ok, collect.Stderr);
        JsonSerializer.Deserialize(collect.Stdout, WslCareJsonContext.Default.CollectReport)!.Detail!.TimerPass
            .Should().BeNull("no --timer: the run measures and records, it does not run the timer's action pass");
        RunHistory.Read(home.Paths, new PhysicalFileSystem(home.Paths)).Records.Single().Trigger.Should().Be(RunTrigger.Cli);
    }
}
