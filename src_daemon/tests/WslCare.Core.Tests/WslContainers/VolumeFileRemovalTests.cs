using System.Diagnostics;
using System.Globalization;

using FluentAssertions;

using WslCare.Core.Processes;
using WslCare.Core.Processes.Policy;
using WslCare.Core.WslContainers;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.WslContainers;

/// <summary>The one deletion by a command that the never-list lets through (A27): its exact shape, each word of it changed, and what a real
/// GNU <c>find</c> does with it in a sandbox folder.</summary>
public sealed class VolumeFileRemovalTests
{
    private const long MinBytes = 100L * 1024 * 1024;

    private static IReadOnlyList<string> Removal(params FileToRemove[] files) =>
        VolumeFileRemoval.Parts.Count == 0 ? [] : [VolumeFileRemoval.Find, .. Bound(VolumeFileRemoval.Values("models", MinBytes, 30, files))];

    private static IReadOnlyList<string> Bound(IReadOnlyList<string> values) =>
        new CommandTemplate("x", CommandScope.Machine, VolumeFileRemoval.Find, VolumeFileRemoval.Parts, TimeSpan.FromSeconds(1), 1).Bind(values)
            .Should().BeOfType<TemplateBinding.Bound>().Subject.Arguments;

    private static IReadOnlyList<string> InASession(IReadOnlyList<string> command) => WslcArgv.Around(command);

    private static string? Broken(IReadOnlyList<string> argv) => NeverList.FirstBroken(argv)?.Id;

    [Fact]
    [Critical]
    public void The_exact_shape_passes_inside_a_session_and_nowhere_else()
    {
        var removal = Removal(new(7, "hub/a.bin"), new(8, "x[1]*?\\b c.gguf"));

        removal.Should().ContainInOrder("-inum", "7", "-path", "/var/lib/docker/volumes/models/_data/hub/a.bin", "-o", "-inum", "8", "-path", "/var/lib/docker/volumes/models/_data/x\\[1\\]\\*\\?\\\\b c.gguf", ")", "-delete");
        Broken(InASession(removal)).Should().BeNull();
        Broken(removal).Should().Be("delete-by-command", "in this distro files go only through IFileSystem");
    }

    public static TheoryData<string, string> ChangedWords => new()
    {
        { "-xdev", "-depth" }, { "-type", "-xtype" }, { "f", "d" }, { "1", "2" }, { "+104857599c", "+1c" }, { "+104857599c", "104857599c" },
        { "+30", "+6" }, { "+30", "30" }, { "-atime", "-mtime" }, { "-ctime", "-newer" }, { "(", "!" }, { "-inum", "-o" }, { "7", "-1" }, { "-path", "-ipath" },
        { ")", "-o" }, { "-delete", "-exec" }, { "-printf", "-fprintf" }, { "%i|%s|%P\\0", "/etc/x" },
        { "/var/lib/docker/volumes/models/_data", "/var/lib/docker/volumes/other/_data" },
        { "/var/lib/docker/volumes/models/_data", "/var/lib/docker/volumes" },
        { "/var/lib/docker/volumes/models/_data/hub/a.bin", "/var/lib/docker/volumes/models/_data/*" },
        { "/var/lib/docker/volumes/models/_data/hub/a.bin", "/var/lib/docker/volumes/other/_data/hub/a.bin" },
        { "/var/lib/docker/volumes/models/_data/hub/a.bin", "/var/lib/docker/volumes/models/_data/../../other/_data/a" },
        { "/var/lib/docker/volumes/models/_data/hub/a.bin", "/var/lib/docker/volumes/models/_data/a\\" },
        { "/var/lib/docker/volumes/models/_data/hub/a.bin", "/etc/passwd" },
        { "/var/lib/docker/volumes/models/_data/hub/a.bin", "/var/lib/docker/volumes/models/_data/.claude/a" },
    };

    [Theory]
    [Critical]
    [MemberData(nameof(ChangedWords))]
    public void One_changed_word_is_refused(string word, string changed)
    {
        var removal = Removal(new FileToRemove(7, "hub/a.bin")).ToList();
        removal.Should().Contain(word);
        removal[removal.IndexOf(word)] = changed;

        Broken(InASession(removal)).Should().NotBeNull();
    }

    [Fact]
    [Critical]
    public void An_added_word_a_second_age_and_a_command_that_is_too_long_are_refused()
    {
        var removal = Removal(new FileToRemove(7, "hub/a.bin"));
        Broken(InASession([.. removal, "-delete"])).Should().Be("delete-by-command");
        Broken(InASession([.. removal.Take(12), "+31", .. removal.Skip(13)])).Should().Be("delete-by-command", "the three ages are one setting");
        Broken(InASession(Removal([.. Enumerable.Range(1, 150).Select(i => new FileToRemove(i, new string('a', 200)))]))).Should().Be("delete-by-command");
    }

    [Theory]
    [Critical]
    [InlineData("hub/a.bin", true)]
    [InlineData("名前/ünï x[1]*?.bin", true)]
    [InlineData("-delete", true)]
    [InlineData("a=b", true)]
    [InlineData("a\nb", false)]
    [InlineData("a\"b", false)]
    [InlineData("a\\", false)]
    [InlineData("a/../b", false)]
    [InlineData("a//b", false)]
    [InlineData("bad\uFFFDname", false)]
    [InlineData("x/.claude/projects/a", false)]
    [InlineData("x/.codex/a=b", false)]
    [InlineData("root/git/a", false)]
    [InlineData("sparsevhd.bin", false)]
    public void A_file_that_a_rule_would_refuse_is_not_named(string path, bool named) =>
        VolumeFileRemoval.CanName("models", new FileToRemove(7, path)).Should().Be(named, "one such file must not stop a whole batch");

    [Fact]
    [Critical]
    public void Every_batch_of_a_long_list_passes_and_no_file_is_lost()
    {
        var files = Enumerable.Range(1, 700).Select(i => new FileToRemove(i, new string('[', i % 300) + i.ToString(CultureInfo.InvariantCulture))).ToList();

        var batches = VolumeFileRemoval.Batches("models", files);

        batches.SelectMany(b => b).Should().Equal(files);
        batches.Should().OnlyContain(b => Broken(InASession(Removal(b.ToArray()))) == null);
    }

    [Theory]
    [Critical]
    [InlineData("models", true)]
    [InlineData("a-b_c.d", true)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", false)]
    [InlineData("prune", false)]
    [InlineData("-models", false)]
    [InlineData("a/b", false)]
    [InlineData("..", false)]
    [InlineData("models\n", false)]
    [InlineData("m", false)]
    public void A_volume_is_named_by_Dockers_characters_and_never_by_a_made_up_id(string name, bool accepted) =>
        new SlotKind.VolumeName().Accepts(name).Should().Be(accepted);

    /// <summary>The command that the product builds, run by a real GNU find over a folder that stands for the volume's.</summary>
    [Fact]
    [Critical]
    public async Task A_real_find_removes_only_the_files_that_still_are_what_was_judged()
    {
        var token = TestContext.Current.CancellationToken;
        Assert.SkipUnless(OperatingSystem.IsLinux() && Gnu() is not null, "GNU find is not on this machine");
        using var sandbox = new TempRoot("volume-files");
        var (data, outside) = (Path.Combine(sandbox.Path, "data"), Path.Combine(sandbox.Path, "outside"));
        Directory.CreateDirectory(Path.Combine(data, "hub"));
        Directory.CreateDirectory(outside);
        var old = File2(data, "hub/old[1]*.bin", days: 40);
        var hard = File2(data, "hard.bin", days: 40);
        Run("ln", hard, Path.Combine(data, "hard2.bin"));
        var small = File2(data, "small.bin", days: 40, megabytes: 1);
        var read = File2(data, "read.bin", days: 40);
        File.SetLastAccessTimeUtc(read, DateTime.UtcNow.AddDays(-30.5));
        var replaced = File2(data, "replaced.bin", days: 40);
        var far = File2(outside, "far.bin", days: 40);
        Directory.CreateSymbolicLink(Path.Combine(data, "link"), outside);
        var moved = File2(data, "moved.bin", days: 40);

        var inodes = new[] { old, hard, small, read, far, moved }.ToDictionary(f => f, Inode);
        File.Move(moved, Path.Combine(data, "elsewhere.bin"));
        var files = new[]
        {
            new FileToRemove(inodes[old], "hub/old[1]*.bin"), new FileToRemove(inodes[hard], "hard.bin"), new FileToRemove(inodes[small], "small.bin"),
            new FileToRemove(inodes[read], "read.bin"), new FileToRemove(Inode(replaced) + 1, "replaced.bin"), new FileToRemove(inodes[far], "link/far.bin"), new FileToRemove(inodes[moved], "moved.bin"),
        };
        // The change time cannot be set back, so the sandbox runs the command without that one condition.
        var argv = Removal(files).Select(a => a.Replace(WslcPlaces.FolderOf("models"), data, StringComparison.Ordinal).Replace("+104857599c", "+10485759c", StringComparison.Ordinal)).ToList();
        argv.RemoveRange(argv.IndexOf("-ctime"), 2);

        var printed = await Task.Run(() => Run(Gnu()!, [.. argv.Skip(1)]), token);

        printed.Should().Be($"{inodes[old]}|{new FileInfo(hard).Length}|hub/old[1]*.bin\0");
        File.Exists(old).Should().BeFalse();
        new[] { hard, small, read, replaced, far, Path.Combine(data, "elsewhere.bin") }.Should().OnlyContain(f => File.Exists(f));
    }

    /// <summary>The age that the rule gives is one day more than the number: GNU find drops the part of a day.</summary>
    [Fact]
    [Critical]
    public void The_change_time_of_a_new_file_keeps_it_whatever_its_other_dates_say()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && Gnu() is not null, "GNU find is not on this machine");
        using var sandbox = new TempRoot("volume-files");
        var copied = File2(sandbox.Path, "copied.bin", days: 400);
        var argv = Removal(new FileToRemove(Inode(copied), "copied.bin")).Select(a => a.Replace(WslcPlaces.FolderOf("models"), sandbox.Path, StringComparison.Ordinal).Replace("+104857599c", "+1c", StringComparison.Ordinal));

        Run(Gnu()!, [.. argv.Skip(1)]).Should().BeEmpty();
        File.Exists(copied).Should().BeTrue();
    }

    private static string File2(string folder, string name, int days, int megabytes = 11)
    {
        var path = Path.Combine(folder, name);
        using (var file = File.Create(path))
        {
            file.SetLength(megabytes * 1024L * 1024);
        }

        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-days));
        File.SetLastAccessTimeUtc(path, DateTime.UtcNow.AddDays(-days));
        return path;
    }

    private static long Inode(string path) => long.Parse(Run("stat", "-c", "%i", path).Trim(), CultureInfo.InvariantCulture);

    /// <summary>GNU find: the machine's own, or the one that <c>WSL_CARE_GNU_FIND</c> names where <c>find</c> is another program.</summary>
    private static string? Gnu() =>
        new[] { Environment.GetEnvironmentVariable("WSL_CARE_GNU_FIND"), "/usr/bin/gfind", "/usr/bin/find" }
            .FirstOrDefault(f => !string.IsNullOrEmpty(f) && File.Exists(f) && Run(f, "--version").Contains("GNU findutils", StringComparison.Ordinal));

    private static string Run(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return text;
    }
}
