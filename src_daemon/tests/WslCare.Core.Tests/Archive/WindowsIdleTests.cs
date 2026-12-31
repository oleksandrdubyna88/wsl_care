using System.Text;

using FluentAssertions;

using WslCare.Core.Archive;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Mcp;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Archive;

/// <summary>
/// Plan §15r, the E9.S5 amendment (owner decision 2026-10-09): while Claude Code runs on Windows — or whether it runs cannot be told —
/// a Claude Code session whose files were ALL untouched for <c>archive.windowsIdleDays</c> may move; one touched within the window stays;
/// a file dated after this machine's clock by more than <c>archive.clockSkewMinutes</c> keeps it (which clock is wrong is not guessed);
/// the Restart Manager's answer still keeps a held one. The times are read fresh at every question.
/// </summary>
public sealed class WindowsIdleTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 9, 12, 0, 0, TimeSpan.Zero);
    private const string Under = "projects/p";

    private readonly string _root = Directory.CreateTempSubdirectory("wsl-care-idle-").FullName;
    private readonly ManualTimeProvider _clock = new(Now);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static EffectiveConfig Config(string archive = "") =>
        ConfigLoader.Load([
            (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults())),
            (new ConfigLayerFile(ConfigLayer.User, "user.json"), new FileReadResult.Content(Encoding.UTF8.GetBytes($$"""{ "archive": { {{archive}} } }"""))),
        ]).Config;

    /// <summary>A file of the unit, last written <paramref name="age"/> before now (a negative age is in the future).</summary>
    private string File(string name, TimeSpan age)
    {
        var path = Path.Combine(_root, Under, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, "a transcript");
        System.IO.File.SetLastWriteTimeUtc(path, (Now - age).UtcDateTime);
        return name;
    }

    private WindowsIdle Idle(string archive = "") => WindowsIdle.Of(Stat, Config(archive), _clock);

    /// <summary>The file system's answer, as the real one gives it: a time, missing, or unreadable.</summary>
    private static FileSizeResult Stat(string path) =>
        System.IO.File.Exists(path) ? new FileSizeResult.Measured(new FileInfo(path).Length, new DateTimeOffset(System.IO.File.GetLastWriteTimeUtc(path), TimeSpan.Zero)) : new FileSizeResult.Missing();

    private static InUseView ClaudeView(IRestartManager? restartManager = null) =>
        InUseWindows.View(restartManager ?? new GivenAnswers(new RmAnswer.Free()), new GivenTable([new WindowsProcessEntry(40, 4, "claude.exe")], string.Empty), TimeSpan.FromSeconds(5));

    private string Problem(InUseView view, params string[] names) =>
        Liveness.Problem(view, p => p, "claude-code", Path.Combine(_root, Under), $"{Under}/{names[0]}", names);

    /// <summary>The plan round's finding 1: ALL files must be idle — one recent file keeps a unit whose other files are old.</summary>
    [Fact]
    [Critical]
    public void One_recent_file_keeps_a_unit_whose_other_files_are_old()
    {
        var old = File("s1.jsonl", TimeSpan.FromDays(40));
        var recent = File("s1/subagents/a.jsonl", TimeSpan.FromDays(1));

        Problem(ClaudeView().WithIdle(Idle()), old, recent).Should().Contain("archive.windowsIdleDays");
    }
}
