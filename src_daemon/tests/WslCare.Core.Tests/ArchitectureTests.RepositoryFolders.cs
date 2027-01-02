using System.Text.RegularExpressions;

using FluentAssertions;

namespace WslCare.Core.Tests;

/// <summary>#256: the folders of <c>walk.repositoryFolders</c> are measured for the report and nothing else. The collecting run is the one
/// place that reads the setting, so a cleanup, a protected root or an archive rule that wants it fails here first.</summary>
public sealed partial class ArchitectureTests
{
    [GeneratedRegex(@"\bWalk\s*\.\s*RepositoryFolders\b|""walk\.repositoryFolders""", RegexOptions.CultureInvariant)]
    private static partial Regex RepositoryFoldersKey();

    [Fact]
    [Critical]
    public void Only_the_collecting_run_reads_the_folders_named_for_the_report() =>
        SourceFiles().Where(f => RepositoryFoldersKey().IsMatch(File.ReadAllText(f))).Select(Path.GetFileName)
            .Should().BeEquivalentTo("ConfigKeys.cs", "ConfigKeys.Walk.cs", "CollectRun.cs");
}
