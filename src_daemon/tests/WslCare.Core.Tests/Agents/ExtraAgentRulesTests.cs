using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Agents;
using WslCare.Core.Files;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Agents;

/// <summary>
/// The FILESYSTEM rules of a manual agent's data folder (plan §15q R2.1), judged at <c>config set</c> and again at every root
/// read: strictly inside the home's real path, on the home's filesystem, and not equal to, inside or containing <c>~/git</c>,
/// a catalogue agent's folder, any folder a cleanup action cleans (review M8) or the product's own folders (review M9).
/// </summary>
public sealed class ExtraAgentRulesTests : IDisposable
{
    private readonly LinuxSandbox _sandbox = new("extra-rules");

    public void Dispose() => _sandbox.Dispose();

    private ExtraJudgement Judge(string folder, IFileSystem? files = null)
    {
        var agent = new ExtraAgent("/home/me/.local/bin/mycli", ExtraAgentShape.Wsl, "mycli", [folder], string.Empty);
        return ExtraAgentRules.Judge(_sandbox.Paths, files ?? _sandbox.Files, [agent], ExtraAgentRules.CleanupRoots(ActionRegistry.Product, _sandbox.Paths.Home, _sandbox.Paths.Rules)).Single();
    }

    private void Folder(string distroPath) => Directory.CreateDirectory(_sandbox.Paths.DistroPath(distroPath));

    [Theory]
    [Additional]
    [InlineData("/data/mycli", "is not inside the home")]
    [InlineData("/home/me", "is not inside the home")]
    [InlineData("/home/me/git/project", "~/git")]
    [InlineData("/home/me/.claude", "Claude Code's folder ~/.claude (already tracked)")]
    [InlineData("/home/me/.claude/projects", "Claude Code's folder ~/.claude (already tracked)")]
    [InlineData("/home/me/.npm", "A8's cleanup folder ~/.npm")]
    [InlineData("/home/me/.cache/ms-playwright/chromium-1", "A12's cleanup folder ~/.cache/ms-playwright")]
    [InlineData("/home/me/.cache", "Antigravity's folder ~/.cache/antigravity")]
    [InlineData("/home/me/.local/share/pnpm/store/v3", "A17's cleanup folder ~/.local/share/pnpm/store")]
    [InlineData("/home/me/.vscode-server", "A14's cleanup folder ~/.vscode-server")]
    [InlineData("/home/me/.config/wsl-care", "wsl-care's own folder")]
    [InlineData("/home/me/.config", "wsl-care's own folder")]
    public void A_folder_that_leaves_the_home_or_overlaps_a_protected_or_cleaned_folder_is_refused_naming_whose(string folder, string whose)
    {
        Folder(folder);

        Judge(folder).Refusal.Should().Contain(folder).And.Contain(whose);
    }
}
