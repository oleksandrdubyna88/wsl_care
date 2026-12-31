using FluentAssertions;

using WslCare.Core.Files;
using WslCare.Core.Worktrees;

namespace WslCare.Core.Tests.Worktrees;

/// <summary>
/// E19.S3 (PLAN_disk_hygiene_windows.md §3.3 "Build output", E19 stories §3 decision 11, and the M6 census of 321 real worktrees): a
/// <c>bin</c>/<c>obj</c> is build output only when EVERY file in it is a build artifact — by its extension, never by a glob — and none was
/// written more than <c>worktrees.artifactSkewMinutes</c> after the build's newest compiled output; a name is no proof of regenerability.
/// <c>node_modules</c> is exempt. Pure over a list of files.
/// </summary>
public sealed class BuildOutputRuleTests
{
    private static readonly DateTimeOffset Built = new(2026, 10, 14, 9, 0, 0, TimeSpan.Zero);

    private const string Bin = @"C:\w\wt\bin";

    private static readonly WorktreeSettings Settings = WorktreeWorld.DefaultSettings();

    private static TreeFile F(string relative, int minutesAfterBuild = 0, string root = Bin) =>
        new($@"{root}\{relative}", 100, Built.AddMinutes(minutesAfterBuild));

    private static TreeFile[] Build() => [F(@"Debug\net10.0\App.dll"), F(@"Debug\net10.0\App.pdb"), F(@"Debug\net10.0\App.deps.json"), F(@"Debug\net10.0\App.runtimeconfig.json")];

    private static string Retention(string name, params TreeFile[] files) =>
        BuildOutputRule.Retention(name, name == "obj" ? @"C:\w\wt\obj" : Bin, files, Settings);

    [Theory]
    [Critical]
    [InlineData("data.db")]
    [InlineData("data.sqlite")]
    [InlineData("data.sqlite3")]
    [InlineData("data.db-wal")]
    [InlineData("data.db-shm")]
    [InlineData("data.mdf")]
    [InlineData("data.ldf")]
    [InlineData("cert.pfx")]
    [InlineData("signing.key")]
    [InlineData("cert.pem")]
    [InlineData(".env")]
    [InlineData(".env.local")]
    [InlineData("DATA.DB")]
    [InlineData(".ENV")]
    public void A_database_a_key_or_an_env_file_is_never_an_artifact_whatever_its_folder_or_time(string name)
    {
        var reason = Retention("bin", [.. Build(), F($@"Debug\net10.0\{name}")]);

        reason.Should().Contain(name, "the file is named");
    }

    [Theory]
    [Additional]
    [InlineData("run.log")]
    [InlineData("results.out")]
    [InlineData("notes.md")]
    [InlineData("seed.sql")]
    [InlineData("events.jsonl")]
    [InlineData("x.ndjson")]
    [InlineData("blob.dat")]
    [InlineData("x.golden")]
    [InlineData("x.diag")]
    [InlineData("x.current")]
    [InlineData("x.stat")]
    [InlineData("x.procs")]
    [InlineData("x.unheard-of")]
    public void An_extension_the_measurement_did_not_find_in_a_build_retains_the_candidate_naming_the_file(string name)
    {
        var reason = Retention("bin", [.. Build(), F($@"Debug\net10.0\{name}")]);

        reason.Should().Contain(name).And.Contain("not a build artifact");
    }

    [Theory]
    [Additional]
    [InlineData(0, false)]
    [InlineData(9, false)]
    [InlineData(10, false)]
    [InlineData(11, true)]
    [InlineData(600, true)]
    public void The_skew_is_more_than_the_configured_minutes_after_the_newest_compiled_output(int minutes, bool retained)
    {
        var reason = Retention("bin", [.. Build(), F(@"Debug\net10.0\settings.json", minutes)]);

        (reason.Length > 0).Should().Be(retained, reason);
    }
}
