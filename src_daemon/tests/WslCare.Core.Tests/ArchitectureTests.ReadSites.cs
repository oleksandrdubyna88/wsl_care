using System.Text.RegularExpressions;

using FluentAssertions;

namespace WslCare.Core.Tests;

/// <summary>
/// Plan §15q R1.1 — the sweep left behind as a control. Root reading a file another party controls with the plain reader was a
/// CLASS (the user configuration layer and six more sites), so every read the product makes is classified here by WHOSE file
/// its path names, and a class whose files someone else controls must use its hardened reader. A new read site that is not in
/// this table fails, naming it; so does one whose class demands a reader it does not use.
/// </summary>
/// <remarks>The table is the enumeration, not a list kept in step by hand with a rule somewhere else: adding a read means
/// deciding its class HERE, in the same change. The companion test proves the scan still finds reads at all.</remarks>
public sealed partial class ArchitectureTests
{
    [GeneratedRegex(@"\.\s*(?<call>ReadFile|ReadRegularFile|ReadStateFile|ReadUserFile|ReadNoFollowFile|MeasureTree|WalkTree|ListFiles|ListDirectories|ListEntries)\s*\(|\bFile\s*\.\s*(?<call>ReadAll\w*|OpenRead|Open)\s*\(|\b(?<call>new\s+FileStream)\s*\(|\b(?<call>ProcText\s*\.\s*(?:Read|Bytes)|RegularFiles\s*\.\s*(?:Read|ReadHead|ReadOwned|ReadNoFollow)|BeneathFiles\s*\.\s*Read)\s*\(|(?<![\w.])(?<call>ReadText)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex ReadCall();

    /// <summary>Whose file a read names.</summary>
    internal enum ReadClass
    {
        /// <summary>The kernel's files (procfs, sysfs, cgroupfs, mountinfo, binfmt_misc) and root-owned files under <c>/etc</c> and <c>/opt/wsl-care</c>.</summary>
        System,

        /// <summary>The daemon's own state and logs, written by root (<c>/var/lib/wsl-care</c>, <c>/var/log/wsl-care</c>).</summary>
        RootState,

        /// <summary>A state file another process will trust: owner-checked as root's (<c>ReadStateFile</c>).</summary>
        TrustedState,

        /// <summary>A configuration layer: the machine one as root's, the user one as its owner's.</summary>
        ConfigLayer,

        /// <summary>The target user's own file read for them (root working for that user): owner-checked, no link, no wait.</summary>
        TargetHome,

        /// <summary>A Windows-profile file through drvfs: no link, no wait, capped, no owner check (review M2).</summary>
        WindowsProfile,

        /// <summary>A file a person named on the command line, or the user's own layer rewritten by the user: regular, capped.</summary>
        Named,

        /// <summary>A file an UNPRIVILEGED run reads of its own account (an npm package's <c>package.json</c> for an agent's version,
        /// E7.S1) — the caller asks only when not root.</summary>
        OwnUnprivileged,

        /// <summary>Names and sizes under the target home — a walk that never follows a link, or a listing of names. Residual,
        /// stated: a listing of a folder that is itself a link lists through it (names only, nothing read).</summary>
        TargetHomeMetadata,

        /// <summary>Names in the folder that a person shares between their own PCs (#285). A part of another PC is copied here, and only
        /// the copy is opened, checked and read; what this PC wrote there is read back for its hash.</summary>
        SharedFolder,
    }

    /// <summary>The calls each class may use — the hardened readers for every class someone else controls.</summary>
    private static readonly Dictionary<ReadClass, string[]> AllowedCalls = new()
    {
        [ReadClass.System] = ["ReadFile", "ReadRegularFile", "ReadAllText", "ListDirectories", "ListFiles", "ListEntries", "ProcText.Read", "ProcText.Bytes", "ReadText", "RegularFiles.ReadHead"],
        [ReadClass.RootState] = ["ReadFile", "ListDirectories", "ListFiles", "new FileStream"],
        [ReadClass.TrustedState] = ["ReadStateFile"],
        [ReadClass.ConfigLayer] = ["ReadStateFile", "ReadUserFile"],
        [ReadClass.TargetHome] = ["ReadUserFile"],
        [ReadClass.WindowsProfile] = ["ReadNoFollowFile"],
        [ReadClass.Named] = ["ReadRegularFile"],
        [ReadClass.TargetHomeMetadata] = ["MeasureTree", "WalkTree", "ListDirectories", "ListFiles", "ListEntries"],
        [ReadClass.SharedFolder] = ["ListFiles", "ListDirectories"],
        [ReadClass.OwnUnprivileged] = ["ReadRegularFile", "ReadUserFile"],
    };

    /// <summary>Every read site of the product: file (relative to the source root) → call → (how many, whose file).</summary>
    internal static readonly Dictionary<string, Dictionary<string, (int Count, ReadClass Class)>> ReadSites = new()
    {
        ["WslCare.Cli/Commands/ActCommand.cs"] = new() { ["ReadRegularFile"] = (1, ReadClass.Named) },
        ["WslCare.Cli/Commands/RunStops.cs"] = new() { ["ReadFile"] = (1, ReadClass.System) },
        ["WslCare.Cli/Logging/DailyRunFileSink.cs"] = new() { ["new FileStream"] = (1, ReadClass.RootState) },
        ["WslCare.Cli/Logging/LogRetention.cs"] = new() { ["ListDirectories"] = (1, ReadClass.RootState) },
        ["WslCare.Core/Actions/Clock/ClockFix.cs"] = new() { ["ReadFile"] = (1, ReadClass.RootState) },
        ["WslCare.Core/Actions/Engine/DryRunWindow.cs"] = new() { ["ReadFile"] = (1, ReadClass.RootState) },
        ["WslCare.Core/Actions/WindowsTemp/TempDeletion.cs"] = new() { ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Actions/WindowsTemp/TempScanner.cs"] = new() { ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Actions/WindowsTemp/TempPlanning.cs"] = new() { ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Actions/WindowsTemp/TempCursor.cs"] = new() { ["ReadFile"] = (1, ReadClass.RootState) },
        ["WslCare.Core/Actions/Engine/ProcessTable.cs"] = new() { ["ReadAllText"] = (1, ReadClass.System), ["ReadText"] = (3, ReadClass.System) },
        ["WslCare.Core/Actions/Engine/RunRequests.cs"] = new() { ["ListFiles"] = (3, ReadClass.RootState), ["ReadStateFile"] = (1, ReadClass.TrustedState) },
        ["WslCare.Core/Actions/Engine/RunningState.cs"] = new() { ["ReadFile"] = (1, ReadClass.RootState) },
        ["WslCare.Core/Actions/Engine/StopMarkers.cs"] = new() { ["ListFiles"] = (1, ReadClass.RootState), ["ReadStateFile"] = (1, ReadClass.TrustedState) },
        ["WslCare.Core/Actions/JournalVacuum.cs"] = new() { ["ListDirectories"] = (1, ReadClass.System), ["ListFiles"] = (1, ReadClass.System) },
        ["WslCare.Core/Actions/TargetUserCommands.cs"] = new() { ["ListDirectories"] = (1, ReadClass.TargetHomeMetadata), ["ReadUserFile"] = (1, ReadClass.TargetHome) },
        ["WslCare.Core/Actions/TargetUser.cs"] = new() { ["ReadFile"] = (3, ReadClass.System) },
        ["WslCare.Core/Actions/UserCaches/BrowserAndHttpCaches.cs"] = new()
        {
            ["ListDirectories"] = (1, ReadClass.TargetHomeMetadata),
            ["ListFiles"] = (1, ReadClass.TargetHomeMetadata),
            ["ReadUserFile"] = (2, ReadClass.TargetHome),
        },
        ["WslCare.Core/Actions/UserCaches/CacheFolders.cs"] = new() { ["MeasureTree"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Actions/UserCaches/EditorServerCleanup.cs"] = new() { ["ListDirectories"] = (2, ReadClass.TargetHomeMetadata), ["ReadUserFile"] = (1, ReadClass.TargetHome) },
        ["WslCare.Core/Collectors/ContainerCgroups.cs"] = new() { ["ListDirectories"] = (2, ReadClass.System), ["ProcText.Read"] = (3, ReadClass.System) },
        // A24 (#241): the account's own unprivileged process (the verbs refuse uid 0), over its own files and the kernel's.
        ["WslCare.Core/BuildOutput/BuildOutputScan.cs"] = new() { ["ListEntries"] = (2, ReadClass.TargetHomeMetadata), ["ReadRegularFile"] = (1, ReadClass.OwnUnprivileged) },
        ["WslCare.Core/BuildOutput/FolderUse.cs"] = new() { ["ListDirectories"] = (1, ReadClass.System), ["ListEntries"] = (1, ReadClass.System), ["ProcText.Read"] = (3, ReadClass.System) },
        ["WslCare.Core/BuildOutput/SpareCopies.cs"] = new() { ["WalkTree"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/BuildOutput/StartReferences.cs"] = new() { ["ListEntries"] = (3, ReadClass.TargetHomeMetadata), ["ReadRegularFile"] = (1, ReadClass.OwnUnprivileged) },
        ["WslCare.Core/Mcp/McpServerCollector.cs"] = new() { ["ProcText.Bytes"] = (1, ReadClass.System) },
        ["WslCare.Core/Mcp/McpRunLogs.cs"] = new() { ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        // Plan E14 S1: the MCP CPU ledger — root's, read as root's state; an unprivileged status's own, owner-checked with no link
        // (review finding 2: ReadStateFile trusts root's files only).
        // The orphan sweep (coai plan round finding 3) lists the ledger's own folder — names only, nothing opened, in either
        // place (root's state folder or this account's), so the stricter metadata class holds for both.
        // E14 S7b.1: the second ReadUserFile is the Windows binary's own ledger (%LOCALAPPDATA%\wsl-care) — also this account's own file.
        ["WslCare.Core/Mcp/McpCpuLedger.cs"] = new() { ["ReadStateFile"] = (1, ReadClass.TrustedState), ["ReadUserFile"] = (2, ReadClass.OwnUnprivileged), ["ListFiles"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Collectors/Procfs/SampleTime.cs"] = new() { ["ProcText.Read"] = (1, ReadClass.System) },
        // E14 S6: /proc/loadavg for `wsl-care busy` — the kernel's file.
        ["WslCare.Core/Collectors/Procfs/LoadAverageFile.cs"] = new() { ["ProcText.Read"] = (1, ReadClass.System) },
        ["WslCare.Core/Collectors/ProcessCollector.cs"] = new() { ["ListDirectories"] = (1, ReadClass.System), ["ProcText.Read"] = (5, ReadClass.System), ["ProcText.Bytes"] = (1, ReadClass.System) },
        ["WslCare.Core/Collectors/Procfs/ProcText.cs"] = new() { ["ReadFile"] = (1, ReadClass.System) },
        // #285: where this account's own database of collected runs is; the store commands run as that account.
        ["WslCare.Core/Store/StoreShare.cs"] = new() { ["ListFiles"] = (2, ReadClass.SharedFolder), ["ListDirectories"] = (1, ReadClass.SharedFolder) },
        ["WslCare.Core/Store/StorePlace.cs"] = new() { ["ReadRegularFile"] = (1, ReadClass.OwnUnprivileged) },
        ["WslCare.Core/Config/ConfigLoader.cs"] = new() { ["ReadStateFile"] = (1, ReadClass.ConfigLayer), ["ReadUserFile"] = (1, ReadClass.ConfigLayer) },
        ["WslCare.Core/Config/UserConfigWriter.cs"] = new() { ["ReadRegularFile"] = (1, ReadClass.Named) },
        ["WslCare.Core/Docker/DockerHygiene.cs"] = new() { ["ReadNoFollowFile"] = (1, ReadClass.WindowsProfile) },
        ["WslCare.Core/Docker/VolumeSeen.cs"] = new() { ["ReadFile"] = (1, ReadClass.RootState) },
        ["WslCare.Core/WslContainers/WslcState.cs"] = new() { ["ReadFile"] = (1, ReadClass.RootState) },
        ["WslCare.Core/Events/ContainerStartsStore.cs"] = new() { ["ListFiles"] = (3, ReadClass.RootState), ["ReadFile"] = (2, ReadClass.RootState) },
        ["WslCare.Core/Folders/FolderSizes.cs"] = new() { ["WalkTree"] = (2, ReadClass.TargetHomeMetadata) },
        // #256: names and sizes in the folders that walk.repositoryFolders names; root takes them only from a layer it trusts.
        ["WslCare.Core/Folders/RepositoryFolders.cs"] = new() { ["WalkTree"] = (2, ReadClass.TargetHomeMetadata) },
        // PLAN_boot_settle.md: the settle step reads /proc/uptime (the kernel's, no account's file).
        ["WslCare.Core/Collect/RunSettle.cs"] = new() { ["ProcText.Read"] = (1, ReadClass.System) },
        ["WslCare.Core/Health/HealthCollector.cs"] = new() { ["ListFiles"] = (1, ReadClass.System), ["ReadNoFollowFile"] = (1, ReadClass.WindowsProfile), ["ProcText.Read"] = (2, ReadClass.System) },
        // #256: /run/reboot-required and its package list — root writes them, only root can.
        ["WslCare.Core/Updates/UpdatePackage.cs"] = new() { ["ReadRegularFile"] = (1, ReadClass.System) },
        ["WslCare.Core/Updates/UpdateInstallation.cs"] = new() { ["ReadRegularFile"] = (1, ReadClass.System), ["ListFiles"] = (1, ReadClass.System) },
        ["WslCare.Core/Updates/UpdateSwitch.cs"] = new() { ["ReadStateFile"] = (1, ReadClass.ConfigLayer) },
        ["WslCare.Core/Updates/UpdateRecords.cs"] = new() { ["ReadStateFile"] = (1, ReadClass.TrustedState) },
        ["WslCare.Core/Health/RebootNotice.cs"] = new() { ["ReadRegularFile"] = (2, ReadClass.System) },
        // #256: how many names stand directly in /tmp, everybody's folder — names only, nothing opened.
        ["WslCare.Core/Health/TempEntries.cs"] = new() { ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        // #256: how many versions an agent CLI or an editor server keeps — names and kinds only, nothing opened.
        ["WslCare.Core/Health/ToolVersions.cs"] = new() { ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        // #230: the cgroups of wsl-care's own units and /proc/self/io; names and sizes in its own state and log folders.
        ["WslCare.Core/Health/SelfCostMeter.cs"] = new() { ["ListDirectories"] = (1, ReadClass.System), ["ProcText.Read"] = (3, ReadClass.System) },
        ["WslCare.Core/Health/SelfFiles.cs"] = new() { ["WalkTree"] = (1, ReadClass.TargetHomeMetadata), ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Hosting/HostKind.cs"] = new() { ["ProcText.Read"] = (1, ReadClass.System) },
        ["WslCare.Core/History/RunExport.cs"] = new() { ["ReadFile"] = (1, ReadClass.RootState) },
        ["WslCare.Core/History/RunRecords.cs"] = new() { ["ReadFile"] = (1, ReadClass.RootState) },
        ["WslCare.Core/Archive/AgentRetentionReader.cs"] = new() { ["ReadRegularFile"] = (1, ReadClass.OwnUnprivileged) },
        // WR-D1 (PLAN_windows_runner.md §3.7): stage.json beside a staged copy, under %LOCALAPPDATA%\wsl-care\bin — the unelevated
        // Windows binary's own file, read capped (records.maxStateFileBytes).
        ["WslCare.Core/Scheduler/StageRecord.cs"] = new() { ["ReadRegularFile"] = (1, ReadClass.OwnUnprivileged) },
        // WR-D2 (§3.2, §3.10): the sweep lists the names of the staging root — the unelevated Windows binary's own folder; a link
        // is named, never followed, and only a digest-named FOLDER is acted on.
        ["WslCare.Core/Scheduler/Staging.Sweep.cs"] = new() { ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        // WR-D2 review M1: the stage reads the staging root's names to see what is at the digest name (a folder, a link — never
        // followed —, a file, another case) before it acts on it.
        ["WslCare.Core/Scheduler/Staging.cs"] = new() { ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Archive/InUse.cs"] = new() { ["ListDirectories"] = (1, ReadClass.System), ["ListEntries"] = (1, ReadClass.System), ["ProcText.Bytes"] = (1, ReadClass.System) },
        ["WslCare.Core/Archive/Selection.cs"] = new() { ["WalkTree"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Archive/GitTrees.cs"] = new() { ["WalkTree"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Archive/ArchiveReconcile.cs"] = new() { ["WalkTree"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Archive/ArchiveScan.cs"] = new() { ["ListDirectories"] = (2, ReadClass.TargetHomeMetadata), ["WalkTree"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Archive/ArchiveState.cs"] = new() { ["ReadRegularFile"] = (4, ReadClass.OwnUnprivileged) },
        ["WslCare.Core/Archive/ArchiveStatus.cs"] = new() { ["ReadFile"] = (1, ReadClass.System) },
        ["WslCare.Core/Archive/QuarantineCount.cs"] = new() { ["WalkTree"] = (1, ReadClass.TargetHomeMetadata), ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Archive/BaseFolderPlacement.cs"] = new() { ["ProcText.Read"] = (1, ReadClass.System) },
        ["WslCare.Core/Processes/WindowsSystemDrive.cs"] = new() { ["ReadAllText"] = (1, ReadClass.System), ["ReadText"] = (3, ReadClass.System) },
        ["WslCare.Core/Records/RunDetailStore.cs"] = new() { ["ListDirectories"] = (1, ReadClass.RootState), ["ListFiles"] = (1, ReadClass.RootState), ["ReadFile"] = (1, ReadClass.RootState) },
        ["WslCare.Core/Records/RunHistory.cs"] = new() { ["ReadFile"] = (1, ReadClass.RootState) },
        ["WslCare.Core/Records/RunRetention.cs"] = new() { ["ListDirectories"] = (2, ReadClass.RootState), ["ListFiles"] = (3, ReadClass.RootState) },
        ["WslCare.Core/Records/SourceIdentity.cs"] = new() { ["ReadFile"] = (1, ReadClass.RootState) },
        ["WslCare.Core/Status/FullRunVerdicts.cs"] = new() { ["ReadFile"] = (1, ReadClass.RootState) },
        // E7.S1: the agents — walks and listings of their folders (names and sizes, nothing opened), and a package.json read
        // only when not root.
        // E19.S3: the worktree report — the unelevated Windows binary's reads of the user's own folders: the pointer files of a worktree and its
        // admin folder (capped, no link on the way), the names of a root's children and of a build folder's siblings, the bounded walks, and its
        // own worktrees.json.
        ["WslCare.Core/Worktrees/FolderKinds.cs"] = new() { ["ReadUserFile"] = (2, ReadClass.OwnUnprivileged) },
        ["WslCare.Core/Worktrees/FolderWalk.cs"] = new() { ["ListEntries"] = (1, ReadClass.TargetHomeMetadata), ["WalkTree"] = (2, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Worktrees/WorktreeScanner.cs"] = new() { ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Worktrees/WorktreeReportStore.cs"] = new() { ["ReadRegularFile"] = (1, ReadClass.OwnUnprivileged), ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Watch/VolumeSample.cs"] = new() { ["ReadRegularFile"] = (1, ReadClass.OwnUnprivileged), ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Agents/AgentDiscovery.cs"] = new() { ["ReadRegularFile"] = (1, ReadClass.OwnUnprivileged), ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Agents/AgentWalk.cs"] = new() { ["WalkTree"] = (2, ReadClass.TargetHomeMetadata) },
        ["WslCare.Core/Agents/SessionGlob.cs"] = new() { ["ListEntries"] = (1, ReadClass.TargetHomeMetadata) },

        // Review S2: the reads through a wrapper — procfs, /etc, binfmt_misc, the drive's powershell.exe head — all the kernel's or root's.
        ["WslCare.Core/Actions/Disk/FilesystemTrim.cs"] = new() { ["ProcText.Read"] = (1, ReadClass.System) },
        ["WslCare.Core/Actions/Engine/IdleGate.cs"] = new() { ["ProcText.Read"] = (2, ReadClass.System) },
        ["WslCare.Core/Actions/Memory/MemoryNow.cs"] = new() { ["ProcText.Bytes"] = (1, ReadClass.System) },
        ["WslCare.Core/Collectors/Procfs/PidSamples.cs"] = new() { ["ProcText.Read"] = (2, ReadClass.System) },
        ["WslCare.Core/Collectors/Procfs/StdioHolders.cs"] = new() { ["ListEntries"] = (2, ReadClass.System) },
        ["WslCare.Core/Collectors/Procfs/InteropRelays.cs"] = new() { ["ProcText.Bytes"] = (1, ReadClass.System), ["ProcText.Read"] = (2, ReadClass.System) },
        ["WslCare.Core/Actions/Suspects/AgentOrphans.cs"] = new() { ["ProcText.Read"] = (1, ReadClass.System) },
        ["WslCare.Core/Actions/Suspects/AgentCpuHistory.cs"] = new() { ["ReadStateFile"] = (1, ReadClass.TrustedState) },
        // Plan E14 S2b: the watch's tries — root's state, read back as such.
        ["WslCare.Core/Watch/MemoryWatch.cs"] = new() { ["ReadStateFile"] = (1, ReadClass.TrustedState) },
        ["WslCare.Core/Watch/WatchRun.cs"] = new() { ["ReadStateFile"] = (1, ReadClass.TrustedState) },
        ["WslCare.Core/Archive/ArchiveChildren.cs"] = new() { ["ReadStateFile"] = (1, ReadClass.TrustedState) },
        ["WslCare.Core/Archive/RunuserPam.cs"] = new() { ["ReadStateFile"] = (1, ReadClass.TrustedState) },
        // E15.S2: {state}/distro-name.json — root's record of this distro's Lxss name, which the full run believes.
        ["WslCare.Core/Health/DistroIdentity.cs"] = new() { ["ReadStateFile"] = (1, ReadClass.TrustedState) },
        ["WslCare.Core/Collectors/LinuxProbe.cs"] = new() { ["ProcText.Bytes"] = (1, ReadClass.System) },
        ["WslCare.Core/Collectors/MemoryCollector.cs"] = new() { ["ProcText.Read"] = (2, ReadClass.System) },
        // E14 S6: /proc/pressure/{memory,io,cpu} — moved out of the memory collector so `wsl-care busy` reads it alone.
        ["WslCare.Core/Collectors/Procfs/Pressure.cs"] = new() { ["ProcText.Read"] = (1, ReadClass.System) },
        ["WslCare.Core/Config/UserLayerTrusts.cs"] = new() { ["ProcText.Read"] = (1, ReadClass.System) },
        ["WslCare.Core/Doctor/DoctorRun.cs"] = new() { ["ProcText.Read"] = (1, ReadClass.System), ["ReadFile"] = (1, ReadClass.System) },
        ["WslCare.Core/Health/WindowsProfiles.cs"] = new() { ["ProcText.Read"] = (1, ReadClass.System) },
        ["WslCare.Core/Processes/ProcessSignals.cs"] = new() { ["ProcText.Read"] = (1, ReadClass.System) },
        ["WslCare.Core/Processes/SystemDriveFiles.cs"] = new() { ["RegularFiles.ReadHead"] = (1, ReadClass.System) },
    };

    /// <summary>The file system's own implementation files — the readers themselves, not their callers.</summary>
    private static readonly string[] ReaderImplementations =
        ["WslCare.Core/Files/PhysicalFileSystem.cs", "WslCare.Core/Files/IFileSystem.cs", "WslCare.Core/Files/RegularFiles.cs", "WslCare.Core/Files/TreeWalk.cs", "WslCare.Core/Files/BeneathFiles.cs", "WslCare.Core/Files/PhysicalFileSystem.Archive.cs", "WslCare.Core/Files/PhysicalFileSystem.Archive.Windows.cs", "WslCare.Core/Files/PhysicalFileSystem.Archive.Records.cs", "WslCare.Core/Files/BeneathWrites.cs"];

    /// <summary>Every read call in <paramref name="source"/>, normalised (<c>File.ReadAllText</c> → <c>ReadAllText</c>).</summary>
    internal static IReadOnlyList<string> ReadCalls(string source) =>
        [.. ReadCall().Matches(source).Select(m => Regex.Replace(Regex.Replace(m.Groups["call"].Value, @"\s*\.\s*", "."), @"\s+", " "))];

    [Fact]
    [Critical]
    public void Every_read_is_classified_by_whose_file_it_names_and_uses_that_class_s_reader()
    {
        var root = Metadata("WslCare.SourceRoot");
        var found = SourceFiles()
            .Select(file => (Relative: Path.GetRelativePath(root, file).Replace('\\', '/'), Calls: ReadCalls(File.ReadAllText(file))))
            .Where(f => f.Calls.Count > 0 && !ReaderImplementations.Contains(f.Relative, StringComparer.Ordinal))
            .ToDictionary(f => f.Relative, f => f.Calls.GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count()), StringComparer.Ordinal);

        var unclassified = found.SelectMany(f => f.Value.Select(c => (f.Key, c.Key, c.Value)))
            .Where(s => !ReadSites.TryGetValue(s.Item1, out var calls) || !calls.TryGetValue(s.Item2, out var site) || site.Count != s.Item3)
            .Select(s => $"{s.Item1}: {s.Item3} × {s.Item2}");
        var stale = ReadSites.SelectMany(f => f.Value.Select(c => (f.Key, c.Key)))
            .Where(s => !found.TryGetValue(s.Item1, out var calls) || !calls.ContainsKey(s.Item2))
            .Select(s => $"{s.Item1}: {s.Item2} (in the table, not in the source)");
        var wrongReader = ReadSites.SelectMany(f => f.Value.Select(c => (f.Key, c.Key, c.Value.Class)))
            .Where(s => !AllowedCalls[s.Class].Contains(s.Item2, StringComparer.Ordinal))
            .Select(s => $"{s.Item1}: {s.Item2} is not a reader of class {s.Class}");

        unclassified.Concat(stale).Concat(wrongReader).Should().BeEmpty(
            "every read is decided here: whose file it names, and a file someone else controls goes through its hardened reader (plan §15q R1.1)");
    }
}
