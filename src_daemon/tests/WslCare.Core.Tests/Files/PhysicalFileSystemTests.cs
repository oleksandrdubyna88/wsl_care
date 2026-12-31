using System.Text;

using FluentAssertions;
using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Files;

/// <summary>
/// The real file system over a sandboxed host: a spelled path is resolved before it is judged, so
/// <c>..</c> and links cannot smuggle a target out of the declared root.
/// </summary>
public sealed class PhysicalFileSystemTests
{
    [Fact]
    [Critical]
    public void A_file_inside_the_declared_root_is_deleted()
    {
        using var host = new SandboxHost("fs-delete");
        var root = host.Root.Dir("work");
        var file = host.Root.File("work/a.txt", "x");

        var verdict = host.Files.DeleteFile(file, new DeletionScope(root, "test"));

        verdict.IsAllowed.Should().BeTrue();
        File.Exists(file).Should().BeFalse();
    }

    [Fact]
    [Critical]
    public void Dot_dot_traversal_out_of_the_root_is_refused_and_nothing_is_deleted()
    {
        using var host = new SandboxHost("fs-dotdot");
        var root = host.Root.Dir("work");
        var victim = host.Root.File("other/keep.txt", "x");
        var spelled = Path.Combine(root, "..", "other", "keep.txt");

        var verdict = host.Files.DeleteFile(spelled, new DeletionScope(root, "test"));

        verdict.Should().BeOfType<DeletionVerdict.Refused>().Which.Rule.Should().Be(DeletionRule.OutsideDeclaredRoot);
        File.Exists(victim).Should().BeTrue();
    }

    [Fact]
    [Critical]
    public void A_link_inside_the_root_pointing_at_a_protected_folder_is_refused()
    {
        using var host = new SandboxHost("fs-link");
        var root = host.Root.Dir("work");
        var claude = host.Paths.AgentRoots.First(r => r.EndsWith(".claude", StringComparison.Ordinal));
        var projects = Path.Combine(claude, "projects");
        Directory.CreateDirectory(projects);
        File.WriteAllText(Path.Combine(projects, "s.jsonl"), "{}");
        var link = Path.Combine(root, "sessions");
        Assert.SkipUnless(DirectoryLinks.TryCreate(link, projects), "this account can create neither a symbolic link nor a junction");

        var verdict = host.Files.DeleteFile(Path.Combine(link, "s.jsonl"), new DeletionScope(root, "test"));

        verdict.Should().BeOfType<DeletionVerdict.Refused>().Which.Rule.Should().Be(DeletionRule.AgentFolder);
        File.Exists(Path.Combine(projects, "s.jsonl")).Should().BeTrue();
    }

    [Fact]
    [Additional]
    public void Reading_distinguishes_missing_from_unreadable()
    {
        using var host = new SandboxHost("fs-read");
        var dirInsteadOfFile = host.Root.Dir("cfg/config.json");

        host.Files.ReadFile(host.Root.Under("cfg/nothing.json")).Should().BeOfType<FileReadResult.Missing>();
        host.Files.ReadFile(dirInsteadOfFile).Should().BeOfType<FileReadResult.Unreadable>();
        host.Files.ReadFile(host.Root.File("cfg/real.json", "{}")).Should().BeOfType<FileReadResult.Content>()
            .Which.Bytes.Should().Equal(Encoding.UTF8.GetBytes("{}"));
    }

    [Fact]
    [Additional]
    public void Append_line_writes_whole_lines_and_a_concurrent_appender_waits_for_the_lock()
    {
        using var host = new SandboxHost("fs-append");
        var file = host.Root.Under("state/history.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var lines = Enumerable.Range(0, 40).Select(i => $"{{\"n\":{i},\"pad\":\"{new string('x', 2000)}\"}}").ToList();

        Parallel.ForEach(lines, line => host.Files.AppendLine(file, line, TimeSpan.FromSeconds(10)));

        var written = File.ReadAllLines(file);
        written.Should().HaveCount(40);
        written.Should().BeEquivalentTo(lines, "every line must arrive whole, none interleaved with another");
    }

    [Fact]
    [Additional]
    public void A_reader_holding_the_history_open_never_blocks_an_append()
    {
        // The flaky RunRetentionTests race, made deterministic: retention reads history.jsonl again right after its
        // rewrite released the lock, while a racing run appends. On Windows a reader that denies writers
        // (File.ReadAllBytes shares Read only) made the append's FileMode.Append open throw a sharing violation - the
        // run's history line was lost. Linux has no mandatory share modes, so there this holds trivially.
        using var host = new SandboxHost("fs-read-shared");
        var file = host.Root.File("state/history.jsonl", "{\"n\":0}\n");

        using (var reader = PhysicalFileSystem.OpenForReading(file))
        {
            var append = () => host.Files.AppendLine(file, "{\"n\":1}", TimeSpan.FromSeconds(5));
            append.Should().NotThrow("a reader of the history must never make a run lose its line");
            reader.ReadByte().Should().Be('{', "the reader keeps reading what it opened");
        }

        File.ReadAllText(file).Should().Be("{\"n\":0}\n{\"n\":1}\n");
    }
}
