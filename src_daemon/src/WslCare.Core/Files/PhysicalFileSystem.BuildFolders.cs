using System.Runtime.Versioning;

using WslCare.Core.Files.Deletion;

namespace WslCare.Core.Files;

/// <summary>The cleanup of old build output on Linux, by descriptors (<see cref="IBuildFolderFiles"/>).</summary>
public sealed partial class PhysicalFileSystem : IBuildFolderFiles
{
    private const string LinuxOnly = "the cleanup of build output works on Linux only";
    private const int CompareBuffer = 64 * 1024;
    private static readonly byte[] ElfMark = [0x7F, (byte)'E', (byte)'L', (byte)'F'];

    public BuildInventory Inventory(string folder, int maxEntries, CancellationToken cancellationToken) =>
        OperatingSystem.IsLinux() ? InventoryLinux(folder, maxEntries, cancellationToken) : BuildInventory.Unusable(LinuxOnly);

    public BuildFolderRemoval RemoveInventory(string folder, BuildInventory inventory, DeletionScope scope, CancellationToken cancellationToken) =>
        !OperatingSystem.IsLinux() ? new BuildFolderRemoval(0, 0, LinuxOnly)
        : inventory.Problem.Length > 0 ? new BuildFolderRemoval(0, 0, inventory.Problem)
        : Judge(FileOperation.Delete, folder, string.Empty, scope) switch
        {
            { Verdict: DeletionVerdict.Refused refused } => new BuildFolderRemoval(0, 0, refused.Reason),
            var judged when !_rules.PathEquals(judged.RealPath, folder) => new BuildFolderRemoval(0, 0, $"{folder} is not its own real path"),
            _ => new FolderRemoval(inventory, cancellationToken).Of(folder),
        };

    public bool SameBytes(string first, string second, CancellationToken cancellationToken)
    {
        try
        {
            using var a = OpenForReading(first);
            using var b = OpenForReading(second);
            return a.Length == b.Length && SameContent(a, b, cancellationToken);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public bool IsElf(string path)
    {
        try
        {
            using var stream = OpenForReading(path);
            Span<byte> head = stackalloc byte[4];
            return stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length && head.SequenceEqual(ElfMark);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool SameContent(Stream a, Stream b, CancellationToken cancellationToken)
    {
        var (left, right) = (new byte[CompareBuffer], new byte[CompareBuffer]);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = a.ReadAtLeast(left, left.Length, throwOnEndOfStream: false);
            if (read != b.ReadAtLeast(right, right.Length, throwOnEndOfStream: false) || !left.AsSpan(0, read).SequenceEqual(right.AsSpan(0, read)))
            {
                return false;
            }

            if (read < left.Length)
            {
                return true;
            }
        }
    }

    [SupportedOSPlatform("linux")]
    private static BuildInventory InventoryLinux(string folder, int maxEntries, CancellationToken cancellationToken)
    {
        var parts = folder.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var chain = BeneathWrites.OpenChain("/", parts[..^1], readable: true);
        if (chain.Folder.Failed)
        {
            return BuildInventory.Unusable($"could not be opened at {chain.FailedAt} (errno {chain.Folder.Errno})");
        }

        try
        {
            return InventoryIn(chain.Folder.Value, parts[^1], maxEntries, cancellationToken);
        }
        finally
        {
            BeneathWrites.Close(chain.Folder.Value);
        }
    }

    [SupportedOSPlatform("linux")]
    private static BuildInventory InventoryIn(int parent, string name, int maxEntries, CancellationToken cancellationToken)
    {
        var opened = BeneathWrites.OpenFolderAt(parent, name, readable: true);
        if (opened.Failed)
        {
            return BuildInventory.Unusable($"could not be opened (errno {opened.Errno})");
        }

        try
        {
            var (project, top) = (BeneathWrites.Stat(parent, string.Empty), BeneathWrites.Stat(opened.Value, string.Empty));
            var listing = new FolderListing(top, maxEntries, cancellationToken);
            return !project.Known || !top.Known ? BuildInventory.Unusable("could not be inspected")
                : !top.SameMount(project) ? BuildInventory.Unusable("is another file system mounted there")
                : new BuildInventory(top.Identity, listing.Entries, listing.Below(opened.Value, string.Empty));
        }
        finally
        {
            BeneathWrites.Close(opened.Value);
        }
    }

    /// <summary>The names in an open folder, read through its own descriptor.</summary>
    private static IReadOnlyList<string> NamesIn(int folder) =>
        [.. new DirectoryInfo($"/proc/self/fd/{folder}").EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }).Select(e => e.Name)];

    private sealed class FolderListing(BeneathWrites.LinuxStatus top, int maxEntries, CancellationToken cancellationToken)
    {
        public List<BuildEntry> Entries { get; } = [];

        /// <summary>Adds everything below <paramref name="folder"/>; the reason it cannot, or empty.</summary>
        [SupportedOSPlatform("linux")]
        public string Below(int folder, string prefix)
        {
            try
            {
                return NamesIn(folder).Select(name => Entry(folder, name, prefix + name)).FirstOrDefault(problem => problem.Length > 0, string.Empty);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return $"{(prefix.Length == 0 ? "the folder" : prefix)} could not be listed";
            }
        }

        [SupportedOSPlatform("linux")]
        private string Entry(int folder, string name, string path)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = BeneathWrites.Stat(folder, name);
            if (Shape(status, path) is { Length: > 0 } problem)
            {
                return problem;
            }

            Entries.Add(new BuildEntry(path, IsFolder(status), status.Size, status.LastWriteUtc, Newest(status), status.Identity));
            return IsFolder(status) ? Inside(folder, name, path) : string.Empty;
        }

        private string Shape(BeneathWrites.LinuxStatus status, string path) =>
            Entries.Count >= maxEntries ? "holds more entries than the limit"
            : !status.Known ? $"{path} could not be inspected"
            : !status.IsRegular && !IsFolder(status) ? $"{path} is a link or another special file"
            : !status.SameMount(top) ? $"{path} is on another file system"
            : string.Empty;

        [SupportedOSPlatform("linux")]
        private string Inside(int folder, string name, string path)
        {
            var child = BeneathWrites.OpenFolderAt(folder, name, readable: true);
            if (child.Failed)
            {
                return $"{path} could not be opened (errno {child.Errno})";
            }

            try
            {
                return Below(child.Value, path + "/");
            }
            finally
            {
                BeneathWrites.Close(child.Value);
            }
        }
    }

    private static bool IsFolder(BeneathWrites.LinuxStatus status) => status.Known && status.Type == BeneathWrites.LinuxStatus.Folder;

    private static DateTimeOffset Newest(BeneathWrites.LinuxStatus status)
    {
        var born = DateTimeOffset.UnixEpoch.AddTicks(status.BornNanoseconds / 100);
        return born > status.LastWriteUtc ? born : status.LastWriteUtc;
    }

    /// <summary>The removal of one inventory: depth first, each entry compared with the inventory right before it goes.</summary>
    private sealed class FolderRemoval(BuildInventory inventory, CancellationToken cancellationToken)
    {
        private readonly ILookup<string, BuildEntry> _byParent = inventory.Entries.ToLookup(e => e.Path.LastIndexOf('/') is var cut and >= 0 ? e.Path[..cut] : string.Empty, StringComparer.Ordinal);
        private long _bytes;
        private int _files;

        [SupportedOSPlatform("linux")]
        public BuildFolderRemoval Of(string folder)
        {
            var parts = folder.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var chain = BeneathWrites.OpenChain("/", parts[..^1], readable: true);
            if (chain.Folder.Failed)
            {
                return new BuildFolderRemoval(0, 0, $"could not be opened at {chain.FailedAt} (errno {chain.Folder.Errno})");
            }

            try
            {
                var stopped = Folder(chain.Folder.Value, parts[^1], string.Empty, inventory.Folder);
                return new BuildFolderRemoval(_bytes, _files, stopped);
            }
            finally
            {
                BeneathWrites.Close(chain.Folder.Value);
            }
        }

        /// <summary>Empties and removes the folder <paramref name="name"/> in <paramref name="parent"/>; the reason it stopped, or empty.</summary>
        [SupportedOSPlatform("linux")]
        private string Folder(int parent, string name, string path, FileIdentity expected)
        {
            var opened = BeneathWrites.OpenFolderAt(parent, name, readable: true);
            if (opened.Failed)
            {
                return $"{Shown(path)} could not be opened (errno {opened.Errno})";
            }

            try
            {
                var stopped = BeneathWrites.Stat(opened.Value, string.Empty).Identity != expected
                    ? $"{Shown(path)} was replaced since it was judged"
                    : _byParent[path].Select(entry => Entry(opened.Value, entry)).FirstOrDefault(s => s.Length > 0, string.Empty);
                return stopped.Length > 0 ? stopped : Gone(BeneathWrites.UnlinkAt(parent, name, directory: true), path);
            }
            finally
            {
                BeneathWrites.Close(opened.Value);
            }
        }

        [SupportedOSPlatform("linux")]
        private string Entry(int folder, BuildEntry entry)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return BuildFolderRemoval.TimeIsUp;
            }

            var name = entry.Path[(entry.Path.LastIndexOf('/') + 1)..];
            return entry.IsFolder ? Folder(folder, name, entry.Path, entry.Identity) : File(folder, name, entry);
        }

        [SupportedOSPlatform("linux")]
        private string File(int folder, string name, BuildEntry entry)
        {
            var now = BeneathWrites.Stat(folder, name);
            if (!now.IsRegular || now.Identity != entry.Identity || now.Size != entry.Length || now.LastWriteUtc != entry.LastWriteUtc)
            {
                return $"{entry.Path} changed since it was judged";
            }

            var failed = Gone(BeneathWrites.UnlinkAt(folder, name, directory: false), entry.Path);
            if (failed.Length == 0)
            {
                _bytes += entry.Length;
                _files++;
            }

            return failed;
        }

        private static string Gone(BeneathWrites.Native answer, string path) => !answer.Failed ? string.Empty
            : answer.Errno == BeneathWrites.NotEmpty ? $"{Shown(path)} holds something that appeared since it was judged"
            : $"{Shown(path)} could not be removed (errno {answer.Errno})";

        private static string Shown(string path) => path.Length == 0 ? "the folder" : path;
    }
}
