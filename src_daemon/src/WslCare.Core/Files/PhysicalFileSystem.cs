using WslCare.Core.Config;
using System.Security.Cryptography;
using System.Text;

using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;

namespace WslCare.Core.Files;

/// <summary>
/// The disk, behind <see cref="IFileSystem"/>. The ONLY file under <c>src_daemon/src</c> that may
/// call <c>File.Delete</c>, <c>File.Move</c>, <c>Directory.Delete</c> or <c>Directory.Move</c> — the
/// architecture test holds every other file to that.
/// </summary>
/// <remarks>
/// <para>Every destructive method resolves the target (and, for a move, the destination, and always
/// the declared root) to its REAL path through <see cref="RealPath"/>, asks the
/// <see cref="DeletionPolicy"/>, and only then acts. A path whose real location cannot be established
/// — a component that cannot be inspected, a cycle of links — is refused by
/// <see cref="DeletionRule.Unresolvable"/>: fail closed. The protected roots are resolved once, at
/// construction, for the reason given on <see cref="ProtectedRoots"/>.</para>
/// <para>The atomic write also ACTS on the real paths it judged and checks them again just before the
/// rename; see <see cref="WriteFileAtomically"/> for the window that remains.</para>
/// </remarks>
public sealed partial class PhysicalFileSystem : IFileSystem, IArchiveFiles
{
    private static readonly RealPathResult NoDestination = new RealPathResult.Resolved(string.Empty);

    private readonly PathRules _rules = PathRules.ForThisOs;
    private readonly DeletionPolicy _policy;
    private readonly string _home;
    private readonly Func<string, string?> _readLinkTarget;
    private readonly Action<AtomicWriteStep, string> _onAtomicWriteStep;
    private readonly Action<ArchiveFileStep, string> _onArchiveStep;

    public PhysicalFileSystem(IHostPaths paths)
        : this(paths, ReadLinkTarget, static (_, _) => { })
    {
    }

    /// <summary>The seams, for tests only: <paramref name="readLinkTarget"/> stands in for the disk's
    /// answer about one component (it may throw, as the real one does for a component it cannot
    /// inspect), and <paramref name="onAtomicWriteStep"/> runs between the steps of
    /// <see cref="WriteFileAtomically"/>, so a test can swap a link in at the exact moment a race would.</summary>
    internal PhysicalFileSystem(IHostPaths paths, Func<string, string?> readLinkTarget, Action<AtomicWriteStep, string> onAtomicWriteStep)
        : this(paths, readLinkTarget, onAtomicWriteStep, static (_, _) => { })
    {
    }

    /// <summary>The same seams and the archive's fault seam (plan §15r E9.S2a): <paramref name="onArchiveStep"/> runs between the
    /// primitive steps of every <see cref="IArchiveFiles"/> verb, so a test can throw — or kill — at each of them.</summary>
    internal PhysicalFileSystem(IHostPaths paths, Func<string, string?> readLinkTarget, Action<AtomicWriteStep, string> onAtomicWriteStep, Action<ArchiveFileStep, string> onArchiveStep)
    {
        _readLinkTarget = readLinkTarget;
        _onAtomicWriteStep = onAtomicWriteStep;
        _onArchiveStep = onArchiveStep;
        _home = paths.Home;
        _policy = new DeletionPolicy(ProtectedRoots.From(paths, RealOrSpelled), _rules);
    }

    public FileReadResult ReadFile(string path) => ReadFile(path, RootFileCaps.History);

    /// <summary>Reads at most one byte past <paramref name="maxBytes"/> — never the whole of a file that grew (review N-5).</summary>
    public FileReadResult ReadFile(string path, int maxBytes)
    {
        try
        {
            using var stream = OpenForReading(path);
            var bytes = Bounded(stream, maxBytes);
            return bytes.Length > maxBytes ? new FileReadResult.Unreadable(FileReadResult.TooLarge(maxBytes)) : new FileReadResult.Content(bytes);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new FileReadResult.Missing();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new FileReadResult.Unreadable(e.Message);
        }
    }

    public FileReadResult ReadRegularFile(string path, int maxBytes) => RegularFiles.Read(path, maxBytes);

    /// <summary>The uid a state file must be owned by on Linux (<see cref="ReadStateFile"/>): root — unless a sandbox (a test,
    /// <c>WSL_CARE_ROOT</c>) says the state there is its own process's.</summary>
    public uint TrustedStateOwner { get; init; }

    public FileReadResult ReadStateFile(string path, int maxBytes) => RegularFiles.ReadOwned(path, maxBytes, TrustedStateOwner);

    /// <summary>Under a sandbox (a test, <c>WSL_CARE_ROOT</c>) every file is this process's own, whoever it is read for: the
    /// owner a caller names is then this process's uid. False — the owner checked as named — on a machine.</summary>
    public bool OwnersAreThisProcess { get; init; }

    public FileReadResult ReadUserFile(string path, int maxBytes, uint owner, string beneath) =>
        BeneathFiles.Read(beneath, path, maxBytes, OwnersAreThisProcess ? RegularFiles.EffectiveUid() : owner);

    public FileReadResult ReadNoFollowFile(string path, int maxBytes) => BeneathFiles.Read(BeneathFiles.DriveBase(path), path, maxBytes, owner: null);

    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public IReadOnlyList<string> ListDirectories(string path) =>
        Directory.Exists(path) ? Ordinal(Directory.GetDirectories(path)) : [];

    /// <summary>A listing in ordinal order — the disk's own order is the filesystem's (see <see cref="IFileSystem.ListDirectories"/>).</summary>
    private static string[] Ordinal(string[] paths)
    {
        Array.Sort(paths, StringComparer.Ordinal);
        return paths;
    }

    /// <summary>Through the same reader the deletion policy trusts (attributes first, then the target),
    /// so "cannot be inspected" is an answer here too rather than a silent "not a link".</summary>
    public LinkReadResult ReadLink(string path)
    {
        try
        {
            return _readLinkTarget(path) is { } target ? new LinkReadResult.Target(target) : new LinkReadResult.NotALink();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new LinkReadResult.Unreadable(e.Message);
        }
    }

    public VolumeReadResult MeasureVolume(string path)
    {
        try
        {
            var drive = new DriveInfo(path);
            return new VolumeReadResult.Measured(drive.TotalSize, drive.TotalFreeSpace, drive.AvailableFreeSpace);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new VolumeReadResult.Unreadable(e.Message);
        }
    }

    public FileSizeResult FileSize(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? new FileSizeResult.Measured(info.Length, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)) { CreatedAt = new DateTimeOffset(info.CreationTimeUtc, TimeSpan.Zero) } : NotAFile(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new FileSizeResult.Unreadable(e.Message);
        }
    }

    /// <summary>A file <see cref="FileInfo.Exists"/> denies: <see cref="FileSizeResult.Missing"/> only when the file system SAYS there is no
    /// such file (or it is not a file) — <c>Exists</c> also answers false for one it may not look at (access denied), which is
    /// unreadable, not missing (the E9.S5 amendment's own review, finding 1: an unreadable recent file read as idle).</summary>
    private static FileSizeResult NotAFile(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
            return new FileSizeResult.Missing();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new FileSizeResult.Missing();
        }
    }

    public DirectoryTimeResult DirectoryLastWrite(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            return info.Exists ? new DirectoryTimeResult.Measured(new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)) { CreatedAt = new DateTimeOffset(info.CreationTimeUtc, TimeSpan.Zero) } : new DirectoryTimeResult.Missing();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new DirectoryTimeResult.Unreadable(e.Message);
        }
    }

    public IReadOnlyList<string> ListFiles(string path) =>
        Directory.Exists(path) ? Ordinal(Directory.GetFiles(path)) : [];

    public TreeMeasure MeasureTree(string path, TreeLimits limits, IReadOnlySet<string> countOnlyUnder, IReadOnlySet<string> neverEnter, CancellationToken cancellationToken) =>
        TreeWalk.Measure(path, limits, countOnlyUnder, neverEnter, cancellationToken);

    public TreeMeasure WalkTree(string path, TreeLimits limits, TreeRules rules, CancellationToken cancellationToken) =>
        TreeWalk.Measure(path, limits, rules, TreeWalk.DeviceOf, cancellationToken);

    public RealPathResult ResolvePath(string path) => Real(path);

    public (uint Major, uint Minor)? DeviceOf(string path) => TreeWalk.DeviceOf(path);

    public IReadOnlyList<FileEntry> ListEntries(string path)
    {
        try
        {
            return Directory.Exists(path) ? [.. Listing(path).OrderBy(e => e.Name, StringComparer.Ordinal)] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Plan §15q E7.S2d, consultation C-1: enumerated lazily — the cap, the deadline and the cancellation asked at every
    /// entry — and an error is <see cref="EntryListing.Unreadable"/>: the enumeration does NOT ignore what it cannot read.</summary>
    public EntryListing ListEntries(string path, ListingBounds bounds)
    {
        try
        {
            return Directory.Exists(path) ? Bounded(path, bounds) : Absent(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new EntryListing.Unreadable($"{path} could not be listed: {e.Message}");
        }
    }

    /// <summary>Final code round finding 4: <c>Directory.Exists</c> answers false both for a folder that is not there and for one
    /// behind a parent this process may not traverse. The attributes tell them apart: not there throws "not found" (an empty,
    /// whole listing); behind an untraversable parent throws "access denied", which the caller answers <c>Unreadable</c>. A FILE
    /// at the path has nothing to list.</summary>
    private static EntryListing.Listed Absent(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            // Not there: nothing to list, and that is the whole answer.
        }

        return new EntryListing.Listed([], true, string.Empty);
    }

    private static EntryListing.Listed Bounded(string path, ListingBounds bounds)
    {
        var taken = new List<FileEntry>();
        foreach (var entry in Listing(path, ignoreInaccessible: false))
        {
            if (StopReason(taken.Count, path, bounds) is { Length: > 0 } stop)
            {
                return new EntryListing.Listed(Sorted(taken), false, stop);
            }

            taken.Add(entry);
        }

        return new EntryListing.Listed(Sorted(taken), true, string.Empty);
    }

    private static string StopReason(int taken, string path, ListingBounds bounds)
    {
        bounds.Token.ThrowIfCancellationRequested();
        return taken >= bounds.MaxEntries ? EntryListing.StoppedAt(bounds.MaxEntries, path)
            : bounds.OutOfTime() ? EntryListing.OutOfTime(path)
            : string.Empty;
    }

    private static List<FileEntry> Sorted(List<FileEntry> entries) => [.. entries.OrderBy(e => e.Name, StringComparer.Ordinal)];

    /// <summary>One non-recursive listing: the enumeration's own stat data, no entry opened, a link reported as one.</summary>
    private static System.IO.Enumeration.FileSystemEnumerable<FileEntry> Listing(string path, bool ignoreInaccessible = true) =>
        new(path, (ref System.IO.Enumeration.FileSystemEntry e) => new FileEntry(
                e.FileName.ToString(),
                e.Attributes.HasFlag(FileAttributes.ReparsePoint) ? EntryKind.Link : e.IsDirectory ? EntryKind.Directory : EntryKind.File,
                e.IsDirectory ? 0 : e.Length,
                e.LastWriteTimeUtc)
        { CreatedUtc = e.CreationTimeUtc },
            new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = ignoreInaccessible, AttributesToSkip = 0, ReturnSpecialDirectories = false });

    public WriteAccess ProbeWriteAccess(string directory)
    {
        try
        {
            CreateDirectory(directory);
            return ProbeFolder(directory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new WriteAccess.NotWritable($"{directory} is not writable by this process ({e.Message})");
        }
    }

    /// <summary>Plan §15r D7: the archive's base is never created — a missing folder (or one removed between a check and this
    /// probe) is not writable, because the probe file is created INSIDE the folder and nothing above it is made.</summary>
    public WriteAccess ProbeExistingWriteAccess(string directory)
    {
        try
        {
            return ProbeFolder(directory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new WriteAccess.NotWritable(e is DirectoryNotFoundException ? $"{directory} does not exist; it is never created" : $"{directory} is not writable by this process ({e.Message})");
        }
    }

    /// <summary>A temporary file created in <paramref name="directory"/> with delete-on-close and closed at once — throws when it
    /// cannot be created there.</summary>
    private static WriteAccess.Writable ProbeFolder(string directory)
    {
        using var probe = new FileStream(
            Path.Combine(directory, $".wsl-care-write-probe-{Guid.NewGuid():N}"),
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 1,
            FileOptions.DeleteOnClose);
        return new WriteAccess.Writable();
    }

    public ExclusiveLock TryLockExclusive(string lockPath)
    {
        try
        {
            CreateDirectory(Path.GetDirectoryName(lockPath) ?? lockPath);
            return new ExclusiveLock.Held(new FileStream(lockPath, LockOptions()));
        }
        catch (IOException e)
        {
            return new ExclusiveLock.Busy($"{lockPath} is held by another process ({e.Message})");
        }
    }

    public DeletionVerdict RewriteLines(string path, Func<IReadOnlyList<string>, IReadOnlyList<string>> keep, DeletionScope scope, TimeSpan lockTimeout)
    {
        using var held = AcquireLock(path + ".lock", lockTimeout);
        // Review C-M7: read under the same cap as every other read of a growing file; one past it is not rewritten (and not lost).
        IReadOnlyList<string> current;
        switch (ReadFile(path, RootFileCaps.History))
        {
            case FileReadResult.Content content:
                current = [.. Encoding.UTF8.GetString(content.Bytes).Split('\n').Where(l => l.Length > 0)];
                break;
            case FileReadResult.Unreadable unreadable:
                return DeletionVerdict.Refuse(DeletionRule.Unresolvable, $"{path} is not rewritten: {unreadable.Reason}");
            default:
                current = [];
                break;
        }

        var kept = keep(current);
        if (kept.SequenceEqual(current, StringComparer.Ordinal))
        {
            return DeletionVerdict.Allowed;
        }

        var text = kept.Count == 0 ? string.Empty : string.Join('\n', kept) + "\n";
        return WriteFileAtomically(path, Encoding.UTF8.GetBytes(text), scope);
    }

    /// <summary>On Linux every folder this makes is created 0755 — the umask can only tighten it, never leave it group or world
    /// writable (E6.S1 review S1: under a root umask of 000 the state's folders came out 0777).</summary>
    public void CreateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
            return;
        }

        CreateEachLevel(path);
    }

    /// <summary>Every missing folder from the deepest existing ancestor down, each created with <see cref="FolderMode"/> —
    /// <c>Directory.CreateDirectory(path, mode)</c> gives the mode to the LEAF only and makes the ancestors with the default (0777
    /// under a umask of 000: the state directory came out world writable, E6.S1 review S1).</summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void CreateEachLevel(string path)
    {
        var missing = new Stack<string>();
        for (var level = Path.GetFullPath(path); !Directory.Exists(level); level = Path.GetDirectoryName(level) ?? level)
        {
            missing.Push(level);
            if (Path.GetDirectoryName(level) is null)
            {
                break;
            }
        }

        while (missing.TryPop(out var level))
        {
            Directory.CreateDirectory(level, FolderMode);
        }
    }

    private const UnixFileMode FolderMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    /// <summary>
    /// Judge the target, build the temporary file inside the target's RESOLVED parent and judge it too,
    /// write it, resolve the target and its parent again, and rename — on the resolved paths, never on
    /// the spelling the caller passed.
    /// </summary>
    /// <remarks>
    /// <para>What this closes: a link swapped in after the target was approved (the temporary file would
    /// be created through it) and one swapped in after the temporary file was written (the rename would
    /// follow it). Either is refused — by the policy when the new place is outside the scope or
    /// protected, by <see cref="DeletionRule.PathChanged"/> when it is merely not the approved place —
    /// and the temporary file is removed through the policy like any delete (left, and named, when the
    /// swap carried it somewhere the scope may not reach).</para>
    /// <para>What remains — the residual window: between the last check and the rename itself a
    /// component can still be swapped, because the rename takes a path and the kernel resolves it again.
    /// Closing that needs a rename relative to a directory handle held open since the check
    /// (<c>renameat</c> / <c>SetFileInformationByHandle</c>), which .NET does not expose and this code
    /// does not P/Invoke. Exploiting that window needs write access to the directory being written — for
    /// the one caller today, the user's own config directory — which means being the same user: outside
    /// the threat model (the policy guards against this product's own mistakes and against links planted
    /// where a cleanup walks, not against the account it runs as).</para>
    /// </remarks>
    public DeletionVerdict WriteFileAtomically(string path, ReadOnlySpan<byte> content, DeletionScope scope) => WriteAtomically(path, content, scope, RegularFiles.MakeReadable);

    /// <summary>The atomic write, the file kept 0600 (it is created so and never widened).</summary>
    public DeletionVerdict WritePrivateFileAtomically(string path, ReadOnlySpan<byte> content, DeletionScope scope) => WriteAtomically(path, content, scope, static _ => { });

    public DeletionVerdict WriteProgramAtomically(string path, ReadOnlySpan<byte> content, DeletionScope scope) => WriteAtomically(path, content, scope, RegularFiles.MakeStartable);

    private DeletionVerdict WriteAtomically(string path, ReadOnlySpan<byte> content, DeletionScope scope, Action<string> setMode)
    {
        var target = Judge(FileOperation.Delete, path, string.Empty, scope);
        if (!target.Verdict.IsAllowed)
        {
            return target.Verdict;
        }

        _onAtomicWriteStep(AtomicWriteStep.TargetApproved, target.RealPath);
        var temp = JudgeTemp(target, scope);
        if (!temp.Verdict.IsAllowed)
        {
            return temp.Verdict;
        }

        WriteNew(temp.RealPath, content);
        _onAtomicWriteStep(AtomicWriteStep.TempWritten, temp.RealPath);
        setMode(temp.RealPath);

        var recheck = Revalidate(path, target, scope);
        if (!recheck.IsAllowed)
        {
            return Abandon(temp.RealPath, scope, recheck);
        }

        MoveReplacing(temp.RealPath, target.RealPath);
        return target.Verdict;
    }

    /// <summary>
    /// E7.S0 review C3: a regular file in place of the symbolic link at <paramref name="path"/> — the LINK is replaced, never the
    /// file it points at. Judged where the link itself lives (its folder's real path and its own name, inside
    /// <paramref name="scope"/>); the new file is written beside it 0600, made 0644 and renamed over the link. A path that is no
    /// longer a link takes the ordinary atomic write.
    /// </summary>
    public DeletionVerdict ReplaceLinkWithFile(string path, ReadOnlySpan<byte> content, DeletionScope scope)
    {
        var parent = Real(Path.GetDirectoryName(path) ?? path);
        var root = Real(scope.Root);
        if (FirstFailure(parent, root) is { } failure)
        {
            return DeletionPolicy.Unresolvable(FileOperation.Delete, scope.Action, path, failure.Component, failure.Reason);
        }

        var linkItself = Path.Combine(PathOf(parent), Path.GetFileName(path));
        var verdict = _policy.Decide(new DeletionRequest(FileOperation.Delete, linkItself, string.Empty, PathOf(root), scope.Action, scope.Permit));
        if (!verdict.IsAllowed || ReadLinkTarget(linkItself) is null)
        {
            return verdict.IsAllowed ? WriteFileAtomically(path, content, scope) : verdict;
        }

        var temp = $"{linkItself}.{Guid.NewGuid():N}.tmp";
        WriteNew(temp, content);
        RegularFiles.MakeReadable(temp);
        MoveReplacing(temp, linkItself);
        return verdict;
    }

    public ExclusiveCreate CreateFileExclusively(string path, ReadOnlySpan<byte> content, DeletionScope scope)
    {
        EnsureParent(path);
        var target = Judge(FileOperation.Delete, path, string.Empty, scope);
        var temp = target.Verdict.IsAllowed ? JudgeTemp(target, scope) : target;
        if (!temp.Verdict.IsAllowed)
        {
            return new ExclusiveCreate.Refused(Reason(temp.Verdict));
        }

        WriteNew(temp.RealPath, content);
        _onAtomicWriteStep(AtomicWriteStep.TempWritten, temp.RealPath);
        RegularFiles.MakeReadable(temp.RealPath);
        var recheck = Revalidate(path, target, scope);
        if (!recheck.IsAllowed)
        {
            return new ExclusiveCreate.Refused(Reason(Abandon(temp.RealPath, scope, recheck)));
        }

        var created = LinkNew(temp.RealPath, target.RealPath);
        DeleteFile(temp.RealPath, scope);
        return created ? new ExclusiveCreate.Created() : new ExclusiveCreate.AlreadyExists();
    }

    /// <summary>A second name <paramref name="to"/> for <paramref name="from"/> only when <paramref name="to"/> does not exist —
    /// atomically: <c>link(2)</c> on Linux, a non-replacing move on Windows. False when the name existed.</summary>
    private static bool LinkNew(string from, string to)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                File.Move(from, to, overwrite: false);
                return true;
            }
            catch (IOException) when (File.Exists(to))
            {
                return false;
            }
        }

        return RegularFiles.LinkErrno(from, to) switch
        {
            0 => true,
            RegularFiles.NameExists => false,
            var errno => throw new IOException($"link {from} -> {to} failed (errno {errno})"),
        };
    }

    /// <summary>The parent of an exclusively created file: made when missing — 0755 on Linux, whatever the umask.</summary>
    private static void EnsureParent(string path)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(path));
        if (parent is null || Directory.Exists(parent))
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(parent);
            return;
        }

        // mkdir(2) masks the mode with the umask (a root shell with umask 077 made it 0700, and the unprivileged status could no
        // longer see the queue — E6.S1, DetachFlows): the mode is SET after the folder exists.
        CreateEachLevel(parent);
        File.SetUnixFileMode(parent, FolderMode);
    }

    private static string Reason(DeletionVerdict verdict) => verdict is DeletionVerdict.Refused refused ? refused.Reason : "refused by the deletion policy";

    /// <summary>
    /// The rename over the target, of the atomic write and of a file for a shared folder. On Windows a rename onto a file another handle holds open is refused
    /// (access denied) even when that handle shares delete — a reader of <c>running.json</c> or the history holds it for
    /// microseconds — so the rename is retried for up to <see cref="ReplaceRetryFor"/> before the failure is thrown. On Linux
    /// a rename never meets an open file, and a failure is real at once. Each refusal that will be retried is reported as
    /// <see cref="AtomicWriteStep.ReplaceRefused"/> first, so a test can let its reader go at the moment the wait begins
    /// instead of guessing when that is.
    /// </summary>
    private void MoveReplacing(string from, string to)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                File.Move(from, to, overwrite: true);
                return;
            }
            catch (Exception e) when (IsHeldOpenOnWindows(e) && started.Elapsed < ReplaceRetryFor)
            {
                _onAtomicWriteStep(AtomicWriteStep.ReplaceRefused, to);
                Thread.Sleep(Tuning.Current.Milliseconds(ConfigKeys.FileLocks.RenameRetrySleepMilliseconds));
            }
        }
    }

    /// <summary>The refusal Windows gives a rename onto a file a reader holds open — an access or I/O error that is not a
    /// missing file or folder.</summary>
    private static bool IsHeldOpenOnWindows(Exception e) =>
        OperatingSystem.IsWindows() && e is UnauthorizedAccessException or IOException && e is not (FileNotFoundException or DirectoryNotFoundException);

    /// <summary>How long the atomic write's rename waits out a reader on Windows.</summary>
    internal static TimeSpan ReplaceRetryFor => Tuning.Current.Milliseconds(ConfigKeys.FileLocks.RenameRetryMilliseconds);

    public void AppendLine(string path, string line, TimeSpan lockTimeout)
    {
        using var held = AcquireLock(path + ".lock", lockTimeout);
        var torn = EndsTorn(path);
        // Created 0644 at most (E6.S1 review S1): a root umask of 000 must not leave the history writable by every account.
        var options = new FileStreamOptions { Mode = FileMode.Append, Access = FileAccess.Write, Share = FileShare.Read };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        }

        using var stream = new FileStream(path, options);
        stream.Write(Encoding.UTF8.GetBytes((torn ? "\n" : string.Empty) + line + "\n"));
        stream.Flush(flushToDisk: true);
    }

    /// <summary>Whether the file's last byte is not a newline — the torn remains of a writer that died mid-append, which the
    /// next line must not continue (gate finding #6: it would swallow a whole record).</summary>
    private static bool EndsTorn(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        using var stream = OpenForReading(path);
        return EndsTorn(stream.SafeFileHandle);
    }

    /// <summary>Whether the file behind <paramref name="readable"/> is non-empty and its last byte is not a newline — the one test the
    /// history and the archive's month index share (review M3).</summary>
    internal static bool EndsTorn(Microsoft.Win32.SafeHandles.SafeFileHandle readable)
    {
        var length = RandomAccess.GetLength(readable);
        Span<byte> last = stackalloc byte[1];
        return length > 0 && RandomAccess.Read(readable, last, length - 1) == 1 && last[0] != (byte)'\n';
    }

    public DeletionVerdict DeleteFile(string path, DeletionScope scope) =>
        Act(Judge(FileOperation.Delete, path, string.Empty, scope).Verdict, () => File.Delete(path));

    public DeletionVerdict DeleteDirectory(string path, DeletionScope scope) =>
        Act(Judge(FileOperation.Delete, path, string.Empty, scope).Verdict, () => Directory.Delete(path, recursive: true));

    public DeletionVerdict DeleteEmptyDirectory(string path, DeletionScope scope) =>
        Act(Judge(FileOperation.Delete, path, string.Empty, scope).Verdict, () => Directory.Delete(path, recursive: false));

    public DeletionVerdict MoveFile(string from, string to, DeletionScope scope) =>
        Act(Judge(FileOperation.Move, from, to, scope).Verdict, () => File.Move(from, to));

    public string HashFile(string path)
    {
        using var stream = OpenForReading(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public DeletionVerdict ReplaceFile(string from, string to, DeletionScope scope) =>
        Act(Judge(FileOperation.Move, from, to, scope).Verdict, () => MoveReplacing(from, to));

    public DeletionVerdict CopyFile(string from, string to, DeletionScope scope) =>
        Act(Judge(FileOperation.Create, to, string.Empty, scope).Verdict, () =>
        {
            File.Copy(from, to);

            // The copy of a read-only file is read-only too, and could be neither used nor deleted. Only then: a NAS can refuse every
            // change of attributes to an account that may write files.
            var attributes = File.GetAttributes(to);
            if (attributes.HasFlag(FileAttributes.ReadOnly))
            {
                File.SetAttributes(to, attributes & ~FileAttributes.ReadOnly);
            }
        });

    public DeletionVerdict MoveDirectory(string from, string to, DeletionScope scope) =>
        Act(Judge(FileOperation.Move, from, to, scope).Verdict, () => Directory.Move(from, to));

    /// <summary>
    /// The real reader behind the seam: the link target of one component, <c>null</c> when it is not a
    /// link or does not exist, and an exception when it cannot be inspected.
    /// </summary>
    /// <remarks>Measured 2026-10-02 on Windows 11 and WSL Ubuntu (.NET 10), inside a directory this
    /// account was denied: <c>FileInfo.LinkTarget</c> answers <c>null</c> — it never throws, on either
    /// family — while <c>FileInfo.Attributes</c> throws <see cref="UnauthorizedAccessException"/>. So the
    /// attributes are read first: they throw for a component that cannot be inspected, answer <c>-1</c>
    /// for one that does not exist, and carry <c>ReparsePoint</c> for a symlink or a junction. A reparse
    /// point whose target cannot be read (a cloud placeholder, a broken reparse buffer) is not vouched
    /// for as a plain name either.</remarks>
    internal static string? ReadLinkTarget(string path)
    {
        var info = new FileInfo(path);
        var attributes = info.Attributes;
        if ((int)attributes == -1 || !attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return null;
        }

        return info.LinkTarget ?? throw new IOException($"{path} is a reparse point whose link target cannot be read");
    }

    private static DeletionVerdict Act(DeletionVerdict verdict, Action act)
    {
        if (verdict.IsAllowed)
        {
            act();
        }

        return verdict;
    }

    /// <summary>A decision and the real paths it was made on — the paths an atomic write then acts on.</summary>
    private sealed record Judged(DeletionVerdict Verdict, string RealPath, string RealDestination);

    private Judged Judge(FileOperation operation, string path, string destination, DeletionScope scope)
    {
        var target = Real(path);
        var moveTo = destination.Length == 0 ? NoDestination : Real(destination);
        var root = Real(scope.Root);
        if (FirstFailure(target, moveTo, root) is { } failure)
        {
            return new Judged(DeletionPolicy.Unresolvable(operation, scope.Action, path, failure.Component, failure.Reason), string.Empty, string.Empty);
        }

        var request = new DeletionRequest(operation, PathOf(target), PathOf(moveTo), PathOf(root), scope.Action, scope.Permit);
        return new Judged(_policy.Decide(request), request.RealPath, request.RealDestination);
    }

    private static RealPathResult.Unresolvable? FirstFailure(params RealPathResult[] results) =>
        results.OfType<RealPathResult.Unresolvable>().FirstOrDefault();

    private static string PathOf(RealPathResult result) => ((RealPathResult.Resolved)result).Path;

    /// <summary>The temporary file: a sibling of the REAL target, so it is created inside the approved
    /// parent (and the rename stays on one volume); unique, so two writers never share one; judged by
    /// the same scope before it exists, and refused if that parent no longer resolves to itself.</summary>
    private Judged JudgeTemp(Judged target, DeletionScope scope)
    {
        var temp = $"{target.RealPath}.{Guid.NewGuid():N}.tmp";
        var judged = Judge(FileOperation.Delete, temp, string.Empty, scope);
        return !judged.Verdict.IsAllowed || _rules.PathEquals(judged.RealPath, temp)
            ? judged
            : judged with { Verdict = DeletionPolicy.Changed(FileOperation.Delete, scope.Action, temp, judged.RealPath) };
    }

    /// <summary>A new temporary file, created 0600 on Linux (the umask can only tighten it) — never group or world writable while
    /// it is filled; the caller makes it 0644 once written (E6.S1 review S1: it was created 0666 minus the umask, then chmodded,
    /// and under a loose root umask another account could open it for writing in between and keep the descriptor).</summary>
    private static void WriteNew(string path, ReadOnlySpan<byte> content)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var stream = new FileStream(path, options);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    /// <summary>Immediately before the rename: the caller's path must still resolve to the approved real
    /// target, that target's parent to itself, and the policy must still allow it. (A real path holds no
    /// link, so "the target is now a link" shows up as resolving somewhere else.)</summary>
    private DeletionVerdict Revalidate(string path, Judged approved, DeletionScope scope)
    {
        var again = Judge(FileOperation.Delete, path, string.Empty, scope);
        if (!again.Verdict.IsAllowed)
        {
            return again.Verdict;
        }

        var parent = Path.GetDirectoryName(approved.RealPath) ?? approved.RealPath;
        var sameParent = Real(parent) is RealPathResult.Resolved resolved && _rules.PathEquals(resolved.Path, parent);
        return sameParent && _rules.PathEquals(again.RealPath, approved.RealPath)
            ? DeletionVerdict.Allowed
            : DeletionPolicy.Changed(FileOperation.Delete, scope.Action, path, again.RealPath);
    }

    /// <summary>The re-check refused: the temporary file is removed through the policy like any delete,
    /// or left — and named in the refusal — when the swap carried it where the scope may not reach.</summary>
    private DeletionVerdict Abandon(string temp, DeletionScope scope, DeletionVerdict refusal)
    {
        var removal = DeleteFile(temp, scope);
        return removal.IsAllowed || refusal is not DeletionVerdict.Refused refused
            ? refusal
            : DeletionVerdict.Refuse(refused.Rule, $"{refused.Reason}; the temporary file {temp} was left where it now is, because removing it was refused too");
    }

    /// <summary>The real path: absolute, every link followed, <c>..</c> applied to the real parent — or why not.</summary>
    private RealPathResult Real(string path) => RealPath.Resolve(Path.GetFullPath(path), _rules, Inspect);

    /// <summary>For <see cref="ProtectedRoots"/>: a protected root whose real path cannot be established
    /// is kept as spelled. Still fail closed — a target spelled under it is under it, and one that
    /// reaches it through a link passes the same uninspectable component and is refused as
    /// unresolvable.</summary>
    private string RealOrSpelled(string path) =>
        Real(path) is RealPathResult.Resolved resolved ? resolved.Path : Path.GetFullPath(path);

    /// <summary>One component, asked of the disk through the seam. An inspection that throws is a typed
    /// failure — never a plain name.</summary>
    private LinkInspection Inspect(string path)
    {
        try
        {
            return _readLinkTarget(path) is { } target ? new LinkInspection.Link(target) : LinkInspection.NotALink;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new LinkInspection.Uninspectable(e.Message);
        }
    }

    /// <summary>
    /// How <see cref="ReadFile"/> opens a file: sharing read, WRITE and DELETE, so a reader never blocks a writer. On
    /// Windows a reader that shares only read (what <c>File.ReadAllBytes</c> does) makes a concurrent
    /// <see cref="AppendLine"/> fail with a sharing violation — a run's history line lost — and the atomic replace of
    /// <see cref="WriteFileAtomically"/> fail too. Found as the flaky <c>RunRetentionTests</c> race under load
    /// (2026-10-03): retention reads the history right after its rewrite releases the lock, while a racing run appends.
    /// A line torn by a concurrent append is already read as unparseable (<c>RunHistory</c>).
    /// </summary>
    internal static FileStream OpenForReading(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>The stream's bytes up to <paramref name="maxBytes"/> + 1 — enough to tell "fits" from "too large" and no more.</summary>
    private static byte[] Bounded(Stream stream, int maxBytes)
    {
        using var bytes = new MemoryStream();
        var buffer = new byte[Math.Min(maxBytes + 1, 81920)];
        int read;
        while (bytes.Length <= maxBytes && (read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, maxBytes + 1 - bytes.Length))) > 0)
        {
            bytes.Write(buffer, 0, read);
        }

        return bytes.ToArray();
    }

    /// <summary>The exclusive open described on <see cref="IFileSystem.AppendLine"/>, retried until <paramref name="timeout"/>.</summary>
    /// <summary>A lock file opened or created — created 0644 at most on Linux (E6.S1 review S1: never group or world writable
    /// under a loose umask).</summary>
    private static FileStreamOptions LockOptions()
    {
        var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        }

        return options;
    }

    private static FileStream AcquireLock(string lockPath, TimeSpan timeout)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(lockPath, LockOptions());
            }
            catch (IOException) when (started.Elapsed < timeout)
            {
                Thread.Sleep(Random.Shared.Next(Tuning.Current.Int(ConfigKeys.FileLocks.LockJitterMinMilliseconds), Tuning.Current.Int(ConfigKeys.FileLocks.LockJitterMaxMilliseconds)));
            }
            catch (IOException e)
            {
                throw new TimeoutException($"could not take {lockPath} within {timeout.TotalSeconds:0.#} s", e);
            }
        }
    }
}

/// <summary>The points inside <see cref="PhysicalFileSystem.WriteFileAtomically"/> a test can stop at.</summary>
internal enum AtomicWriteStep
{
    /// <summary>The target was judged and allowed; nothing is written yet. The path is the real target.</summary>
    TargetApproved,

    /// <summary>The temporary file holds the new bytes; the final rename has not happened. The path is the temporary file.</summary>
    TempWritten,

    /// <summary>Windows refused the final rename because another handle holds the target open; it is retried after a pause.
    /// The path is the target. Never reported on Linux, where a rename does not meet an open file.</summary>
    ReplaceRefused,
}
