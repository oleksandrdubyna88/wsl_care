using System.Text;

using FluentAssertions;

using WslCare.Core.Archive;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Archive;

/// <summary>
/// Plan §15r D2.1–D2.2, D10 (E9.S1) — the archive's selection over the distro's layout in a sandbox (every leg): one session is one
/// unit under the month of its newest file, companions included; due at the effective age, oldest first; kept in place — with its
/// rule — when open, when Claude Code works in its project, when a database's <c>-wal</c> exists, when a name cannot be held on
/// NTFS, when it names what never moves, when not every file of it was seen. Never selected: what the layout does not name.
/// </summary>
public sealed partial class SelectionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);

    private readonly LinuxSandbox _sandbox = new("archive-selection");

    public void Dispose() => _sandbox.Dispose();

    private static (ConfigLayerFile, FileReadResult) Defaults() => (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults()));

    private static EffectiveConfig Config(string user = "{}") =>
        ConfigLoader.Load([Defaults(), (new ConfigLayerFile(ConfigLayer.Machine, "/etc/wsl-care/config.json"), new FileReadResult.Missing()), (new ConfigLayerFile(ConfigLayer.User, "user.json"), new FileReadResult.Content(Encoding.UTF8.GetBytes(user)))]).Config;

    private string File(string distro, DateTimeOffset written, int bytes = 10)
    {
        var path = _sandbox.Sized(distro, bytes, written);
        return path;
    }

    private SelectionInput Input(EffectiveConfig? config = null, InUseView? inUse = null, TimeZoneInfo? zone = null, IReadOnlyDictionary<string, string>? environment = null) =>
        new(_sandbox.Paths, _sandbox.Files, config ?? Config(), Now, zone ?? TimeZoneInfo.Utc, inUse ?? InUseView.Complete(new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.OrdinalIgnoreCase)), name => environment?.GetValueOrDefault(name));

    private AgentSelection Claude(SelectionInput? input = null) => Selection.Select(input ?? Input()).Single(s => s.Entry.Id == "claude-code");

    private AgentSelection Antigravity() => Selection.Select(Input()).Single(s => s.Entry.Id == "antigravity");

    private static DateTimeOffset DaysAgo(double days) => Now.AddDays(-days);

    [Fact]
    [Critical]
    public void A_session_moves_as_one_unit_under_the_month_of_its_newest_file()
    {
        File("/home/me/.claude/projects/p/s1.jsonl", new DateTimeOffset(2026, 8, 31, 22, 0, 0, TimeSpan.Zero));
        File("/home/me/.claude/projects/p/s1/subagents/agent-a.jsonl", new DateTimeOffset(2026, 8, 31, 23, 30, 0, TimeSpan.Zero));
        File("/home/me/.claude/file-history/s1/v1", new DateTimeOffset(2026, 8, 30, 0, 0, 0, TimeSpan.Zero));

        var unit = Claude().Due.Should().ContainSingle().Subject;

        unit.Key.Should().Be("projects/p/s1.jsonl");
        unit.Files.Select(f => f.Relative).Should().BeEquivalentTo(["projects/p/s1.jsonl", "projects/p/s1/subagents/agent-a.jsonl", "file-history/s1/v1"]);
        unit.NewestWriteUtc.Should().Be(new DateTimeOffset(2026, 8, 31, 23, 30, 0, TimeSpan.Zero));
        unit.Month.Should().Be("2026/08");
    }

    [Fact]
    [Critical]
    public void A_companion_younger_than_the_limit_keeps_the_whole_session()
    {
        File("/home/me/.claude/projects/p/s1.jsonl", DaysAgo(40));
        File("/home/me/.claude/projects/p/s1/subagents/agent-a.jsonl", DaysAgo(2));

        var claude = Claude();

        claude.Due.Should().BeEmpty("the newest file of the session is 2 days old");
        claude.Younger.Should().Be(1);
    }

    /// <summary>Plan §15q H2: a session named <c>memory.jsonl</c> names the companion <c>projects/p/memory</c> — the agent's memory —
    /// so the WHOLE session stays; and a memory folder at the project level is never even listed.</summary>
    [Fact]
    [Critical]
    public void A_session_named_memory_is_refused_whole_and_memory_is_never_selected()
    {
        File("/home/me/.claude/projects/p/memory.jsonl", DaysAgo(40));
        File("/home/me/.claude/projects/p/memory/MEMORY.md", DaysAgo(40));
        File("/home/me/.claude/projects/memory/x.jsonl", DaysAgo(40));

        var claude = Claude();

        claude.Due.Should().BeEmpty();
        claude.Skipped.Should().ContainSingle().Which.Should().Match<UnitFound>(u => u.Key == "projects/p/memory.jsonl" && u.SkipRule == SkipRule.NeverMoved);
        claude.Skipped.SelectMany(u => u.Files).Should().NotContain(f => f.Relative.Contains("MEMORY", StringComparison.Ordinal));
    }

    [Fact]
    [Critical]
    public void A_file_held_open_keeps_its_whole_session_at_the_source()
    {
        File("/home/me/.claude/projects/p/s1.jsonl", DaysAgo(40));
        File("/home/me/.claude/projects/p/s1/tool-results/t.txt", DaysAgo(40));
        var open = InUseView.Complete(new HashSet<string>(["/home/me/.claude/projects/p/s1/tool-results/t.txt"], StringComparer.Ordinal), new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Claude(Input(inUse: open)).Skipped.Should().ContainSingle().Which.SkipRule.Should().Be(SkipRule.InUse);
    }

    [Fact]
    [Critical]
    public void An_antigravity_conversation_moves_with_its_sidecars_and_stays_while_its_wal_exists()
    {
        File("/home/me/.gemini/antigravity-cli/conversations/c1.db", DaysAgo(40));
        File("/home/me/.gemini/antigravity-cli/conversations/c1.db-shm", DaysAgo(40));
        File("/home/me/.gemini/antigravity-cli/brain/c1/plan.md", DaysAgo(40));
        File("/home/me/.gemini/antigravity-cli/conversations/c2.db", DaysAgo(40));
        File("/home/me/.gemini/antigravity-cli/conversations/c2.db-wal", DaysAgo(40));

        var antigravity = Antigravity();

        antigravity.Due.Single(u => u.Key == "conversations/c1.db").Files.Select(f => f.Relative)
            .Should().BeEquivalentTo(["conversations/c1.db", "conversations/c1.db-shm", "brain/c1/plan.md"]);
        antigravity.Skipped.Should().ContainSingle().Which.Should().Match<UnitFound>(u => u.Key == "conversations/c2.db" && u.SkipRule == SkipRule.MayBeOpen);
    }

    [Fact]
    [Critical]
    public void Only_the_agents_of_archive_agents_are_selected()
    {
        File("/home/me/.claude/projects/p/s1.jsonl", DaysAgo(40));
        File("/home/me/.codex/sessions/2026/08/01/rollout-1.jsonl", DaysAgo(40));

        var selected = Selection.Select(Input(Config("""{ "archive": { "agents": ["codex"] } }""")));

        selected.Should().ContainSingle().Which.Entry.Id.Should().Be("codex");
        selected[0].Due.Should().ContainSingle();
    }
}
