using FluentAssertions;

using WslCare.Core.Agents;

namespace WslCare.Core.Tests.Agents;

/// <summary>
/// Plan §15r E9.S0: the catalogue's <c>archive</c> blocks — what moves of each agent, what never moves, and where the agent keeps
/// its own retention — and the layouts the one-time run of 2026-10-02 confirmed that the catalogue did not yet hold.
/// </summary>
public sealed class AgentArchiveCatalogueTests
{

    private static AgentEntry Agent(string id) => AgentCatalogue.Agents.Single(a => a.Id == id);

    /// <summary>Plan §15q H2: memory never moves for ANY agent, in any case, at any depth — whatever a block lists.</summary>
    [Theory]
    [Critical]
    [InlineData("projects/p/memory/notes.md")]
    [InlineData("projects/p/Memory")]
    [InlineData("MEMORY/x.jsonl")]
    public void Memory_is_never_moved_by_any_archive_block(string relative)
    {
        AgentCatalogue.Agents.Where(a => a.Archive is not null).Should().OnlyContain(a => AgentArchiveRules.IsNeverMoved(a.Archive!, relative));
    }

    [Theory]
    [Critical]
    [InlineData("claude-code", "settings.json")]
    [InlineData("claude-code", "settings.local.json")]
    [InlineData("claude-code", "plugins/x")]
    [InlineData("codex", "state_5.sqlite")]
    [InlineData("codex", "auth.json")]
    [InlineData("codex", "session_index.jsonl")]
    [InlineData("gemini-cli", "tmp/p/logs.json")]
    [InlineData("gemini-cli", "history/x")]
    [InlineData("antigravity", "presence/c1.lock")]
    [InlineData("antigravity", "conversation_summaries.db-wal")]
    [InlineData("antigravity", "implicit/x.pb")]
    public void The_archive_plans_never_moved_column_is_in_the_catalogue(string id, string relative)
    {
        AgentArchiveRules.IsNeverMoved(Agent(id).Archive!, relative).Should().BeTrue($"archive plan §3 says {relative} of {id} is never moved");
    }
}
