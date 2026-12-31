using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Config;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Actions;

/// <summary>
/// A10, the reference action (plan §5): its live preview (journald's own size; the archived files older than the limit), its
/// timer trigger (above 1 GiB), and its MEASURED result — the sizes, read before, of exactly the files that are gone after.
/// journalctl is a recording runner under the PRODUCT policy; the "vacuum" is the test deleting files, so nothing real runs.
/// </summary>
public sealed class JournalVacuumTests : IDisposable
{
    private const string Machine = "/var/log/journal/0123456789abcdef";
    private static readonly DateTimeOffset Now = FixedTimeProvider.DefaultNow;

    private readonly LinuxSandbox _sandbox = new("a10");
    private readonly JournalVacuum _action = new();
    private readonly string _oldSystem;

    public JournalVacuumTests()
    {
        _sandbox.Sized($"{Machine}/system.journal", 4000, Now.AddDays(-90));
        _oldSystem = _sandbox.Sized($"{Machine}/system@0005f0-0000000000000001-0005f0a1b2c3d4e5.journal", 3000, Now.AddDays(-40));
        _sandbox.Sized($"{Machine}/user-1000@0005f1-0000000000000002-0005f0a1b2c3d4e6.journal", 2000, Now.AddDays(-31));
        _sandbox.Sized($"{Machine}/system@0005f2-0000000000000003-0005f0a1b2c3d4e7.journal", 1000, Now.AddDays(-5));
        _sandbox.Sized($"{Machine}/notes.txt", 500, Now.AddDays(-400));
        _sandbox.Sized("/run/log/journal/0123456789abcdef/system.journal", 700, Now.AddDays(-1));
    }

    public void Dispose() => _sandbox.Dispose();

    private static RecordingCommandRunner Journalctl(string diskUsage = "Archived and active journals take up 1.5G in the file system.") =>
        new RecordingCommandRunner { Policy = CommandPolicy.Product }.Script(SystemdCommandsDiskUsage, 0, diskUsage);

    private static IReadOnlyList<string> SystemdCommandsDiskUsage => Systemd.SystemdCommands.JournalDiskUsage.Argv;

    private (ActionContext Context, ActionCommands Commands) For(RecordingCommandRunner runner, string userConfig = "{}")
    {
        _sandbox.Write("/home/me/.config/wsl-care/config.json", userConfig);
        var config = ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config;
        var context = new ActionContext(_sandbox.Paths, _sandbox.Files, new FixedTimeProvider(Now), config, RunTrigger.Cli, new TargetUserResult.None("not needed"));
        return (context, new ActionCommands(_action, runner, context.TargetUser, []));
    }

    [Fact]
    [Critical]
    public async Task The_freed_bytes_are_measured_from_the_files_that_are_gone_not_estimated_from_the_preview()
    {
        // The "vacuum" removes ONE of the two old archives (journald's own judgement may differ from the preview's estimate).
        var runner = Journalctl().ScriptEffect(argv => argv.Count == 2 && argv[1].StartsWith("--vacuum-time=", StringComparison.Ordinal), _ =>
        {
            File.Delete(_oldSystem);
            return RecordingCommandRunner.Exited(0, string.Empty, "Vacuuming done, freed 2.9K of archived journals from /var/log/journal/0123456789abcdef.");
        });
        var (context, commands) = For(runner, """{ "journal": { "keepDays": 30 } }""");
        var preview = await _action.PreviewAsync(context, commands, CancellationToken.None);

        var run = await _action.RunAsync(context, preview, commands, CancellationToken.None);

        run.Succeeded.Should().BeTrue(run.Failure);
        run.Count.Should().Be(1);
        run.FreedBytes.Should().Be(3000, "the size, read before, of the one file that is gone — not the preview's 5000");
        run.BeforeBytes.Should().Be(4000 + 3000 + 2000 + 1000 + 700);
        run.AfterBytes.Should().Be(4000 + 2000 + 1000 + 700);
        Path.GetFullPath(run.Removed.Should().ContainSingle().Subject.Name).Should().Be(Path.GetFullPath(_oldSystem));
        runner.Requests.Select(r => r.Display).Should().Equal(["journalctl --disk-usage", "journalctl --vacuum-time=30d"]);
        run.Commands.Select(c => c.Outcome).Should().Equal("exited", "exited");
    }
}
