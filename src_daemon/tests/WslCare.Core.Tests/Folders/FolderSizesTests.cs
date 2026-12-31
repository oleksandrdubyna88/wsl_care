using FluentAssertions;

using WslCare.Core.Collect;
using WslCare.Core.Collectors;
using WslCare.Core.Folders;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Folders;

/// <summary>The daily folder walk (#219): each folder is read once, and a cut walk is a lower bound.</summary>
public sealed class FolderSizesTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly LinuxSandbox _sandbox = new("folder-sizes");

    public void Dispose() => _sandbox.Dispose();

    [Fact]
    [Critical]
    public async Task The_worktrees_are_measured_once_with_their_build_output_as_a_part_and_all_build_output_is_still_judged()
    {
        var git = _sandbox.Paths.Home + "/git/";
        foreach (var (file, bytes) in new[] { ("repo/bin/a.dll", 100), ("repo/src/a.cs", 7), ("repo/_wt/obj/b.dll", 1000), ("_wt/one/bin/c.dll", 20), ("_wt/one/src/c.cs", 3), ("_wt/one/node_modules/x/bin/x.js", 5) })
        {
            var path = Path.GetFullPath(git + file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, new string('x', bytes), TestContext.Current.CancellationToken);
        }

        var sample = await new FolderSizes(_sandbox.Files, new RecordingCommandRunner(), new FixedTimeProvider(Now)).MeasureAsync(_sandbox.Paths, TestContext.Current.CancellationToken);

        sample.Find(FolderSizes.Worktrees).Should().Match<FolderSize>(f => f.Bytes == 28 && f.BuildBytes == 20, "a tool's own bin in node_modules is no build output");
        sample.Find(FolderSizes.BuildOutput).Should().Match<FolderSize>(f => f.Bytes == 1100 && f.BuildBytes == null, "only the worktrees folder itself is left out, not another one of its name");
        FolderSizes.AllBuildOutput(sample).ValueOr(null!).Bytes.Should().Be(1120);
    }

    [Theory]
    [Critical]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void A_cut_walk_has_no_growth_and_makes_all_build_output_a_lower_bound(bool before, bool now, bool grew)
    {
        static FolderSizesSample Sample(long bytes, bool complete) => new(Now, [new(FolderSizes.BuildOutput, "/g", 1, 1, true, string.Empty), new(FolderSizes.Worktrees, "/g/_wt", bytes, 1, complete, string.Empty) { BuildBytes = 5 }]);
        var newest = Sample(50, now);

        var report = FoldersReports.From(Reading.Of(new AgedPart<FolderSizesSample>(newest, RunId.New(Now, 1), Now, TimeSpan.Zero)), Reading.Of(Sample(30, before)), measuredThisRun: true).Folders![1];

        report.GrowthSincePrevious.Available.Should().Be(grew);
        (report.GrowthSincePrevious.Bytes ?? 20).Should().Be(20);
        report.BuildOutput!.Bytes.Should().Be(5);
        FolderSizes.AllBuildOutput(newest).ValueOr(null!).Should().Match<FolderSize>(f => f.Bytes == 6 && f.Complete == now);
        var unread = new FolderSizesSample(Now, [newest.Folders[0], newest.Folders[1] with { Complete = false, Unavailable = "denied" }]);
        FolderSizes.AllBuildOutput(unread).ValueOr(null!).Complete.Should().BeFalse("worktrees that could not be read may hold more");
    }
}
