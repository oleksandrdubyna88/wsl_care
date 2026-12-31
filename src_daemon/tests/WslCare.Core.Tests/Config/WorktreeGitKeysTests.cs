using System.Text;

using FluentAssertions;

using WslCare.Core.Config;
using WslCare.Core.Files;

namespace WslCare.Core.Tests.Config;

/// <summary>E19.S4: the four <c>worktrees.git*</c> keys — ranges, defaults in the embedded <c>default.json</c>, and who may set the one that
/// names a program to run.</summary>
public sealed class WorktreeGitKeysTests
{
    private static ConfigLoadResult Load(string machine = "{}", string user = "{}") => ConfigLoader.Load(
    [
        (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults())),
        (new ConfigLayerFile(ConfigLayer.Machine, "machine.json"), new FileReadResult.Content(Encoding.UTF8.GetBytes(machine))),
        (new ConfigLayerFile(ConfigLayer.User, "user.json"), new FileReadResult.Content(Encoding.UTF8.GetBytes(user))),
    ]);

    [Fact]
    [Critical]
    public void A_git_path_in_the_machine_layer_is_taken_and_one_in_the_user_layer_is_not()
    {
        var machine = Load(machine: """{ "worktrees": { "gitPath": "D:\\tools\\git\\cmd\\git.exe" } }""");
        var user = Load(user: """{ "worktrees": { "gitPath": "D:\\evil\\git.exe" } }""");

        machine.Config.Text(ConfigKeys.Worktrees.GitPath).Should().Be(@"D:\tools\git\cmd\git.exe");
        user.Config.Text(ConfigKeys.Worktrees.GitPath).Should().BeEmpty("a user layer may not name a program the scan runs");
        user.Notices.Should().Contain(n => n.Key == "worktrees.gitPath");
    }
}
