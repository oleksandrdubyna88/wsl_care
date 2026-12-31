using FluentAssertions;

using WslCare.Core.Actions.WindowsTemp;
using WslCare.Core.Config;
using WslCare.Core.Hosting;

namespace WslCare.Core.Tests.Actions.WindowsTemp;

/// <summary>WR-T1: the pure rules — the <c>claude</c> guard, the root, the name patterns and the <c>temp.*</c> keys.</summary>
public sealed class TempRulesTests
{

    private static TempRootResult Resolve(string local, string temp, string profile = @"C:\Users\user") =>
        TempRoots.Resolve(new WindowsHostPaths(new WindowsEnvironment(profile, profile + @"\AppData\Roaming", local, @"C:\ProgramData", temp)));

    [Fact]
    [Critical]
    public void A_temp_path_naming_another_folder_refuses_the_run_with_the_reason()
    {
        Resolve(@"C:\Users\user\AppData\Local", @"C:\Users\user\AppData\Local\Temp\2").Should().BeOfType<TempRootResult.Refused>()
            .Which.Reason.Should().Contain("different folders");
    }

    [Theory]
    [Critical]
    [InlineData("coai-*", "coai-abc", true)]
    [InlineData("coai-*", "COAI-abc", true)]
    [InlineData("coai-*", "xcoai-abc", false)]
    [InlineData("stage-?", "stage-1", true)]
    [InlineData("stage-?", "stage-12", false)]
    [InlineData("*", "anything", true)]
    [InlineData("a*b*c", "aXXbYYc", true)]
    [InlineData("a*b*c", "aXXbYY", false)]
    public void A_pattern_matches_a_whole_name_ignoring_case(string pattern, string name, bool expected)
    {
        TempGlob.Matches(pattern, name).Should().Be(expected);
    }

    [Theory]
    [Additional]
    [InlineData("*")]
    [InlineData("cl*")]
    [InlineData("claud?")]
    [InlineData("claude")]
    [InlineData("test*")]
    [InlineData("testsToDelete-*")]
    [InlineData("testsToDelete-a*")]
    [InlineData("?estsToDelete-?y*")]
    [InlineData("tests*")]
    [InlineData("a*")]
    [InlineData("?o-*")]
    [InlineData("*-x")]
    [InlineData("c")]
    [InlineData("a/b")]
    [InlineData(@"a\b")]
    [InlineData("")]
    public void The_key_refuses_a_pattern_that_could_select_claude_the_test_sweep_or_a_path(string pattern)
    {
        new TextRule.TempGlobName().Problem(pattern).Should().NotBeEmpty();
    }
}
