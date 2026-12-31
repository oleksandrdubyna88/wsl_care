using System.Text;

using FluentAssertions;

using WslCare.Core.Archive;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Archive;

/// <summary>
/// The E9.S1 review round (plan §15r *E9.S1 review round*), the selection's half: a session whose id is empty or a dot name never
/// expands its companions to the folder around it (security M1); an open-file scan that was cut or never ran keeps every due
/// unit (correctness M1); Claude Code's sessions are read only where its retention is read (M2); a companion FILE that cannot be
/// read keeps its unit (m2); a whole session under its quarantine names is counted (m3); memory is never selected even by a glob
/// that reaches it, manual agents included (m5); the agent's own retention is a closed answer (m8); the listing has only the
/// time it was given, companions included (m1).
/// </summary>
public sealed class SelectionS1ReviewTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);

    private readonly LinuxSandbox _sandbox = new("selection-s1-review");

    public void Dispose() => _sandbox.Dispose();

    private static (ConfigLayerFile, FileReadResult) Defaults() => (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults()));

    private static EffectiveConfig Config(string user = "{}") =>
        ConfigLoader.Load([Defaults(), (new ConfigLayerFile(ConfigLayer.Machine, "/etc/wsl-care/config.json"), new FileReadResult.Missing()), (new ConfigLayerFile(ConfigLayer.User, "user.json"), new FileReadResult.Content(Encoding.UTF8.GetBytes(user)))]).Config;

    private void File(string distro, int days = 40) => _sandbox.Sized(distro, 10, Now.AddDays(-days));

    private SelectionInput Input(EffectiveConfig? config = null, InUseView? inUse = null, IFileSystem? files = null, Func<string, string?>? environment = null) =>
        new(_sandbox.Paths, files ?? _sandbox.Files, config ?? Config(), Now, TimeZoneInfo.Utc, inUse ?? InUseView.Complete(new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.OrdinalIgnoreCase)), environment ?? (_ => null));

    private static AgentSelection Of(IReadOnlyList<AgentSelection> selected, string id) => selected.Single(s => s.Entry.Id == id);

    /// <summary>Security M1: <c>.jsonl</c> matches <c>*.jsonl</c>, and its id is empty — <c>{dir}/{id}</c> would be the project folder
    /// and <c>file-history/{id}</c> all of file-history; <c>..jsonl</c>'s id is <c>.</c>, <c>...jsonl</c>'s <c>..</c> (the agent's
    /// folder itself). Refused by name; nothing outside them is ever listed as theirs.</summary>
    [Fact]
    [Critical]
    public void A_session_whose_id_is_empty_or_a_dot_name_is_refused_and_its_companions_are_never_listed()
    {
        File("/home/me/.claude/projects/p/.jsonl");
        File("/home/me/.claude/projects/p/..jsonl");
        File("/home/me/.claude/projects/p/...jsonl");
        File("/home/me/.claude/.credentials.json");
        File("/home/me/.claude/projects/p/other/x.txt");
        File("/home/me/.gemini/antigravity-cli/conversations/.db");
        File("/home/me/.gemini/antigravity-cli/brain/other/b.md");

        var selected = Selection.Select(Input());
        var claude = Of(selected, "claude-code");
        var antigravity = Of(selected, "antigravity");

        claude.Due.Should().BeEmpty();
        claude.Skipped.Should().HaveCount(3).And.OnlyContain(u => u.SkipRule == SkipRule.Name);
        claude.Skipped.SelectMany(u => u.Files).Should().OnlyContain(f => f.Relative == "projects/p/.jsonl" || f.Relative == "projects/p/..jsonl" || f.Relative == "projects/p/...jsonl");
        antigravity.Due.Should().BeEmpty();
        antigravity.Skipped.SelectMany(u => u.Files).Should().ContainSingle().Which.Relative.Should().Be("conversations/.db");
    }

    /// <summary>Correctness M1: a cut open-file scan, or one that never ran (Windows until E9.S5), saw nothing of what it did not
    /// reach — every due unit is kept, by the in-use rule, with the reason.</summary>
    [Theory]
    [Critical]
    [InlineData(true)]
    [InlineData(false)]
    public void An_open_file_scan_that_was_cut_or_never_ran_keeps_every_due_unit(bool cut)
    {
        File("/home/me/.claude/projects/p/s1.jsonl");
        var none = new HashSet<string>(StringComparer.Ordinal);
        var view = cut ? InUseView.Cut(none, new HashSet<string>(StringComparer.OrdinalIgnoreCase), "the open-file scan stopped at its 20 s ceiling") : InUseView.NotChecked("not on Windows yet");

        var claude = Of(Selection.Select(Input(inUse: view)), "claude-code");

        claude.Due.Should().BeEmpty();
        claude.Skipped.Should().ContainSingle().Which.Should().Match<UnitFound>(u => u.SkipRule == SkipRule.InUse && u.Skip.Contains(cut ? "cut" : "not checked"));
    }

    /// <summary>Correctness m1: a companion folder is walked with the time the listing has LEFT — out of time, its session is not
    /// whole, never listed as if it were.</summary>
    [Fact]
    [Critical]
    public void A_companion_walk_has_only_the_time_left()
    {
        File("/home/me/.claude/projects/p/s1.jsonl");
        File("/home/me/.claude/projects/p/s1/subagents/a.jsonl");

        var claude = Of(Selection.Select(Input() with { TimeLeft = static () => TimeSpan.FromTicks(1) }), "claude-code");

        claude.Due.Should().BeEmpty();
        claude.Skipped.Should().ContainSingle().Which.SkipRule.Should().Be(SkipRule.NotWhole);
    }
}
