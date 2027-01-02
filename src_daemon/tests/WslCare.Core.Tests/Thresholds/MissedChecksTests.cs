using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Health;
using WslCare.Core.Hosting;
using WslCare.Core.Records;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Thresholds;

/// <summary>What a look by hand found missing (#256): whose memory ran out, forgotten programs, a restart the system asks for, and
/// build output that grew unnoticed.</summary>
public sealed class MissedChecksTests : IDisposable
{
    private const string Invoked = "python3 invoked oom-killer: gfp_mask=0xcc0(GFP_KERNEL), order=0, oom_score_adj=0";

    /// <summary>A real kernel's line of a limited scope (6.18, WSL2), its user part made neutral.</summary>
    private const string Group = "oom-kill:constraint=CONSTRAINT_MEMCG,nodemask=(null),cpuset=distro-1,mems_allowed=0,oom_memcg=/user.slice/user-1000.slice/user@1000.service/app.slice/sample.scope,task_memcg=/user.slice/user-1000.slice/user@1000.service/app.slice/sample.scope,task=python3,pid=17384,uid=1000";
    private const string Whole = "oom-kill:constraint=CONSTRAINT_NONE,nodemask=(null),cpuset=/,mems_allowed=0,global_oom,task_memcg=/user.slice,task=python3,pid=17384,uid=1000";
    private const string Session = "/user.slice/user-1000.slice/user@1000.service/app.slice/tmux-spawn.scope";

    private readonly SandboxHost _sandbox = new("missed-checks");

    private LinuxHostPaths Linux => new(LinuxEnvironment.Sandboxed(_sandbox.Root.Path));

    public void Dispose() => _sandbox.Dispose();

    private EffectiveConfig Config(string userJson = "{}")
    {
        _sandbox.WriteUserConfig(userJson);
        return ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config;
    }

    public static TheoryData<string[], Level, string> Kills => new()
    {
        { [Invoked, Group], Level.Warn, "1" },
        { [Invoked, Whole], Level.Critical, "1" },
        { [Invoked, Group, Invoked, Whole], Level.Critical, "2" },
        { [Group, Invoked], Level.Critical, "2" },
        { [Invoked, Invoked, Group], Level.Critical, "2" },
        { ["kworker/0:1: page allocation failure: order:7"], Level.Ok, "0" },
    };

    [Theory]
    [Critical]
    [MemberData(nameof(Kills))]
    public void A_kill_is_only_a_groups_own_when_its_own_summary_says_so(string[] lines, Level level, string count)
    {
        var verdict = OomVerdict.Evaluate(Reading.Of(new KernelSignals(0, OomKills.Of(lines), lines)));

        verdict.Level.Should().Be(level, verdict.Reason);
        verdict.Value.Should().Be(count);
        verdict.Reason.Contains("sample.scope", StringComparison.Ordinal).Should().Be(lines.Contains(Group));
    }

    private static ProcessEntry Process(int pid, string command, double cpuHours = 0, double days = 0, bool orphaned = true, string? cgroup = Session) =>
        new(pid, 1, "dev", "x", 'S', 0, 0, Reading.Of(TimeSpan.FromDays(days)), Reading.Of(cpuHours * 3600), Reading.Missing<string>("n/a"), command, ProcessFamilies.Of(command.Split(' '), "x"), orphaned, false, false)
        {
            Cgroup = cgroup is null ? Reading.Missing<string>("no unified line") : Reading.Of(cgroup),
        };

    private static Reading<ProcessSnapshot> Table(params ProcessEntry[] processes) => Reading.Of(new ProcessSnapshot(processes.Length, 0, 0, 0, 0, processes, []));

    [Fact]
    [Critical]
    public void Forgotten_programs_are_named_without_their_arguments_and_nothing_meant_to_stay_is()
    {
        var table = Table(
            Process(10, "/usr/bin/tail -f x", days: 9),
            Process(11, "bash -c loop --token=hunter2", cpuHours: 400, days: 20),
            Process(20, "node server.js", days: 30, cgroup: "/system.slice/web.service"),
            Process(21, "node worker.js", days: 30, cgroup: "/system.slice/jobs.service/workers"),
            Process(22, "python3 sync.py", days: 30, cgroup: "/user.slice/user-1000.slice/user@1000.service/app.slice/sync.service"),
            Process(23, "node /home/user/.vscode-server/out/server-main.js", days: 30),
            Process(24, "node test.js", days: 30, orphaned: false),
            Process(25, "bash", cpuHours: 0.1, days: 1),
            Process(26, "postgres", days: 30));

        var verdict = RunawayVerdict.Evaluate(table, Config());

        verdict.Level.Should().Be(Level.Warn);
        verdict.Value.Should().Be("2");
        verdict.Reason.Should().Contain("11 bash of dev (20 days, 400 h CPU), 10 tail").And.NotContain("hunter2");
        RunawayVerdict.Evaluate(table, Config("""{ "processes": { "runawayPrograms": [] } }""")).Should().Match<Verdict>(v => v.Level == Level.Ok && v.Value == "off");
        RunawayVerdict.Evaluate(table, Config("""{ "processes": { "runawayAgeDays": 10, "runawayCpuHours": 500 } }""")).Value.Should().Be("1", "only the shell is 10 days old, and nobody used 500 hours");
    }

    [Fact]
    [Critical]
    public void What_can_not_be_read_is_unknown_and_never_fine()
    {
        const string denied = "permission denied";
        var config = Config();
        Verdict[] unread =
        [
            OomVerdict.Evaluate(Reading.Missing<KernelSignals>(denied)),
            RebootVerdict.Evaluate(RebootNotice.Read(new DeniedFile(_sandbox.Files, "reboot-required", denied), Linux)),
            RunawayVerdict.Evaluate(Reading.Missing<ProcessSnapshot>(denied), config),
            RunawayVerdict.Evaluate(Table(), config),
            RunawayVerdict.Evaluate(Table(Process(30, "bash", days: 30, cgroup: null)), config),
            RunawayVerdict.Evaluate(Table(Process(31, "bash") with { Age = Reading.Missing<TimeSpan>(denied) }), config),
            BuildOutputVerdict.Evaluate(Reading.Of(Output(90, complete: false)), config),
            BuildOutputVerdict.Evaluate(Reading.Of(Output(0, complete: false) with { Unavailable = denied }), config),
        ];

        unread.Should().OnlyContain(v => v.Level == Level.Unknown && v.Reason.Length > 0);
        BuildOutputVerdict.Evaluate(Reading.Of(Output(0) with { Unavailable = "/srv/git does not exist" }), config)
            .Should().Match<Verdict>(v => v.Value == "no ~/git folder" && v.Reason == "nothing was measured: /srv/git does not exist");
        BuildOutputVerdict.Evaluate(Reading.Of(Output(270, complete: false)), config).Should().Match<Verdict>(v => v.Level == Level.Warn && v.Value == "at least 270.0 GB");
        BuildOutputVerdict.Evaluate(Reading.Of(Output(270)), Config("""{ "thresholds": { "buildOutputWarnGb": 300 } }""")).Level.Should().Be(Level.Ok);
    }

    private static FolderSize Output(long gb, bool complete = true) => new("git-build-output", "/home/user/git", gb * 1_000_000_000, 1, complete, string.Empty);

    /// <summary>Run it again when <see cref="RebootNotice"/> or <see cref="RebootVerdict"/> changes.</summary>
    [Fact]
    [Additional]
    public void A_restart_is_asked_for_by_the_file_alone_and_its_absence_counts_only_where_the_file_is_written()
    {
        Verdict Now() => RebootVerdict.Evaluate(RebootNotice.Read(_sandbox.Files, Linux));

        Now().Level.Should().Be(Level.Unknown, "another family of system never writes the file");
        _sandbox.Root.File("etc/debian_version", "13.1\n");
        Now().Level.Should().Be(Level.Ok);
        _sandbox.Root.File("run/reboot-required", string.Empty);
        Now().Should().Match<Verdict>(v => v.Level == Level.Warn && !v.Reason.Contains(':'));
        _sandbox.Root.File("run/reboot-required.pkgs", "linux-base\nlibc6\nlinux-base\n");
        Now().Reason.Should().EndWith(": linux-base, libc6");
    }

    private sealed class DeniedFile(IFileSystem inner, string name, string reason) : DelegatingFileSystem(inner)
    {
        public override FileReadResult ReadRegularFile(string path, int maxBytes) =>
            path.EndsWith(name, StringComparison.Ordinal) ? new FileReadResult.Unreadable(reason) : base.ReadRegularFile(path, maxBytes);
    }
}
