using FluentAssertions;

using WslCare.Core.Archive;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Archive;

/// <summary>
/// Plan §15r D2.2 (E9.S1) — the open-file scan over a <c>/proc</c> in a sandbox: each process's <c>fd/*</c> read as links (never
/// followed — the targets here do not even exist), and a Claude Code process's <c>cwd</c> named as its project folder; and the
/// selection's own syscalls: no session file opened (inotify, Linux).
/// </summary>
public sealed class InUseTests : IDisposable
{
    private const string LinuxOnly = "symbolic links in a sandboxed /proc and inotify are the Linux kernel's: the Linux legs";

    private readonly LinuxSandbox _sandbox = new("archive-in-use");

    public void Dispose() => _sandbox.Dispose();

    private void Process(int pid, string cmdline, string cwd, params string[] open)
    {
        _sandbox.Write($"/proc/{pid}/cmdline", cmdline);
        var fd = _sandbox.Paths.DistroPath($"/proc/{pid}/fd");
        Directory.CreateDirectory(fd);
        for (var i = 0; i < open.Length; i++)
        {
            File.CreateSymbolicLink(Path.Combine(fd, (i + 3).ToString(System.Globalization.CultureInfo.InvariantCulture)), open[i]);
        }

        File.CreateSymbolicLink(_sandbox.Paths.DistroPath($"/proc/{pid}/cwd"), cwd);
    }

    [Fact]
    [Critical]
    public void The_scan_reads_the_open_files_and_the_projects_claude_code_works_in()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), LinuxOnly);
        Process(42, "claude\0--resume\0", "/home/me/git/x", "/home/me/.claude/projects/p/s1.jsonl", "socket:[123]");
        Process(43, "bash\0", "/home/me/git/y", "/home/me/notes.txt");

        var seen = InUse.Scan(_sandbox.Paths, _sandbox.Files, CancellationToken.None, UncheckedWindowsSide.NotWindows);

        seen.State.Should().Be(InUseState.Complete);
        seen.OpenFiles.Should().Contain(["/home/me/.claude/projects/p/s1.jsonl", "/home/me/notes.txt"]);
        seen.ClaudeProjects.Should().Equal("-home-me-git-x");
        seen.Note.Should().BeEmpty();
    }
}
