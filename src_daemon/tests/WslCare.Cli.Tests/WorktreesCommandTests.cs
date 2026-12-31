using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using FluentAssertions;

using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>
/// E19.S3 (PLAN_disk_hygiene_windows.md §3.3, E19 stories §4): <c>worktrees roots set</c> (the folders on STDIN, all-or-nothing, a verdict per
/// path), <c>worktrees roots clear</c> and <c>worktrees scan</c> through the whole program in-process over a Windows layout under a
/// <c>testsToDelete-</c> folder — the Windows binary's verbs, refused naming that side on the distro's. The scan starts no process.
/// </summary>
public sealed class WorktreesCommandTests
{
    private const string WindowsOnly = "a CliHost over a Windows layout is built on Windows only (its probe); the Linux legs run the refusal";

    private static JsonNode Json(string stdout) => JsonNode.Parse(stdout)!;

    // ---------- the shared request ----------

    private static (string[] Set, string Stdin, string[] Paths) Fixture()
    {
        var directory = typeof(WorktreesCommandTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "WslCare.ContractsDirectory").Value!;
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "requests", "worktrees-roots-set-stdin.json")));
        string[] Words(string name) => [.. json.RootElement.GetProperty(name).EnumerateArray().Select(e => e.GetString()!)];
        return (Words("set"), json.RootElement.GetProperty("stdin").GetString()!, Words("paths"));
    }

    [Fact]
    [Additional]
    public void The_shared_request_is_read_by_the_verb_as_exactly_its_paths_one_verdict_each()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new Roots("roots-shared");
        var (set, stdin, paths) = Fixture();

        var (_, stdout, _) = world.Run(new MemoryStream(Encoding.UTF8.GetBytes(stdin)), set);

        Json(stdout)["roots"]!.AsArray().Select(r => r!["given"]!.GetValue<string>()).Should().Equal(paths);
    }

    // ---------- the world ----------

    /// <summary>A Windows layout over a <c>testsToDelete-</c> folder, a recording runner that must stay empty, and the program run over it.</summary>
    private sealed class Roots : IDisposable
    {
        public Roots(string purpose)
        {
            Sandbox = new ToDeleteRoot(purpose);
            Paths = new WindowsHostPaths(WindowsEnvironment.Sandboxed(Sandbox.Path));
            Files = new PhysicalFileSystem(Paths) { OwnersAreThisProcess = true };
            Sandbox.Dir("work");
        }

        public ToDeleteRoot Sandbox { get; }

        public WindowsHostPaths Paths { get; }

        public PhysicalFileSystem Files { get; }

        public RecordingCommandRunner Runner { get; } = new();

        /// <summary>The folder <c>work\&lt;relative&gt;</c> (created); the root itself for an empty name.</summary>
        public string Work(string relative) => relative.Length == 0 ? Sandbox.Dir("work") : Sandbox.Dir($"work/{relative}");

        /// <summary>Where <c>work\&lt;relative&gt;</c> is, as the key spells it.</summary>
        public string Path(string relative) => relative.Length == 0 ? Sandbox.Under("work") : Sandbox.Under($"work/{relative}");

        public string File(string relative, string content) => Sandbox.File(relative, content);

        public Stream Stdin(params string[] lines) => new MemoryStream(Encoding.UTF8.GetBytes(string.Concat(lines.Select(l => l + "\n"))));

        public (int Exit, string Stdout, string Stderr) Run(Stream stdin, params string[] argv) => Run(stdin, TimeSpan.Zero, argv);

        public (int Exit, string Stdout, string Stderr) Run(Stream stdin, TimeSpan ceiling, params string[] argv)
        {
            var clock = new FixedTimeProvider(DateTimeOffset.UtcNow);
            var host = new CliHost(Paths, Files, clock, Runner) { Probe = new FakeProbe(HostSide.Windows, clock), StandardInput = () => stdin, StdinCeiling = ceiling };
            return CliRun.Over(host, argv);
        }

        /// <summary>What the user layer holds for the roots key now (re-read from disk).</summary>
        public IReadOnlyList<string> StoredRoots() =>
            ConfigLoader.Load(Paths, Files).Config.Entry(ConfigKeys.Find("worktrees.roots")!).Value is ConfigValue.TextList list ? list.Values : [];

        public void Dispose() => Sandbox.Dispose();
    }
}
