using FluentAssertions;

namespace WslCare.Scenarios;

/// <summary>
/// The golden JSON the extension's client tests replay (plan §15f #10, §15g m7) is the BUILT CLI's answer at THIS commit:
/// a renamed field, a changed figure, a new member — any of them makes the checked-in <c>contracts/golden/head/*.json</c>
/// stale, and this fails naming the file and the first differing line. Regenerate with
/// <c>WSL_CARE_WRITE_GOLDENS=1 ./WslCare.Scenarios --filter-class "*GoldenContractTests"</c> on Linux (WSL), then review
/// the diff like any other change of the contract.
/// </summary>
public sealed class GoldenContractTests
{
    private const string LinuxOnly = "the goldens are the Linux binary's answers over the captured procfs tree; the Windows binary answers for the host side";

    [Fact]
    [Critical]
    public async Task The_checked_in_goldens_are_what_the_built_cli_answers_at_this_commit_and_every_normalisation_rule_still_matches()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), LinuxOnly);
        var (files, matched) = await GoldenContracts.ProduceAsync();

        if (Environment.GetEnvironmentVariable(GoldenContracts.WriteVariable) == "1")
        {
            Directory.CreateDirectory(GoldenContracts.HeadDirectory);
            foreach (var (file, text) in files)
            {
                await File.WriteAllTextAsync(Path.Combine(GoldenContracts.HeadDirectory, file), text, TestContext.Current.CancellationToken);
            }
        }

        foreach (var (file, text) in files)
        {
            var path = Path.Combine(GoldenContracts.HeadDirectory, file);
            File.Exists(path).Should().BeTrue($"{path} is checked in (regenerate with {GoldenContracts.WriteVariable}=1)");
            var checkedIn = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            (checkedIn == text).Should().BeTrue(
                $"contracts/golden/head/{file} must be what the CLI answers at this commit — {GoldenContracts.FirstDifference(checkedIn, text)}; regenerate with {GoldenContracts.WriteVariable}=1 and review the diff");
        }

        // The companion: a rule that matches nothing is a rule nobody can review against the answers any more.
        matched.Should().Contain(GoldenContracts.AllRuleNames, "every rule of the normalisation list still names a value the CLI answers");
    }
}
