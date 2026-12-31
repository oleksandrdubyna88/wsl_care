using FluentAssertions;

using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Health;

/// <summary>Whether a newer daemon release is published (#257): the highest number wins, and a check that failed is never "up to
/// date".</summary>
public sealed class DaemonUpdatesTests
{
    private static string Listed(params string[] tags) => $"[{string.Join(",", tags.Select(t => t.Split(' ')).Select(t =>
        $$"""{ "tag_name": "{{t[0]}}", "draft": {{(t.Contains("draft") ? "true" : "false")}}, "prerelease": {{(t.Contains("pre") ? "true" : "false")}}, "published_at": "2026-12-31T11:03:00Z" }"""))}]";

    private static async Task<(Verdict Verdict, int Requests)> AskAsync(string installed, int exitCode, string answer, bool check = true)
    {
        var config = Tuning.Default.Config;
        if (!check)
        {
            using var sandbox = new SandboxHost("daemon-updates");
            sandbox.WriteMachineConfig("""{ "update": { "check": false } }""");
            config = ConfigLoader.Load(sandbox.Paths, sandbox.Files).Config;
        }

        using var tuned = Tuning.Use(config);
        var runner = new RecordingCommandRunner().Script(DaemonUpdates.Releases.Argv, exitCode, answer, exitCode == 0 ? "" : "curl: (22) 403");
        var read = await DaemonUpdates.AskAsync(runner, installed, CancellationToken.None);
        return (UpdateVerdict.Evaluate(read, config), runner.Requests.Count);
    }

    public static TheoryData<string, int, string, Level, string> Answers => new()
    {
        { "0.9.0+abc", 0, Listed("daemon-v0.9.0", "extension-v1.2.0", "daemon-v0.10.0"), Level.Warn, "0.9.0 → 0.10.0" },
        { "0.9.0", 0, Listed("daemon-v0.9.0", "daemon-v0.10.0 draft", "daemon-v0.11.0 pre", "daemon-v0.12.0-rc.1"), Level.Ok, "0.9.0" },
        { "0.9.1", 0, Listed("daemon-v0.9.0"), Level.Ok, "0.9.1" },
        { "0.9.0", 0, "{ broken", Level.Unknown, "" },
        { "0.9.0", 0, """[{ "name": "no tag" }]""", Level.Unknown, "" },
        { "0.9.0", 0, Listed("extension-v1.2.0"), Level.Unknown, "" },
        { "0.9.0", 22, "", Level.Unknown, "" },
    };

    [Theory]
    [Critical]
    [MemberData(nameof(Answers))]
    public async Task Only_a_higher_published_release_warns_and_a_failed_answer_is_unknown(string installed, int exitCode, string answer, Level level, string value)
    {
        var (verdict, _) = await AskAsync(installed, exitCode, answer);

        verdict.Should().Match<Verdict>(v => v.Level == level && v.Value == value && v.Reason.Length > 0, verdict.Reason);
    }

    /// <summary>Run it again when <see cref="DaemonUpdates.AskAsync"/> changes.</summary>
    [Fact]
    [Additional]
    public async Task Nothing_is_asked_when_the_check_is_off_or_the_build_has_no_release_version()
    {
        var off = await AskAsync("0.9.0", 0, Listed("daemon-v0.10.0"), check: false);
        var unstamped = await AskAsync(ProductVersion.Unstamped, 0, Listed("daemon-v0.10.0"));

        off.Requests.Should().Be(0);
        off.Verdict.Should().Match<Verdict>(v => v.Level == Level.Ok && v.Value == "off");
        unstamped.Requests.Should().Be(0);
        unstamped.Verdict.Level.Should().Be(Level.Unknown);
    }
}
