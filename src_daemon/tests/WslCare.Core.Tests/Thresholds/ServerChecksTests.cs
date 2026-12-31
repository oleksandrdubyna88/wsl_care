using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Health;
using WslCare.Core.Hosting;
using WslCare.Core.Thresholds;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Thresholds;

/// <summary>What two servers had and the report did not say (#256): a container that can take the whole memory, an overflowing
/// <c>/tmp</c>, and who lives in swap.</summary>
public sealed class ServerChecksTests : IDisposable
{
    private const long Gib = 1L << 30;
    private readonly SandboxHost _sandbox = new("server-checks");

    public void Dispose() => _sandbox.Dispose();

    /// <summary>One container group on disk; <paramref name="max"/> empty = no <c>memory.max</c>.</summary>
    private void Container(char id, long heldGib, string max)
    {
        var folder = $"cgroup/docker/{new string(id, 64)}/";
        _sandbox.Root.File(folder + "memory.current", "1\n");
        _sandbox.Root.File(folder + "memory.stat", $"anon {heldGib * Gib}\nshmem 0\n");
        if (max.Length > 0)
        {
            _sandbox.Root.File(folder + "memory.max", max + "\n");
        }
    }

    private Verdict Containers(Reading<long>? machine = null) =>
        ContainerLimitVerdict.Evaluate(ContainerCgroups.Read(_sandbox.Files, Path.Combine(_sandbox.Root.Path, "cgroup")), machine ?? Reading.Of(32 * Gib), Tuning.Default.Config);

    [Fact]
    [Critical]
    public void Only_a_large_container_without_a_limit_warns_and_an_unread_one_hides_neither_way()
    {
        Container('a', 20, max: "21474836480");
        Container('b', 1, max: "max");
        Container('c', 1, max: "");
        Containers().Should().Match<Verdict>(v => v.Level == Level.Ok && v.Reason.StartsWith("1 of 2") && v.Reason.EndsWith("1 more are small and their limit could not be read"));

        Container('d', 10, max: "nonsense");
        Containers().Level.Should().Be(Level.Unknown, "a large one whose limit was not read may have none");

        Container('e', 9, max: "max");
        Containers().Should().Match<Verdict>(v => v.Level == Level.Warn && v.Reason == "without a limit: eeeeeeeeeeee holds 9.0 GiB", "a known threat wins over an unread one");
        Containers(Reading.Missing<long>("no MemTotal")).Level.Should().Be(Level.Unknown);
    }

    [Fact]
    [Critical]
    public void A_tmp_that_overflows_warns_and_one_that_can_not_be_listed_is_unknown()
    {
        _sandbox.WriteUserConfig("""{ "thresholds": { "tmpEntriesWarn": 100 } }""");
        var config = ConfigLoader.Load(_sandbox.Paths, _sandbox.Files).Config;
        using var tuned = Tuning.Use(config);
        Verdict Now(IFileSystem files) => TempEntriesVerdict.Evaluate(TempEntries.Read(files, Path.Combine(_sandbox.Root.Path, "many"), TimeProvider.System, CancellationToken.None), config);
        void Fill(int from, int to) => Enumerable.Range(from, to - from).ToList().ForEach(i => _sandbox.Root.File($"many/{i}", string.Empty));

        Fill(0, 100);
        Now(_sandbox.Files).Should().Match<Verdict>(v => v.Level == Level.Ok && v.Value == "100");
        Fill(100, 130);
        Now(_sandbox.Files).Should().Match<Verdict>(v => v.Level == Level.Warn && v.Value == "more than 100");
        Now(new Unlistable(_sandbox.Files)).Level.Should().Be(Level.Unknown);
        TempEntriesVerdict.Evaluate(Reading.Of(new TempEntries(101, AtLeast: true)), Tuning.Default.Config).Level.Should().Be(Level.Unknown, "a count cut under a lower limit says nothing about this one");
    }

    [Fact]
    [Critical]
    public void Old_versions_warn_with_their_folder_and_a_folder_that_was_not_read_is_never_fine()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the folders are those of a Linux home, and only the Linux daemon lists them");
        var paths = (LinuxHostPaths)_sandbox.Paths;
        var home = Path.GetRelativePath(_sandbox.Root.Path, paths.Home);
        void Versions(string folder, int count) => Enumerable.Range(0, count).ToList().ForEach(i => _sandbox.Root.File(Path.Combine(home, folder, folder.Contains("claude") ? $"1.{i}" : $"1.{i}/bin"), string.Empty));
        Verdict Now(IFileSystem files) => ToolVersionsVerdict.Evaluate(Reading.Of(ToolVersions.Read(files, paths, TimeProvider.System, CancellationToken.None)), Tuning.Default.Config);

        Now(_sandbox.Files).Should().Match<Verdict>(v => v.Level == Level.Ok && v.Value == "0", "a tool that is not installed left nothing");
        Versions(".local/share/claude/versions", 5);
        Versions(".vscode-server/cli/servers", 5);
        _sandbox.Root.File(Path.Combine(home, ".vscode-server/cli/servers/lru.json"), "[]");
        Now(_sandbox.Files).Should().Match<Verdict>(v => v.Level == Level.Ok && v.Value == "5");
        File.CreateSymbolicLink(Path.Combine(paths.Home, ".local/share/claude/versions/current"), "1.4");
        _sandbox.Root.File(Path.Combine(home, ".local/share/claude/versions/.lock"), string.Empty);
        Now(_sandbox.Files).Level.Should().Be(Level.Ok, "a link, a lock and a list are no versions");
        Now(new Unlistable(_sandbox.Files)).Level.Should().Be(Level.Unknown);

        Versions(".codex/packages/standalone/releases", 6);
        Now(_sandbox.Files).Should().Match<Verdict>(v => v.Level == Level.Warn && v.Value == "6" && v.Reason.EndsWith($": 6 in {paths.Home}/.codex/packages/standalone/releases"));

        static Verdict Of(string[] notRead, params VersionFolder[] folders) => ToolVersionsVerdict.Evaluate(Reading.Of(new ToolVersions(folders, notRead)), Tuning.Default.Config);
        Of(["no access"], new("/a", 6, ""), new("/b", 9, "stopped")).Should().Match<Verdict>(v => v.Level == Level.Warn && v.Reason.EndsWith(": at least 9 in /b, 6 in /a"), "a known excess wins over an unread folder");
        Of([], new VersionFolder("/a", 5, "stopped")).Level.Should().Be(Level.Unknown, "there may be more than were listed");
    }

    /// <summary>Run it again when <see cref="SwapHolders"/> or the <c>VmSwap</c> reading changes.</summary>
    [Fact]
    [Additional]
    public void A_swap_warning_names_the_largest_holders_without_arguments_and_nothing_else_changes()
    {
        static ProcessEntry Holder(string name, string swap) => new(1, 1, "u", name, 'S', 0, 0, Reading.Missing<TimeSpan>("-"), Reading.Missing<double>("-"), Reading.Missing<string>("-"), name + " --password=hunter2", "other", false, false, false)
        {
            SwapBytes = ProcStatus.Parse($"Name:\t{name}\nPPid:\t1\nRssAnon:\t1 kB\n{swap}", "status").Bind(s => s.SwapBytes),
        };
        ProcessEntry[] all = [Holder("node", "VmSwap:\t  524288 kB"), Holder("idle", "VmSwap:\t0 kB"), Holder("mysqld", "VmSwap:\t 2097152 kB"), Holder("old", "")];
        var processes = Reading.Of(new ProcessSnapshot(4, 0, 0, 0, 0, all, []));
        var warn = new Verdict("memory.swap", Level.Warn, "5.00 GiB", "warn > 4 GiB", "swap in use");

        SwapHolders.Named(warn, processes).Should().Be(warn with { Reason = "swap in use; the largest outside the containers: mysqld 2.0 GiB, node 512 MiB" });
        SwapHolders.Named(warn, Reading.Missing<ProcessSnapshot>("-")).Should().Be(warn);
        SwapHolders.Named(warn with { Level = Level.Ok }, processes).Reason.Should().Be("swap in use");
    }

    private sealed class Unlistable(IFileSystem inner) : DelegatingFileSystem(inner), IFileSystem
    {
        EntryListing IFileSystem.ListEntries(string path, ListingBounds bounds) => new EntryListing.Unreadable("permission denied");
    }
}
