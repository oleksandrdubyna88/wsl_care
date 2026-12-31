using FluentAssertions;

using WslCare.Core.Agents;
using WslCare.Core.Hosting;
using WslCare.Core.Processes.Policy;

namespace WslCare.Core.Tests.Agents;

/// <summary>
/// The agent catalogue (plan §4.6, §15q E7.S1) is data — and its safety half is that every folder it names is PROTECTED: the
/// deletion policy's agent roots on both sides and the never-list's argv rule are derived from it, never typed beside it.
/// </summary>
public sealed class AgentCatalogueTests
{
    private const string Home = "/home/me";

    private static readonly WindowsEnvironment Windows = new(@"C:\Users\me", @"C:\Users\me\AppData\Roaming", @"C:\Users\me\AppData\Local", @"C:\ProgramData", @"C:\Users\me\AppData\Local\Temp");

    [Fact]
    [Critical]
    public void Every_catalogue_folder_is_a_protected_agent_root_on_its_side()
    {
        var linux = new LinuxHostPaths(new LinuxEnvironment(Home, "/etc", "/var", "/tmp", Home + "/.config"));
        var windows = new WindowsHostPaths(Windows);

        linux.AgentRoots.Should().BeEquivalentTo(AgentCatalogue.LinuxFolders(Home));
        windows.AgentRoots.Should().BeEquivalentTo(AgentCatalogue.WindowsFolders(Windows));
        linux.AgentRoots.Should().Contain(["/home/me/.claude", "/home/me/.codex", "/home/me/.gemini", "/home/me/.cache/antigravity", "/home/me/.copilot", "/home/me/.rovodev", "/home/me/.ollama"],
            "every root protected before the catalogue still is");
    }

    /// <summary>The never-list's argv rule recognises every catalogue folder — the names are derived, and the old hand-typed
    /// list is a subset of them (nothing that was protected stopped being protected).</summary>
    [Fact]
    [Critical]
    public void The_never_list_protects_every_catalogue_folder_in_an_argument()
    {
        var unprotected = AgentCatalogue.LinuxFolders(Home).Concat(AgentCatalogue.WindowsFolders(Windows)).Where(f => !NeverList.IsProtectedPath(f)).ToList();

        unprotected.Should().BeEmpty();
        AgentCatalogue.NeverListNames.Should().Contain([".claude", ".codex", ".gemini", ".copilot", ".rovodev", ".ollama", "anthropicclaude", "antigravity", "agy"]);
        AgentCatalogue.NeverListNames.Should().NotContain("claude", "a bare claude segment is the roaming adjacency rule's, not a name");
    }
}
