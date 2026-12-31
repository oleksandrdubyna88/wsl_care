using System.Security.Cryptography;
using System.Text;

using FluentAssertions;

using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;
using WslCare.Core.Scheduler;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Scheduler;

/// <summary>
/// WR-D2 (PLAN_windows_runner.md §3.2, §3.10, §4, §6): <c>tasks stage</c> copies this process's own exe to
/// <c>&lt;stagingRoot&gt;\&lt;digest&gt;\wsl-care.exe</c> with an exclusive create, reads it back, writes <c>stage.json</c> only when the
/// read-back equals the digest, then sweeps the OTHER digest folders; <c>tasks stage --remove</c> removes every digest folder and the
/// root when empty. A folder whose exe is "executing" is, here, one whose exe the TEST holds open without sharing delete — so the
/// delete fails exactly as it does for a running image — never a real running copy of the product. Everything is under a TempRoot.
/// </summary>
public sealed class StagingTests
{
    private const int Cap = 65536;

    private const string OwnVersion = "0.4.0+7aeb02dd39a9841915112456532d3803e4cb6026";

    private const string Release = "0.4.0";

    private const string WindowsOnly = "a staged copy is a Windows file made and removed through the Windows seam (the distro's binary stages nothing)";

    private static readonly byte[] ExeBytes = Encoding.UTF8.GetBytes("not a real executable: the bytes tasks stage copies");

    private static readonly string ExeDigest = Sha(ExeBytes);

    private static readonly DateTimeOffset Now = new(2026, 10, 12, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    [Critical]
    public void A_stage_copies_byte_for_byte_and_records_version_and_digest()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new StagingWorld("stage-copies");

        var report = Staging.Stage(world.Input());

        report.Outcome.Should().Be(StageOutcomes.Staged, report.Reason);
        report.Digest.Should().Be(ExeDigest);
        report.Path.Should().Be(Path.Combine(world.Place.Root, ExeDigest, StagedCopies.ExeName));
        report.Version.Should().Be(Release);
        report.Source.Should().Be(world.Source);
        File.ReadAllBytes(report.Path).Should().Equal(ExeBytes, "the copy is the source byte for byte");
        var record = StageRecords.Read(world.Files, world.StageJson(ExeDigest), Cap).Should().BeOfType<StageRead.Found>().Which.Record;
        record.Should().Be(new StageRecord(Release, ExeDigest, Now, world.Source));
        StagedCopies.Check(world.Place.Root, report.Path, OwnVersion, world.Files, world.Files, Cap).Registrable.Should().BeTrue("the render accepts what the stage made");
    }

    /// <summary>The coai plan round (session 01e5e611): a stage interrupted between the exe and stage.json (or a folder whose bytes or
    /// stage.json disagree) is removed through the deletion policy and staged FRESH — a retry recovers by itself.</summary>
    [Theory]
    [Critical]
    [InlineData("half", "a half copy, no stage.json")]
    [InlineData("bytes", "other bytes under an agreeing stage.json")]
    [InlineData("record", "the right bytes under a stage.json naming another digest")]
    public void A_retry_after_an_interrupted_stage_replaces_the_unverified_folder_and_stages_fresh(string fault, string why)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new StagingWorld($"stage-retry-{fault}");
        var exe = fault switch
        {
            "half" => world.Plant(ExeDigest, ExeBytes[..10], string.Empty),
            "bytes" => world.Plant(ExeDigest, Encoding.UTF8.GetBytes("other bytes"), Record(ExeDigest, Release)),
            _ => world.Plant(ExeDigest, ExeBytes, Record(new string('d', 64), Release)),
        };
        File.WriteAllText(Path.Combine(world.Place.Root, ExeDigest, "leftover.tmp"), "a stray file of the interrupted stage");

        var report = Staging.Stage(world.Input());

        report.Outcome.Should().Be(StageOutcomes.Staged, $"{why}: {report.Reason}");
        File.ReadAllBytes(exe).Should().Equal(ExeBytes, why);
        StageRecords.Read(world.Files, world.StageJson(ExeDigest), Cap).Should().BeOfType<StageRead.Found>().Which.Record.Should().Be(new StageRecord(Release, ExeDigest, Now, world.Source));
        File.Exists(Path.Combine(world.Place.Root, ExeDigest, "leftover.tmp")).Should().BeFalse("the unverified folder was removed whole, then made fresh");
    }

    /// <summary>The keep rule at stage time (the review of WR-D2, M2, the coordinator's option 1): a stage sweeps UNVERIFIED folders
    /// only and keeps EVERY verified copy — the one a registered task names is among them, whichever it is; the <c>tasks run</c> start
    /// sweep (which runs from the registered copy) retires the older ones.</summary>
    [Fact]
    [Critical]
    public void A_stage_keeps_the_previous_verified_copy_a_registered_task_may_still_name()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new StagingWorld("stage-keeps-previous");
        var previous = world.PlantVerified("the copy the installed tasks name", "0.3.9", new DateTimeOffset(2026, 10, 5, 8, 0, 0, TimeSpan.Zero));
        var oldest = world.PlantVerified("a copy two versions back", "0.3.8", new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero));
        var unverified = new string('c', 64);
        world.Plant(unverified, Encoding.UTF8.GetBytes("a half cop"), string.Empty);

        var report = Staging.Stage(world.Input());

        report.Outcome.Should().Be(StageOutcomes.Staged, report.Reason);
        report.Retained.Select(f => f.Digest).Should().BeEquivalentTo([previous, oldest], "a stage keeps every verified copy");
        report.Retained.Should().OnlyContain(f => f.Why.Contains("verified copy", StringComparison.Ordinal));
        report.Swept.Select(f => f.Digest).Should().Equal([unverified]);
        Directory.Exists(Path.Combine(world.Place.Root, previous)).Should().BeTrue();
        Directory.Exists(Path.Combine(world.Place.Root, oldest)).Should().BeTrue();
        Directory.Exists(Path.Combine(world.Place.Root, ExeDigest)).Should().BeTrue();
    }

    /// <summary>M1: a JUNCTION named with the digest is refused and never followed — no act goes through it to the folder it points at
    /// (which a sweep would otherwise find without its exe, and remove: the registered copy).</summary>
    [Fact]
    [Critical]
    public void A_link_at_the_digest_name_is_refused_and_never_followed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new StagingWorld("stage-link");
        var target = world.PlantVerified("the registered copy a link points at", "0.3.9", new DateTimeOffset(2026, 10, 5, 8, 0, 0, TimeSpan.Zero));
        var targetExe = Path.Combine(world.Place.Root, target, StagedCopies.ExeName);
        var bytesBefore = File.ReadAllBytes(targetExe);
        Assert.SkipUnless(DirectoryLinks.TryCreate(Path.Combine(world.Place.Root, ExeDigest), Path.Combine(world.Place.Root, target)), "this machine cannot make a directory link");

        var report = Staging.Stage(world.Input());

        report.Outcome.Should().Be(StageOutcomes.Refused);
        report.Reason.Should().Contain("link").And.Contain("never followed");
        report.Swept.Should().BeEmpty();
        File.ReadAllBytes(targetExe).Should().Equal(bytesBefore, "nothing went through the link");
        StagedCopies.Verify(world.Place.Root, target, world.Files, world.Files, Cap).Registrable.Should().BeTrue("the folder the link points at still verifies");
    }

    /// <summary>m4: two stages of one digest are serialised by THE run lock, never waited on — a held lock answers busy and does
    /// nothing; so do the removal and the run-start sweep.</summary>
    [Fact]
    [Critical]
    public void A_held_run_lock_makes_the_stage_the_removal_and_the_sweep_busy()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new StagingWorld("stage-busy");
        var older = new string('a', 64);
        world.Plant(older, Encoding.UTF8.GetBytes("an unverified folder"), string.Empty);

        StageReport stage;
        StageRemoveReport remove;
        StagingSweep sweep;
        using (world.Files.TryLockExclusive(world.Place.RunLockFile) is ExclusiveLock.Held held ? held.Handle : throw new InvalidOperationException("the test could not take the lock"))
        {
            stage = Staging.Stage(world.Input());
            remove = Staging.Remove(world.Access);
            sweep = Staging.Sweep(world.Access, ExeDigest);
        }

        stage.Outcome.Should().Be(StageOutcomes.Busy);
        stage.Reason.Should().Contain("run lock");
        remove.Outcome.Should().Be(StageOutcomes.Busy);
        sweep.Busy.Should().Contain("run lock");
        Directory.Exists(Path.Combine(world.Place.Root, ExeDigest)).Should().BeFalse("a busy stage makes nothing");
        Directory.Exists(Path.Combine(world.Place.Root, older)).Should().BeTrue("a busy removal and a busy sweep remove nothing");
    }

    /// <summary>m2: a LINK entry in the staging root — even one named like a digest — is never followed or removed by <c>--remove</c>;
    /// it is named as untouched and what it points at stays.</summary>
    [Fact]
    [Critical]
    public void Remove_never_follows_a_link_entry()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new StagingWorld("remove-link");
        var elsewhere = Path.Combine(world.Place.StateDirectory, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, StagedCopies.ExeName), "a file a link points at");
        Directory.CreateDirectory(world.Place.Root);
        var link = Path.Combine(world.Place.Root, new string('f', 64));
        Assert.SkipUnless(DirectoryLinks.TryCreate(link, elsewhere), "this machine cannot make a directory link");

        var report = Staging.Remove(world.Access);

        report.Untouched.Should().Equal([link]);
        report.Removed.Should().BeEmpty();
        report.RootRemoved.Should().BeFalse();
        File.ReadAllText(Path.Combine(elsewhere, StagedCopies.ExeName)).Should().Be("a file a link points at");
    }

    /// <summary>The run-start sweep from the newest copy: an older VERIFIED copy is swept and named with its release; a folder whose exe
    /// is held is kept WHOLE (its stage.json too) and named "in use"; the next sweep removes it.</summary>
    [Fact]
    [Critical]
    public void An_older_folder_is_swept_and_an_executing_one_is_kept_and_named()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new StagingWorld("stage-sweep");
        var own = world.PlantVerified("the copy this run starts from", Release, new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));
        var olderDigest = world.PlantVerified("an older copy", "0.3.9", new DateTimeOffset(2026, 10, 5, 8, 0, 0, TimeSpan.Zero));
        var runningDigest = world.PlantVerified("an older copy a task still runs", "0.3.8", new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero));
        var running = Path.Combine(world.Place.Root, runningDigest, StagedCopies.ExeName);

        StagingSweep sweep;
        using (Executing(running))
        {
            sweep = Staging.Sweep(world.Access, own);
        }

        sweep.Swept.Should().ContainSingle().Which.Should().Match<StagingFolder>(f => f.Digest == olderDigest && f.Path == Path.Combine(world.Place.Root, olderDigest));
        sweep.Swept[0].Why.Should().Contain("0.3.9");
        Directory.Exists(Path.Combine(world.Place.Root, olderDigest)).Should().BeFalse();
        sweep.Kept.Should().ContainSingle().Which.Should().Match<StagingFolder>(f => f.Digest == runningDigest && f.Path == Path.GetDirectoryName(running));
        sweep.Kept[0].Why.Should().Contain("in use");
        File.ReadAllText(world.StageJson(runningDigest)).Should().Contain("0.3.8", "a kept folder is kept whole — its stage.json too");

        var retried = Staging.Sweep(world.Access, own);

        retried.Swept.Select(f => f.Digest).Should().Equal([runningDigest], "once its run has ended, the next sweep removes it");
        Directory.Exists(Path.Combine(world.Place.Root, own)).Should().BeTrue("the sweep never removes the folder it runs from");
    }

    /// <summary>Finding 2: from an OLDER copy the sweep walks the others newest first (by stagedAtUtc) and hashes only until one
    /// verifies — that one is kept; a newer one that does not verify is retired; older ones are retired unhashed.</summary>
    [Fact]
    [Critical]
    public void The_run_start_sweep_hashes_only_the_newest_other_copy_until_one_verifies()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new StagingWorld("sweep-walk");
        var own = world.PlantVerified("the old copy the tasks still run", "0.3.7", new DateTimeOffset(2026, 9, 20, 8, 0, 0, TimeSpan.Zero));
        var broken = new string('b', 64);
        world.Plant(broken, Encoding.UTF8.GetBytes("bytes that do not hash to the name"), Record(broken, Release, new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero)));
        var good = world.PlantVerified("the newest copy that verifies", "0.3.9", new DateTimeOffset(2026, 10, 10, 8, 0, 0, TimeSpan.Zero));
        var older = world.PlantVerified("an older copy", "0.3.8", new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero));
        var counting = new CountingOpens(world.Files);

        var sweep = Staging.Sweep(world.Access with { Archive = counting }, own);

        counting.Opens.Should().Be(2, "the broken newest one and the next, which verifies — nothing else");
        sweep.Retained.Select(f => f.Digest).Should().Equal([good]);
        sweep.Swept.Select(f => f.Digest).Should().BeEquivalentTo([broken, older]);
        sweep.Swept.Single(f => f.Digest == broken).Why.Should().StartWith("unverified");
        Directory.Exists(Path.Combine(world.Place.Root, own)).Should().BeTrue();
    }

    [Fact]
    [Critical]
    public void Remove_never_touches_a_folder_that_is_not_a_digest()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), WindowsOnly);
        using var world = new StagingWorld("remove-other");
        var olderDigest = new string('a', 64);
        world.Plant(olderDigest, Encoding.UTF8.GetBytes("an older copy"), Record(olderDigest, "0.3.9"));
        var notes = Path.Combine(world.Place.Root, "notes");
        Directory.CreateDirectory(notes);
        File.WriteAllText(Path.Combine(notes, "kept.txt"), "a person's file");
        var upper = Path.Combine(world.Place.Root, new string('D', 64));
        Directory.CreateDirectory(upper);
        File.WriteAllText(Path.Combine(upper, StagedCopies.ExeName), "not ours: a digest is written lower-case");
        var shorter = Path.Combine(world.Place.Root, new string('a', 63));
        Directory.CreateDirectory(shorter);
        var loose = Path.Combine(world.Place.Root, "readme.txt");
        File.WriteAllText(loose, "a loose file");

        var report = Staging.Remove(world.Access);

        report.Removed.Select(f => f.Digest).Should().Equal(olderDigest);
        report.Untouched.Should().BeEquivalentTo([notes, upper, shorter, loose]);
        report.RootRemoved.Should().BeFalse();
        File.ReadAllText(Path.Combine(notes, "kept.txt")).Should().Be("a person's file");
        File.Exists(Path.Combine(upper, StagedCopies.ExeName)).Should().BeTrue();
        Directory.Exists(shorter).Should().BeTrue();
        File.Exists(loose).Should().BeTrue();
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string Record(string sha, string version) => Record(sha, version, new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero));

    private static string Record(string sha, string version, DateTimeOffset stagedAt) =>
        $$"""{ "version": "{{version}}", "sha256": "{{sha}}", "stagedAtUtc": "{{stagedAt:yyyy-MM-ddTHH:mm:ss}}+00:00", "source": "C:\\Users\\user\\.vscode\\extensions\\x\\bin\\wsl-care.exe" }""";

    /// <summary>The test's own stand-in for a running image: the exe held open with no delete sharing, so a delete fails with a
    /// sharing violation until the handle is released.</summary>
    private static FileStream Executing(string exe) => new(exe, FileMode.Open, FileAccess.Read, FileShare.Read);

    /// <summary>Every call of the real seam, each one overridable — the base of the fault seams below.</summary>
    private class SeamOver(IArchiveFiles inner) : IArchiveFiles
    {
        protected IArchiveFiles Inner => inner;

        public virtual SourceOpen OpenSource(string layoutRoot, string path) => inner.OpenSource(layoutRoot, path);

        public FolderBeneath OpenFolderBeneath(string baseFolder, IReadOnlyList<string> levels, DeletionScope scope) => inner.OpenFolderBeneath(baseFolder, levels, scope);

        public FolderBeneath OpenExistingFolderBeneath(string baseFolder, IReadOnlyList<string> levels) => inner.OpenExistingFolderBeneath(baseFolder, levels);

        public DurableAppend AppendDurably(BeneathFolder folder, string name, ReadOnlySpan<byte> bytes, DeletionScope scope) => inner.AppendDurably(folder, name, bytes, scope);

        public FileReadResult ReadCapped(BeneathFolder folder, string name, int maxBytes) => inner.ReadCapped(folder, name, maxBytes);

        public VerifiedRemoval RemoveIfUnchanged(BeneathFolder folder, string name, string expectedSha256, DeletionScope scope) => inner.RemoveIfUnchanged(folder, name, expectedSha256, scope);

        public ExclusiveFile CreateExclusive(BeneathFolder folder, string name, DeletionScope scope) => inner.CreateExclusive(folder, name, scope);

        public virtual FileHash ReadBack(BeneathFolder folder, string name) => inner.ReadBack(folder, name);

        public virtual VerifiedRemoval RemoveOwnCopy(BeneathFolder folder, string name, FileIdentity created, DeletionScope scope) => inner.RemoveOwnCopy(folder, name, created, scope);

        public virtual FolderFlush FlushFolder(BeneathFolder folder) => inner.FlushFolder(folder);

        public NoReplaceRename QuarantineRename(string layoutRoot, string path, string quarantinedName, DeletionScope scope) => inner.QuarantineRename(layoutRoot, path, quarantinedName, scope);

        public NoReplaceRename RenameBack(string layoutRoot, string quarantinedPath, string originalName, DeletionScope scope) => inner.RenameBack(layoutRoot, quarantinedPath, originalName, scope);

        public NoReplaceRename PromoteRestored(string layoutRoot, string temporaryPath, string finalName, DeletionScope scope) => inner.PromoteRestored(layoutRoot, temporaryPath, finalName, scope);

        public VerifiedRemoval RemoveVerified(string layoutRoot, string path, string expectedSha256, string archivedCopy, DeletionScope scope) => inner.RemoveVerified(layoutRoot, path, expectedSha256, archivedCopy, scope);

        public VerifiedRemoval RemoveEmptyFolder(string layoutRoot, string folder, DeletionScope scope) => inner.RemoveEmptyFolder(layoutRoot, folder, scope);
    }

    /// <summary>Counts every no-link open — each one a file read to be hashed.</summary>
    private sealed class CountingOpens(IArchiveFiles inner) : SeamOver(inner)
    {
        public int Opens { get; private set; }

        public override SourceOpen OpenSource(string layoutRoot, string path)
        {
            Opens++;
            return Inner.OpenSource(layoutRoot, path);
        }
    }

    /// <summary>A Windows layout under a temporary root, the product's file system over it, and a source exe outside the staging root
    /// (where the extension folder's would be).</summary>
    private sealed class StagingWorld : IDisposable
    {
        private readonly TempRoot _temp;

        public StagingWorld(string purpose)
        {
            _temp = new TempRoot(purpose);
            var paths = new WindowsHostPaths(WindowsEnvironment.Sandboxed(_temp.Path));
            Files = new PhysicalFileSystem(paths) { OwnersAreThisProcess = true };
            Place = StagingPlace.For(paths);
            Source = _temp.File("Users/user/.vscode/extensions/x/bin/wsl-care.exe", string.Empty);
            File.WriteAllBytes(Source, ExeBytes);
        }

        public PhysicalFileSystem Files { get; }

        public StagingPlace Place { get; }

        public string Source { get; }

        public StageInput Input() => new(Place, Source, OwnVersion, Now, Cap, Files, Files);

        public StagingAccess Access => new(Place, Files, Files, Cap, Now);

        public string StageJson(string digest) => Path.Combine(Place.Root, digest, StageRecord.FileName);

        /// <summary>A digest folder with an exe of <paramref name="bytes"/> and, unless empty, a stage.json; the exe's path.</summary>
        public string Plant(string digest, byte[] bytes, string record)
        {
            var folder = Path.Combine(Place.Root, digest);
            Directory.CreateDirectory(folder);
            var exe = Path.Combine(folder, StagedCopies.ExeName);
            File.WriteAllBytes(exe, bytes);
            if (record.Length > 0)
            {
                File.WriteAllText(Path.Combine(folder, StageRecord.FileName), record);
            }

            return exe;
        }

        /// <summary>A VERIFIED digest folder: an exe whose bytes hash to its folder's name and an agreeing stage.json; the digest.</summary>
        public string PlantVerified(string content, string version, DateTimeOffset stagedAt)
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            var digest = Sha(bytes);
            Plant(digest, bytes, Record(digest, version, stagedAt));
            return digest;
        }

        public void Dispose() => _temp.Dispose();
    }
}
