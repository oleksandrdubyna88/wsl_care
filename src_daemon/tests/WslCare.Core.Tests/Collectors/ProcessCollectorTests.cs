using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Files;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Collectors;

/// <summary>The process table (plan §4.2) over the captured 2026-10-02 tree, and over synthetic trees for the edges.</summary>
public sealed class ProcessCollectorTests
{

    private static readonly KernelFacts Kernel = new(100, 4096);

    private static ProcessSnapshot FromFixture()
    {
        var paths = ProcfsFixture.PathsAt(ProcfsFixture.Root);
        var files = ProcfsFixture.LinkOverlay(new PhysicalFileSystem(paths), ProcfsFixture.Root);
        var containers = ContainerCgroups.Read(files, paths.CgroupRoot).ValueOr(new ContainerSet([]));
        return new ProcessCollector(files, paths, new FixedTimeProvider(ProcfsFixture.CapturedAt))
            .Read(Reading.Of(Kernel), containers, CancellationToken.None)
            .Should().BeOfType<Reading<ProcessSnapshot>.Available>().Subject.Value;
    }

    private static ProcessEntry Pid(ProcessSnapshot snapshot, int pid) =>
        snapshot.Top.Concat(snapshot.MntWalkers).First(p => p.Pid == pid);

    [Fact]
    [Critical]
    public void Each_entry_carries_owner_age_cpu_state_cwd_and_a_shown_command_line()
    {
        var snapshot = FromFixture();
        var server = Pid(snapshot, 1169);

        server.User.Should().Be("user");
        server.ParentPid.Should().Be(571);
        server.State.Should().Be('S');
        server.CpuSeconds.Should().Be(Reading.Of((9123 + 4169) / 100.0));
        var started = DateTimeOffset.FromUnixTimeSeconds(1_790_948_339).AddSeconds(1948 / 100.0);
        server.Age.Should().Be(Reading.Of(ProcfsFixture.CapturedAt - started), "proc(5): starttime is clock ticks after btime");
        server.Cwd.Should().Be(Reading.Of(ProcfsFixture.Links["proc/1169/cwd"]));
        server.CommandLine.Should().StartWith("/home/user/.vscode-server/bin/").And.Contain("bootstrap-fork").And.HaveLength(CommandLineText.ShownLength);
        server.HasTty.Should().BeTrue("its tty_nr is 34816 (a pts)");
    }

    [Fact]
    [Critical]
    public void Families_follow_the_catalogue_order_and_every_process_lands_in_one()
    {
        var all = FromFixtureAll();

        all.Single(p => p.Pid == 7203).Family.Should().Be("ai-agents", "Claude Code inside a VS Code extension is an agent first");
        all.Single(p => p.Pid == 5814).Family.Should().Be("ai-agents", "agy, Antigravity");
        all.Single(p => p.Pid == 6612).Family.Should().Be("language-servers", "Microsoft.CodeAnalysis.LanguageServer: a family of its own since E14 S3, so A11 can name it without the VS Code server");
        all.Single(p => p.Pid == 4137).Family.Should().Be("docker-desktop-proxy");
        all.Single(p => p.Pid == 7472).Family.Should().Be("node");
        all.Single(p => p.Pid == 1).Family.Should().Be(ProcessFamilies.Other);
        var snapshot = FromFixture();
        snapshot.Families.Sum(f => f.Count).Should().Be(snapshot.ProcessCount);
        snapshot.Families.Sum(f => f.HeldBytes).Should().Be(snapshot.HeldBytesTotal);
    }

    [Fact]
    [Critical]
    public void A_child_of_init_or_of_systemd_user_is_orphaned_and_one_of_a_shell_is_not()
    {
        using var tree = new SyntheticProcTree()
            .MemInfo(1000, 0)
            .Process(404, 1, "/user.slice/u.scope", 10, argv: "/usr/lib/systemd/systemd --user")
            .Process(500, 404, "/user.slice/u.scope", 20, argv: "/usr/bin/dotnet build-server")
            .Process(600, 700, "/user.slice/u.scope", 30, argv: "/usr/bin/node x.js")
            .Process(700, 1, "/user.slice/u.scope", 5, argv: "/bin/bash", tty: 34816);

        var entries = Collect(tree).Top;

        entries.Single(p => p.Pid == 500).Orphaned.Should().BeTrue("reparented to systemd --user");
        entries.Single(p => p.Pid == 404).Orphaned.Should().BeTrue("its parent is pid 1");
        entries.Single(p => p.Pid == 600).Orphaned.Should().BeFalse("its parent is a shell");
        entries.Single(p => p.Pid == 700).HasTty.Should().BeTrue();
    }

    /// <summary>Every counted process of the fixture, not only the top 30.</summary>
    private static IReadOnlyList<ProcessEntry> FromFixtureAll() => FromFixture().All;

    private static ProcessSnapshot Collect(SyntheticProcTree tree) =>
        new ProcessCollector(tree.Files, tree.Paths, new FixedTimeProvider())
            .Read(Reading.Of(Kernel), new ContainerSet([]), CancellationToken.None)
            .Should().BeOfType<Reading<ProcessSnapshot>.Available>().Subject.Value;
}
