using System.IO.MemoryMappedFiles;
using System.Text;

using FluentAssertions;

using WslCare.Core.Files;

namespace WslCare.Core.Tests.Files;

/// <summary>
/// Plan §15r <i>E9.S2a own review round</i> — the two own reviews of the seam (correctness, security): a closed answer where
/// Windows threw, the archive's own copy removed only by its identity, the archived copy hashed by the seam before a source is
/// removed, a closed folder refused, the real path followed from the file system's root, only a regular file renamed on Linux,
/// Windows names NTFS holds as themselves, and the Windows counterparts of the Linux-only tests.
/// </summary>
public sealed partial class ArchiveFilesTests
{

    /// <summary>Correctness M2: after the copy this run created was replaced by ANOTHER file of the same name (an archived copy a
    /// later step reused), its removal keeps that file.</summary>
    [Fact]
    [Critical]
    public void The_archives_own_copy_is_removed_only_while_its_name_names_that_file()
    {
        using var folder = Folder("codex", "own2");
        var created = Files.CreateExclusive(folder, "c.jsonl", BaseScope).Should().BeOfType<ExclusiveFile.Created>().Subject;
        created.Stream.Dispose();
        var path = Path.Combine(folder.Path, "c.jsonl");
        File.Delete(path);
        File.WriteAllText(path, "an archived session, the only copy");

        Files.RemoveOwnCopy(folder, "c.jsonl", created.Identity, BaseScope).Should().BeOfType<VerifiedRemoval.Kept>().Which.Why.Should().Contain("not the copy this run created");

        File.ReadAllText(path).Should().Be("an archived session, the only copy");
    }

    /// <summary>Security M2 (= correctness M4): the seam opens and hashes the ARCHIVED COPY before it touches the source — a copy that
    /// is missing or whose bytes changed keeps the source, whatever hash the caller passes.</summary>
    [Fact]
    [Critical]
    public void A_quarantined_file_whose_archived_copy_is_missing_or_changed_is_never_removed()
    {
        var quarantined = Write($"{Layout}/projects/c/s20.jsonl.wsl-care-q-r1", "twenty");
        var copy = On($"{Base}/claude-code/s20.jsonl");

        Files.RemoveVerified(On(Layout), quarantined, Sha("twenty"), copy, Removal).Should().BeOfType<VerifiedRemoval.Kept>().Which.Why.Should().Contain("missing");
        Write($"{Base}/claude-code/s20.jsonl", "a share that lost the write");
        Files.RemoveVerified(On(Layout), quarantined, Sha("twenty"), copy, Removal).Should().BeOfType<VerifiedRemoval.Kept>().Which.Why.Should().Contain("differ");
        File.Exists(quarantined).Should().BeTrue();

        File.WriteAllText(copy, "twenty");
        Files.RemoveVerified(On(Layout), quarantined, Sha("twenty"), copy, Removal).Should().BeOfType<VerifiedRemoval.Removed>();
        _steps.Select(s => s.Step).Should().ContainInOrder(ArchiveFileStep.ArchivedCopyHashed, ArchiveFileStep.RemovalOpened, ArchiveFileStep.Removed);
    }

    /// <summary>The source's OWN hash still decides once the archived copy passed (the copy check must not shadow it): an archived
    /// copy equal to the expected hash, a quarantined file whose bytes changed — kept.</summary>
    [Fact]
    [Critical]
    public void A_quarantined_file_whose_bytes_differ_from_its_equal_archived_copy_is_never_removed()
    {
        var quarantined = Write($"{Layout}/projects/c/s26.jsonl.wsl-care-q-r1", "the agent appended after the copy");
        var copy = Write($"{Base}/claude-code/s26.jsonl", "the session");

        Files.RemoveVerified(On(Layout), quarantined, Sha("the session"), copy, Removal).Should().BeOfType<VerifiedRemoval.Kept>().Which.Why.Should().Contain("differ");

        File.ReadAllText(quarantined).Should().Be("the agent appended after the copy");
    }

    /// <summary>Security m2: on Linux, as on Windows, only a regular file is quarantined — never a folder, never a link.</summary>
    [Fact]
    [Critical]
    public void A_quarantine_rename_never_renames_a_folder_or_a_link()
    {
        var folder = On($"{Layout}/projects/d/s22.jsonl");
        Directory.CreateDirectory(folder);

        Files.QuarantineRename(On(Layout), folder, "s22.jsonl.wsl-care-q-r1", Quarantine).Should().BeOfType<NoReplaceRename.Refused>();
        Directory.Exists(folder).Should().BeTrue();
        if (OperatingSystem.IsLinux())
        {
            var link = On($"{Layout}/projects/d/s23.jsonl");
            File.CreateSymbolicLink(link, Write("/srv/outside.txt", "outside"));
            Files.QuarantineRename(On(Layout), link, "s23.jsonl.wsl-care-q-r1", Quarantine).Should().BeOfType<NoReplaceRename.Refused>();
            File.Exists(On($"{Layout}/projects/d/s23.jsonl.wsl-care-q-r1")).Should().BeFalse();
        }
    }

    /// <summary>Correctness m1: the Windows counterpart of the shared-mapping row — a writable mapping whose stream was disposed keeps
    /// the file (the removal's handle shares read only, which the mapping's section refuses).</summary>
    [Fact]
    [Additional]
    public void On_windows_a_quarantined_file_a_shared_mapping_holds_is_never_removed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the Linux legs run the forked-child and mapping theory with a real python");
        var quarantined = Write($"{Layout}/projects/m/s25.jsonl.wsl-care-q-r1", "twenty-five");
        var copy = Write($"{Base}/claude-code/s25.jsonl", "twenty-five");
        MemoryMappedFile mapping;
        using (var stream = new FileStream(quarantined, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            mapping = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: true);
        }

        using (mapping)
        using (var view = mapping.CreateViewAccessor())
        {
            Files.RemoveVerified(On(Layout), quarantined, Sha("twenty-five"), copy, Removal).Should().BeOfType<VerifiedRemoval.Kept>();
            File.Exists(quarantined).Should().BeTrue();
            view.ReadByte(0).Should().Be((byte)Encoding.UTF8.GetBytes("t")[0]);
        }
    }
}
