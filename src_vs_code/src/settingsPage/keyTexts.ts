/** The words of the Settings page: the settings of its named parts, in their order. Every other setting is shown by its key. */

export interface KeyText {
  readonly key: string;
  readonly label: string;
  /** What the cleanup does, in one sentence; or the unit of a number. */
  readonly note: string;
}

function texts(rows: readonly (readonly [string, string, string])[]): readonly KeyText[] {
  return rows.map(([key, label, note]) => ({ key, label, note }));
}

export const CLEANING: readonly KeyText[] = texts([
  ['auto.A4', 'Docker volumes without a container', 'Removes volumes without a name that no container uses.'],
  ['auto.A5', 'Stopped containers', 'Removes containers that do not run, with their volumes without a name.'],
  ['auto.A5Testcontainers', 'Test containers', 'Removes stopped containers that tests left behind.'],
  ['auto.A6', 'Dangling images', 'Removes image layers without a name.'],
  ['auto.A6Unused', 'Unused images', 'Removes images that no container uses.'],
  ['auto.A7', 'Docker build cache', 'Makes the build cache smaller.'],
  ['auto.A8', 'npm cache', 'Empties the download cache of npm.'],
  ['auto.A17', 'pnpm, uv and pip caches', 'Removes what these tools can download again.'],
  ['auto.A12', 'Unused browsers and the NuGet cache', 'Removes Playwright browsers that no project uses, and the download cache of NuGet.'],
  ['auto.A9', 'apt and snap leftovers', 'Removes downloaded packages and snap versions that are switched off.'],
  ['auto.A10', 'System journal', 'Removes old files of the system journal.'],
  ['auto.A14', 'Old editor servers', 'Removes old servers of VS Code, Cursor and Windsurf, and old extensions.'],
  ['auto.A13', 'AI session archive', 'Moves old AI sessions to the archive folder.'],
  ['auto.A24', 'Old build folders', 'Removes old bin and obj folders of .NET projects under ~/git that a build writes again.'],
  // These two stand here, because the button below them uses the first one.
  ['buildOutput.olderThanDays', 'Old build folders: older than', 'days'],
  ['buildOutput.minGb', 'Old build folders, for the timer: together above', 'GB'],
  ['auto.A23', 'Old Windows temp files', 'Removes old files with known names from the Windows temp folder.'],
  ['auto.A11', 'Orphaned dev processes', 'Ends build and test programs that nobody uses any more.'],
  ['auto.A3', '.NET build servers', 'Stops build servers that do nothing.'],
  ['auto.A19', 'Idle MCP servers', 'Ends MCP servers that do nothing.'],
  ['auto.A21', 'Relays without a client', 'Ends relays whose Windows program is gone.'],
  ['auto.A15', 'Disk trim', 'Marks the free blocks of the disk, so that Windows can make its file smaller later.'],
  ['auto.A16', 'Clock correction', 'Sets the clock of WSL when it is wrong.'],
  ['auto.A1', 'Page cache', 'Drops cached files when there is little free memory.'],
  ['auto.A2', 'Memory compaction', 'Joins free memory when no large block is left.'],
]);

export const LIMITS: readonly KeyText[] = texts([
  ['volumes.anonymousOlderThanDays', 'Volumes: older than', 'days'],
  ['volumes.anonymousMaxGb', 'Volumes: together above', 'GB'],
  ['volumes.anonymousMaxCount', 'Volumes: more than', 'volumes'],
  ['containers.stoppedOlderThanDays', 'Stopped containers: older than', 'days'],
  ['containers.testcontainersOlderThanHours', 'Test containers: older than', 'hours'],
  ['images.unusedOlderThanDays', 'Unused images: older than', 'days'],
  ['images.unusedMaxGb', 'Unused images: together above', 'GB'],
  ['buildCache.maxGb', 'Build cache: above', 'GB'],
  ['npm.maxCacheGb', 'npm cache: above', 'GB'],
  ['toolCaches.triggerGb', 'pnpm, uv and pip caches: above', 'GB'],
  ['aptCache.triggerMb', 'apt packages: above', 'MB'],
  ['journal.keepDays', 'Journal: keep the last', 'days'],
  ['journal.maxGb', 'Journal: above', 'GB'],
  ['editorServers.keepNewest', 'Editor servers: keep the newest', 'versions'],
  ['archive.olderThanDays', 'AI sessions: older than', 'days'],
  ['processes.idleOlderThanHours', 'Dev processes: started more than', 'hours ago'],
  ['buildServers.idleHours', '.NET build servers: started more than', 'hours ago'],
  ['buildServers.idleMinutes', '.NET build servers: idle for', 'minutes'],
  ['mcpWatchdog.idleMinutes', 'MCP servers: idle for', 'minutes'],
  ['thresholds.memAvailableActPercent', 'Page cache: free memory below', '%'],
  ['thresholds.pageCacheActGib', 'Page cache: larger than', 'GiB'],
  ['idle.minutes', 'Heavy cleanups: the computer is idle for', 'minutes'],
]);

export const WARNINGS: readonly KeyText[] = texts([
  ['thresholds.memAvailableWarnPercent', 'Free memory below', '%'],
  ['thresholds.swapWarnGb', 'Swap in use above', 'GB'],
  ['thresholds.swapFreeWarnGb', 'Free swap below', 'GB'],
  ['thresholds.cpuPressureWarnPercent', 'Programs wait for the CPU above', '%'],
  ['thresholds.ioPressureWarnPercent', 'Programs wait for the disk above', '%'],
  ['thresholds.pageCacheWarnGib', 'Page cache above', 'GiB'],
  ['thresholds.rootUsedWarnPercent', 'Disk used above', '%'],
  ['thresholds.buildOutputWarnGb', 'Build folders together above', 'GB'],
  ['thresholds.toolVersionsWarn', 'Versions of one tool in one folder: more than', 'versions'],
  ['thresholds.selfCpuSecondsWarn', 'CPU time of wsl-care in 24 hours above', 'seconds'],
  ['thresholds.selfMemoryPercentWarn', 'Memory of a wsl-care service above', '% of its limit'],
  ['thresholds.selfStateMbWarn', 'Records and logs of wsl-care above', 'MB'],
  ['thresholds.selfCallsPerHourWarn', 'Starts of wsl-care in one hour: more than', 'starts'],
  ['disk.hostFreeWarnGib', 'Free space on the Windows system disk below', 'GiB'],
  ['disk.vhdxGapWarnGib', 'Empty space in the virtual disk above', 'GiB'],
  ['disk.wslcWarnGib', 'Disk of the WSL containers above', 'GiB'],
  ['disk.eventsWarnDays', 'Disk errors of the last', 'days'],
  ['disk.eventsWarnCount', 'Repeated disk errors: from', 'errors'],
  ['thresholds.hostCommitWarnPercent', 'Windows memory in use above', '%'],
  ['aiAgents.warnGb', 'Memory of the AI agents above', 'GB'],
  ['aiAgents.sessionWarnMb', 'Memory of one AI session above', 'MB'],
]);

export const UPDATES: readonly KeyText[] = texts([
  ['update.auto', 'Automatic updates', 'The wsl-care daemon installs its own new versions.'],
  ['update.minAgeHours', 'Hours from a release to its installation', ''],
  ['update.check', 'Look for new versions', 'Without it no new version is found or installed.'],
]);

const LABELS: ReadonlyMap<string, string> = new Map([...UPDATES, ...CLEANING, ...LIMITS, ...WARNINGS].map(({ key, label }) => [key, label]));

export function labelOf(key: string): string {
  return LABELS.get(key) ?? key;
}
