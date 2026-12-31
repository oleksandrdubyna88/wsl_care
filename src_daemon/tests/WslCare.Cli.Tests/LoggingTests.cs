using FluentAssertions;

using WslCare.Cli.Logging;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// The family logging rule's measurable half: escapes on a redirected writer (control included),
/// a file per run that segments at UTC midnight, and retention that deletes only expired day
/// folders — through the file-system seam.
/// </summary>
public sealed class LoggingTests
{

    [Fact]
    [Critical]
    public void Retention_selects_only_expired_day_folders_and_never_today()
    {
        var today = new DateOnly(2026, 10, 2);
        var folders = new[] { "2026-10-02", "2026-09-19", "2026-09-18", "2026-09-17", "2026-07-01", "not-a-date" };

        LogRetention.FoldersToPrune(folders, today, retainDays: 14).Should().Equal("2026-09-17", "2026-07-01");
        LogRetention.FoldersToPrune(["2000-01-01"], today, retainDays: 0).Should().BeEmpty("0 disables the sweep");
    }

    // Retro gate over PR #4 (consultant): the class promises "housekeeping never stops a start", but a log root that could not
    // be LISTED threw out of the prune — and the logger starts outside Main's catch, so every verb died with a crash dump.
    [Fact]
    [Additional]
    public void Retention_over_a_log_root_that_cannot_be_listed_reports_it_and_never_throws()
    {
        using var sandbox = new SandboxHost("retention-unlistable");
        var logRoot = sandbox.Paths.LogDirectory;
        Directory.CreateDirectory(logRoot);

        var prune = () => LogRetention.Prune(new UnlistableFileSystem(sandbox.Files), logRoot, new DateOnly(2026, 10, 2), 14);

        var report = prune.Should().NotThrow().Subject;
        report.Failed.Should().ContainSingle().Which.Should().Contain(logRoot).And.Contain("denied");
        report.Deleted.Should().BeEmpty();
    }

    private sealed class UnlistableFileSystem(WslCare.Core.Files.IFileSystem inner) : DelegatingFileSystem(inner)
    {
        public override IReadOnlyList<string> ListDirectories(string path) => throw new UnauthorizedAccessException($"access to {path} is denied");
    }
}
