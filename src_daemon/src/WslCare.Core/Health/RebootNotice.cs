using System.Text;

using WslCare.Core.Collectors;
using WslCare.Core.Collectors.Procfs;
using WslCare.Core.Files;
using WslCare.Core.Hosting;

namespace WslCare.Core.Health;

/// <summary>Whether the system asks for a restart, and which packages asked (<c>/run/reboot-required</c> and its <c>.pkgs</c>).</summary>
/// <param name="Packages">Each package once; empty when the system did not name them.</param>
public sealed record RebootNotice(bool Required, IReadOnlyList<string> Packages)
{
    private const int MaxBytes = 64 * 1024;

    private const string NoticeFile = "/run/reboot-required";

    /// <summary>The file's EXISTENCE is the notice: an empty one counts. No file is an answer only on the Debian family, the one that
    /// writes it.</summary>
    public static Reading<RebootNotice> Read(IFileSystem files, LinuxHostPaths paths) => files.ReadRegularFile(paths.DistroPath(NoticeFile), MaxBytes) switch
    {
        FileReadResult.Content => Reading.Of(new RebootNotice(true, Names(files.ReadRegularFile(paths.DistroPath(NoticeFile + ".pkgs"), MaxBytes)))),
        FileReadResult.Unreadable unreadable => Reading.Missing<RebootNotice>($"{NoticeFile} could not be read: {unreadable.Reason}"),
        _ => files.FileExists(paths.DistroPath("/etc/debian_version"))
            ? Reading.Of(new RebootNotice(false, []))
            : Reading.Missing<RebootNotice>($"this system does not say: only Debian and Ubuntu write {NoticeFile}"),
    };

    private static IReadOnlyList<string> Names(FileReadResult packages) => packages is FileReadResult.Content content
        ? [.. ProcText.Lines(Encoding.UTF8.GetString(content.Bytes)).Select(l => l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.Ordinal)]
        : [];
}
