using FluentAssertions;

using WslCare.Core.Actions.UserCaches;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Actions;

/// <summary>
/// The user-scoped cleanups of E3.S2 — A8 (npm), A17 (pnpm / uv / pip), A12 (Playwright browsers + NuGet http-cache), A14
/// (editor server builds) — over a sandbox whose target user is <c>me</c>: every tool runs ONLY as that user through
/// <c>runuser</c> with a clean environment, a tool that is not installed is a SKIP, every folder is the TARGET user's, freed
/// bytes are measured, and a delete under a protected root is refused by the deletion policy.
/// </summary>
public sealed class UserCacheTests : IDisposable
{
    private readonly UserWorld _world = new("user-caches");

    public void Dispose() => _world.Dispose();

    // ---------- review S4: a tool's own configuration can move its cache into an agent folder ----------

    private UserCacheTests Asks(string tool, IReadOnlyList<string> arguments, string answer)
    {
        _world.Runner.Script(argv => TargetUserArgv.Parse(argv) is { } w && w.ExecutableName == tool && w.Arguments.SequenceEqual(arguments), RecordingCommandRunner.Exited(0, answer + "\n", string.Empty));
        return this;
    }

    [Fact]
    [Critical]
    public async Task S4_A17_does_not_run_a_tool_whose_configured_cache_is_in_an_agent_folder()
    {
        _world.File("/home/me/.codex/pip/wheels/y", 700);
        _world.Tool("pip3", "/usr/bin");
        Asks("pip3", ["cache", "dir"], "/home/me/.codex/pip");
        var action = new ToolCacheTrims();
        var context = _world.Context();
        var commands = _world.Commands(action, context);

        var run = await action.RunAsync(context, await action.PreviewAsync(context, commands, CancellationToken.None), commands, CancellationToken.None);

        _world.Wrapped.Should().NotContain("pip3 cache purge");
        run.Notes.Should().Contain(n => n.Contains("/home/me/.codex/pip", StringComparison.Ordinal) && n.Contains("AI agent folder", StringComparison.Ordinal));
    }

    /// <summary>E7.S2b/S2c review round (the gap): a tool's cache answer is checked against EVERY protected root — a ~/git and
    /// Claude's temp folder as much as an agent folder.</summary>
    [Theory]
    [Additional]
    [InlineData("/home/me/git/proj/.npm", "git folder")]
    [InlineData("/tmp/claude/npm", "Claude temp folder")]
    public async Task A_tools_cache_answer_inside_a_git_or_claude_temp_folder_is_refused(string cache, string what)
    {
        _world.File($"{cache}/_cacache/x", 10);
        _world.Tool("npm", "/usr/bin");
        Asks("npm", ["config", "get", "cache"], cache);
        var action = new NpmCacheClean();
        var context = _world.Context();

        var preview = await action.PreviewAsync(context, _world.Commands(action, context), CancellationToken.None);

        preview.Refusal.Should().Contain(cache).And.Contain(what);
    }

    // ---------- A12 ----------

    private void Playwright()
    {
        foreach (var browser in new[] { "chromium-1228", "chromium-1243", "chromium_headless_shell-1228", "ffmpeg-1011" })
        {
            _world.File($"/home/me/.cache/ms-playwright/{browser}/bin", 1000);
        }

        _world.Sandbox.Write("/home/me/.cache/ms-playwright/.links/aaaa", "/home/me/git/web/node_modules/playwright-core\n");
        _world.Sandbox.Write("/home/me/.cache/ms-playwright/.links/bbbb", "/tmp/gone/node_modules/playwright-core\n");
        _world.Sandbox.Write("/home/me/git/web/node_modules/playwright-core/browsers.json",
            """{ "browsers": [ { "name": "chromium", "revision": "1228" }, { "name": "chromium-headless-shell", "revision": "1228" }, { "name": "ffmpeg", "revision": "1011" } ] }""");
    }

    [Fact]
    [Additional]
    public async Task A12_removes_only_the_browsers_no_live_projects_browsers_json_references_and_a_stale_link_references_nothing()
    {
        Playwright();
        var action = new BrowserAndHttpCaches();
        var context = _world.Context(RunTrigger.Manual);
        var commands = _world.Commands(action, context);

        var preview = await action.PreviewAsync(context, commands, CancellationToken.None);
        var run = await action.RunAsync(context, preview, commands, CancellationToken.None);

        preview.Targets.Select(t => t.Name).Should().Equal("chromium-1243");
        run.Removed.Select(r => r.Name).Should().Equal("chromium-1243");
        run.FreedBytes.Should().Be(1000);
        Directory.Exists(_world.Sandbox.Paths.DistroPath("/home/me/.cache/ms-playwright/chromium-1243")).Should().BeFalse();
        Directory.Exists(_world.Sandbox.Paths.DistroPath("/home/me/.cache/ms-playwright/chromium-1228")).Should().BeTrue();
        action.Trigger(preview, context.Config).Fired.Should().BeFalse("A12 is a button only");
    }

    // ---------- A14 ----------

    private const string C1 = "1111111111111111111111111111111111111111";
    private const string C2 = "2222222222222222222222222222222222222222";
    private const string C3 = "3333333333333333333333333333333333333333";
    private const string C4 = "4444444444444444444444444444444444444444";

    private string Build(string relative, int daysAgo)
    {
        _world.File($"/home/me/.vscode-server/{relative}/node", 4000);
        var path = _world.Sandbox.Paths.DistroPath($"/home/me/.vscode-server/{relative}");
        Directory.SetLastWriteTimeUtc(path, FixedTimeProvider.DefaultNow.AddDays(-daysAgo).UtcDateTime);
        return path;
    }

    [Fact]
    [Critical]
    public async Task A14_keeps_the_newest_two_builds_and_every_build_in_use_and_removes_the_rest_with_the_obsolete_extensions()
    {
        Build($"bin/{C1}", 1);
        Build($"cli/servers/Stable-{C2}", 2);
        var old = Build($"bin/{C3}", 30);
        Build($"bin/{C4}", 40);
        _world.File("/home/me/.vscode-server/extensions/pub.ext-1.0.0/package.json", 600);
        _world.File("/home/me/.vscode-server/extensions/pub.ext-2.0.0/package.json", 600);
        _world.Sandbox.Write("/home/me/.vscode-server/extensions/.obsolete", """{ "pub.ext-1.0.0": true, "../../git": true, "pub.ext-2.0.0": false }""");
        _world.Processes.Add(UserWorld.Process(77, $"/home/me/.vscode-server/bin/{C4}/node out/server-main.js"));
        var action = new EditorServerCleanup();
        var context = _world.Context();
        var commands = _world.Commands(action, context);

        var preview = await action.PreviewAsync(context, commands, CancellationToken.None);
        var run = await action.RunAsync(context, preview, commands, CancellationToken.None);

        preview.Targets.Select(t => t.Name).Should().BeEquivalentTo([$".vscode-server/{C3}", ".vscode-server/extensions/pub.ext-1.0.0"], "C1 and C2 are the newest two, C4 is in use, the traversal key is not a plain name");
        run.Removed.Should().HaveCount(2);
        run.FreedBytes.Should().Be(4600);
        Directory.Exists(old).Should().BeFalse();
        Directory.Exists(_world.Sandbox.Paths.DistroPath($"/home/me/.vscode-server/bin/{C4}")).Should().BeTrue();
        action.Trigger(preview, context.Config).Fired.Should().BeTrue();
    }
}
