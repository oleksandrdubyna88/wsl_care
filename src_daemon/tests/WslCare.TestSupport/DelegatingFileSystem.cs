using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;

namespace WslCare.TestSupport;

/// <summary>
/// An <see cref="IFileSystem"/> that hands every call to <paramref name="inner"/> — the base of every test double
/// that changes ONE answer of the real file system (a refused write, a link table, a failing append), so a member
/// added to the seam is delegated once here rather than in every double.
/// </summary>
public class DelegatingFileSystem(IFileSystem inner) : IFileSystem
{
    /// <summary>What every call is handed to — for a double that re-implements a DEFAULT member of the seam (the bounded listing,
    /// plan §15q E7.S2d) and must still reach the real one. The bounded listing is deliberately NOT delegated here: a double that
    /// overrides the unbounded <see cref="ListEntries(string)"/> keeps answering through the seam's default.</summary>
    protected IFileSystem Inner => inner;

    public virtual FileReadResult ReadFile(string path) => inner.ReadFile(path);

    public virtual FileReadResult ReadRegularFile(string path, int maxBytes) => inner.ReadRegularFile(path, maxBytes);

    public virtual FileReadResult ReadStateFile(string path, int maxBytes) => inner.ReadStateFile(path, maxBytes);

    public virtual FileReadResult ReadUserFile(string path, int maxBytes, uint owner, string beneath) => inner.ReadUserFile(path, maxBytes, owner, beneath);

    public virtual FileReadResult ReadNoFollowFile(string path, int maxBytes) => inner.ReadNoFollowFile(path, maxBytes);

    public virtual DeletionVerdict ReplaceLinkWithFile(string path, ReadOnlySpan<byte> content, DeletionScope scope) => inner.ReplaceLinkWithFile(path, content, scope);

    public virtual bool FileExists(string path) => inner.FileExists(path);

    public virtual bool DirectoryExists(string path) => inner.DirectoryExists(path);

    public virtual IReadOnlyList<string> ListDirectories(string path) => inner.ListDirectories(path);

    public virtual LinkReadResult ReadLink(string path) => inner.ReadLink(path);

    public virtual VolumeReadResult MeasureVolume(string path) => inner.MeasureVolume(path);

    public virtual FileSizeResult FileSize(string path) => inner.FileSize(path);

    public virtual DirectoryTimeResult DirectoryLastWrite(string path) => inner.DirectoryLastWrite(path);

    public virtual IReadOnlyList<string> ListFiles(string path) => inner.ListFiles(path);

    public virtual TreeMeasure MeasureTree(string path, TreeLimits limits, IReadOnlySet<string> countOnlyUnder, IReadOnlySet<string> neverEnter, CancellationToken cancellationToken) =>
        inner.MeasureTree(path, limits, countOnlyUnder, neverEnter, cancellationToken);

    public virtual TreeMeasure WalkTree(string path, TreeLimits limits, TreeRules rules, CancellationToken cancellationToken) =>
        inner.WalkTree(path, limits, rules, cancellationToken);

    public virtual IReadOnlyList<FileEntry> ListEntries(string path) => inner.ListEntries(path);

    public virtual RealPathResult ResolvePath(string path) => inner.ResolvePath(path);

    public virtual string OwnerSidOf(string path) => inner.OwnerSidOf(path);

    public virtual (uint Major, uint Minor)? DeviceOf(string path) => inner.DeviceOf(path);

    public virtual WslCare.Core.Collectors.Reading<string> FolderFinalPath(string path) => inner.FolderFinalPath(path);

    public virtual WriteAccess ProbeWriteAccess(string directory) => inner.ProbeWriteAccess(directory);

    public virtual ExclusiveLock TryLockExclusive(string lockPath) => inner.TryLockExclusive(lockPath);

    public virtual DeletionVerdict RewriteLines(string path, Func<IReadOnlyList<string>, IReadOnlyList<string>> keep, DeletionScope scope, TimeSpan lockTimeout) =>
        inner.RewriteLines(path, keep, scope, lockTimeout);

    public virtual void CreateDirectory(string path) => inner.CreateDirectory(path);

    public virtual DeletionVerdict WriteFileAtomically(string path, ReadOnlySpan<byte> content, DeletionScope scope) => inner.WriteFileAtomically(path, content, scope);

    public virtual DeletionVerdict WritePrivateFileAtomically(string path, ReadOnlySpan<byte> content, DeletionScope scope) => inner.WritePrivateFileAtomically(path, content, scope);

    public virtual ExclusiveCreate CreateFileExclusively(string path, ReadOnlySpan<byte> content, DeletionScope scope) => inner.CreateFileExclusively(path, content, scope);

    public virtual void AppendLine(string path, string line, TimeSpan lockTimeout) => inner.AppendLine(path, line, lockTimeout);

    public virtual DeletionVerdict DeleteFile(string path, DeletionScope scope) => inner.DeleteFile(path, scope);

    public virtual DeletionVerdict DeleteDirectory(string path, DeletionScope scope) => inner.DeleteDirectory(path, scope);

    public virtual DeletionVerdict DeleteEmptyDirectory(string path, DeletionScope scope) => inner.DeleteEmptyDirectory(path, scope);

    public virtual string HashFile(string path) => inner.HashFile(path);

    public virtual DeletionVerdict ReplaceFile(string from, string to, DeletionScope scope) => inner.ReplaceFile(from, to, scope);

    public virtual DeletionVerdict CopyFile(string from, string to, DeletionScope scope) => inner.CopyFile(from, to, scope);

    public virtual DeletionVerdict MoveFile(string from, string to, DeletionScope scope) => inner.MoveFile(from, to, scope);

    public virtual DeletionVerdict MoveDirectory(string from, string to, DeletionScope scope) => inner.MoveDirectory(from, to, scope);
}
