using FluentAssertions;

using WslCare.Core.Processes;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Processes;

/// <summary>
/// The product decides which file a bare tool name means, on <c>PATH</c> alone (CI run 37045304356: GitHub's
/// <c>System32\docker.exe</c> won over the scenario's fake because the operating system searched before PATH).
/// Real files in a temporary root; the Windows rules are also checked on Linux, since they are about names.
/// </summary>
public sealed class ExecutableResolverTests : IDisposable
{
    private static readonly bool Windows = OperatingSystem.IsWindows();
    private readonly TempRoot _root = new("resolver");

    public void Dispose() => _root.Dispose();

    /// <summary>A file the platform would start, named <paramref name="tool"/> (with <c>.exe</c> on Windows).</summary>
    private string Tool(string folder, string tool, string extension = "")
    {
        var name = tool + (extension.Length > 0 ? extension : Windows ? ".exe" : string.Empty);
        var path = _root.File($"{folder}/{name}", "not really a program");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    private string PathOf(params string[] folders) => string.Join(Path.PathSeparator, folders.Select(f => f.Length == 0 ? f : _root.Under(f)));

    [Fact]
    [Critical]
    public void A_copy_reachable_only_through_the_current_directory_is_never_chosen()
    {
        // "." and a RELATIVE entry both mean "wherever this process happens to stand" — the very lookup the CI run
        // fell into. The decoy is reachable through both; the absolute entry's copy is the only answer.
        var decoyFolder = _root.Dir("decoy");
        Tool("decoy", "wc-tool");
        var relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), decoyFolder);
        // Another drive has no relative spelling (GetRelativePath answers the absolute path): then "." alone stands for it.
        string[] cwdEntries = Path.IsPathFullyQualified(relative) ? ["."] : [".", relative];
        var real = Tool("real", "wc-tool");

        ExecutableResolver.Resolve("wc-tool", string.Join(Path.PathSeparator, cwdEntries), Windows)
            .Should().BeOfType<ResolvedExecutable.NotFound>().Which.Reason.Should().Contain("no absolute directory");
        ExecutableResolver.Resolve("wc-tool", string.Join(Path.PathSeparator, [.. cwdEntries, _root.Under("real")]), Windows)
            .Should().Be(new ResolvedExecutable.Found(real));
    }

    [Fact]
    [Additional]
    public void On_windows_only_exe_and_com_are_candidates_never_a_cmd_or_bat_that_would_need_a_shell()
    {
        Tool("scripts", "wc-tool", ".cmd");
        Tool("scripts", "wc-other", ".bat");
        var com = Tool("com", "wc-com", ".com");

        ExecutableResolver.Resolve("wc-tool", PathOf("scripts"), windows: true).Should().BeOfType<ResolvedExecutable.NotFound>();
        ExecutableResolver.Resolve("wc-tool.cmd", PathOf("scripts"), windows: true).Should().BeOfType<ResolvedExecutable.NotFound>();
        ExecutableResolver.Resolve("wc-other", PathOf("scripts"), windows: true).Should().BeOfType<ResolvedExecutable.NotFound>();
        ExecutableResolver.Resolve("wc-com", PathOf("com"), windows: true).Should().Be(new ResolvedExecutable.Found(com));
    }
}
