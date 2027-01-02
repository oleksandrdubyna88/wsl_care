using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;

namespace WslCare.TestSupport;

/// <summary>
/// The Windows layout under <c>C:\Users\user</c>, on whichever operating system runs the test: every <c>C:\</c> path is a path under a
/// temporary root, and the real <see cref="PhysicalFileSystem"/> reads and writes it there. So the Windows side of a verb is tested on the
/// Linux legs too. It proves nothing about the deletion policy's Windows rules: the policy judges the mapped path.
/// </summary>
public sealed class WindowsSandbox : IDisposable
{
    private const string Profile = "C:\\Users\\user";

    private readonly TempRoot _root;

    public WindowsSandbox(string purpose)
    {
        _root = new TempRoot(purpose);
        Files = new Mapped(new PhysicalFileSystem(HostPaths.ForThisMachine(_root.Path)) { TrustedStateOwner = RegularFiles.EffectiveUid(), OwnersAreThisProcess = true }, Real);
    }

    public WindowsHostPaths Paths { get; } = new(new WindowsEnvironment(Profile, $"{Profile}\\AppData\\Roaming", $"{Profile}\\AppData\\Local", "C:\\ProgramData", $"{Profile}\\AppData\\Local\\Temp"));

    public IFileSystem Files { get; }

    /// <summary>Where the file of a <c>C:\</c> path is on this machine.</summary>
    public string Real(string path) => Path.Combine([_root.Path, "c", .. path.Split('\\').Skip(1)]);

    /// <summary>Writes a file of the layout, last written at <paramref name="modifiedAt"/>.</summary>
    public string Write(string path, string content, DateTimeOffset modifiedAt)
    {
        var real = Real(path);
        Directory.CreateDirectory(Path.GetDirectoryName(real)!);
        File.WriteAllText(real, content);
        File.SetLastWriteTimeUtc(real, modifiedAt.UtcDateTime);
        return real;
    }

    public void Dispose() => _root.Dispose();

    /// <summary>The calls that a <c>status</c> and a <c>watch</c> make; any other one meets a path that does not exist.</summary>
    private sealed class Mapped(IFileSystem inner, Func<string, string> real) : DelegatingFileSystem(inner)
    {
        public override FileReadResult ReadFile(string path) => base.ReadFile(real(path));

        public override FileReadResult ReadRegularFile(string path, int maxBytes) => base.ReadRegularFile(real(path), maxBytes);

        public override FileReadResult ReadStateFile(string path, int maxBytes) => base.ReadStateFile(real(path), maxBytes);

        public override FileReadResult ReadUserFile(string path, int maxBytes, uint owner, string beneath) => base.ReadUserFile(real(path), maxBytes, owner, real(beneath));

        public override bool FileExists(string path) => base.FileExists(real(path));

        public override bool DirectoryExists(string path) => base.DirectoryExists(real(path));

        public override IReadOnlyList<string> ListFiles(string path) => [.. base.ListFiles(real(path)).Select(file => $"{path}\\{Path.GetFileName(file)}")];

        public override IReadOnlyList<FileEntry> ListEntries(string path) => base.ListEntries(real(path));

        public override ExclusiveLock TryLockExclusive(string lockPath) => base.TryLockExclusive(real(lockPath));

        public override void CreateDirectory(string path) => base.CreateDirectory(real(path));

        public override VolumeReadResult MeasureVolume(string path) => new VolumeReadResult.Measured(1000L << 30, 400L << 30, 400L << 30);

        public override DeletionVerdict WriteFileAtomically(string path, ReadOnlySpan<byte> content, DeletionScope scope) => base.WriteFileAtomically(real(path), content, Scope(scope));

        public override DeletionVerdict WritePrivateFileAtomically(string path, ReadOnlySpan<byte> content, DeletionScope scope) => base.WritePrivateFileAtomically(real(path), content, Scope(scope));

        public override DeletionVerdict RewriteLines(string path, Func<IReadOnlyList<string>, IReadOnlyList<string>> keep, DeletionScope scope, TimeSpan lockTimeout) =>
            base.RewriteLines(real(path), keep, Scope(scope), lockTimeout);

        public override IReadOnlyList<string> ListDirectories(string path) => [.. base.ListDirectories(real(path)).Select(folder => $"{path}\\{Path.GetFileName(folder)}")];

        public override DeletionVerdict DeleteFile(string path, DeletionScope scope) => base.DeleteFile(real(path), Scope(scope));

        private DeletionScope Scope(DeletionScope scope) => scope with { Root = real(scope.Root) };
    }
}
