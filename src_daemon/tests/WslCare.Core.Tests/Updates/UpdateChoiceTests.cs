using System.Text;

using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Health;
using WslCare.Core.Thresholds;
using WslCare.Core.Updates;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Updates;

/// <summary>Which release is installed by itself and what the panel says of it; and what the two halves of the update must agree on.</summary>
public sealed class UpdateChoiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly UpdateRecord Broke = new(1, Now.AddDays(-2), "0.8.0", "0.9.0", UpdateRecord.RolledBack, "it was not healthy");

    public static TheoryData<string, int, UpdateRecord?, bool, Level> Decisions => new()
    {
        { "0.9.0", 25, null, true, Level.Ok },
        { "0.9.0", 23, null, false, Level.Ok },
        { "0.8.0", 25, null, false, Level.Ok },
        { "0.9.0", 25, Broke, false, Level.Warn },
        { "0.9.0", 25, Broke with { At = Now.AddDays(-8) }, true, Level.Ok },
        { "0.9.0", 25, Broke with { Outcome = UpdateRecord.Failed }, true, Level.Ok },
        { "0.9.1", 25, Broke, true, Level.Ok },
    };

    [Theory]
    [Critical]
    [MemberData(nameof(Decisions))]
    public void A_release_is_installed_when_it_is_newer_old_enough_and_did_not_fail_here_lately(string newest, int hoursOld, UpdateRecord? last, bool install, Level level)
    {
        var check = new UpdateCheck(new(0, 8, 0), Version.Parse(newest), Reading.Of(Now.AddHours(-hoursOld)));

        var decision = UpdateChoice.Decide(Reading.Of(check), Tuning.Default.Config, last, Now, byHand: false);

        (decision.Install?.ToString()).Should().Be(install ? newest : null, decision.Reason);
        UpdateVerdict.Evaluate(Reading.Of(check with { Automatic = decision }), Tuning.Default.Config).Level.Should().Be(level);
    }

    public static TheoryData<UpdateReport, Level, string> After => new()
    {
        { new(true, 24, null), Level.Ok, "0.8.0 → 0.9.0" },
        { new(true, 24, Broke), Level.Ok, "0.8.0 → 0.9.0" },
        { new(false, 24, null), Level.Warn, "0.8.0 → 0.9.0" },
        { new(true, 24, Broke with { At = Now.AddMinutes(1) }), Level.Warn, "0.8.0 → 0.9.0" },
        { new(true, 24, Broke with { At = Now.AddMinutes(1), Outcome = UpdateRecord.Installed }), Level.Ok, "0.9.0" },
    };

    /// <summary>The update starts after the full run whose verdict <c>status</c> shows.</summary>
    [Theory]
    [Critical]
    [MemberData(nameof(After))]
    public void Status_corrects_the_last_run_s_verdict_by_what_happened_since(UpdateReport report, Level level, string value)
    {
        var check = Reading.Of(new UpdateCheck(new(0, 8, 0), new(0, 9, 0), Reading.Of(Now.AddDays(-3))));
        var recorded = UpdateVerdict.Evaluate(check.Map(c => c with { Automatic = UpdateChoice.Decide(check, Tuning.Default.Config, null, Now, byHand: false) }), Tuning.Default.Config);

        UpdateVerdict.Since(recorded with { Basis = new(VerdictSource.FullRun, "x", Now, 0) }, report).Should().Match<Verdict>(v => v.Level == level && v.Value == value);
    }

    /// <summary>The installer and the daemon check a release with the same tool.</summary>
    [Fact]
    [Critical]
    public void The_pinned_github_cli_is_the_installer_s()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "install.sh")))
        {
            folder = folder.Parent;
        }

        File.ReadAllText(Path.Combine(folder.FullName, "install.sh")).Should().Contain(UpdateSource.GhVersion).And.Contain(UpdateSource.GhSha256X64).And.Contain(UpdateSource.GhSha256Arm64);
    }

    /// <summary>A copy that reaches into what it writes, and lengths that lie. Run it again when <see cref="Snappy"/> changes.</summary>
    [Theory]
    [Additional]
    [InlineData(new byte[] { 9, 8, 97, 98, 99, 9, 3 }, "abcabcabc")]
    [InlineData(new byte[] { 9, 8, 97, 98, 99, 9, 4 }, null)]
    [InlineData(new byte[] { 9, 40, 97, 98, 99 }, null)]
    [InlineData(new byte[] { 200, 1, 8, 97, 98, 99 }, null)]
    public void Snappy_reads_a_block_or_nothing(byte[] block, string? text) =>
        (Snappy.Decode(block, 100) is { } read ? Encoding.UTF8.GetString(read) : null).Should().Be(text);
}
