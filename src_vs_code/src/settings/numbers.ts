import { MARGIN_S, WORST_CASE_S, WSL_LIST_MINIMUM_S } from '../client/worstCases';

/**
 * Every number of the extension's E6 work is a setting (the owner's standing rule, 2026-10-05): the call ceilings, the
 * durable poll's interval, ceiling and grace, the preview's expiry, the journal's budget and the Logs page's index bound —
 * application scope (a workspace's `.vscode/settings.json` cannot steer them), each with its range and default. ONE table:
 * `package.json`'s `contributes.configuration` says the same, and a ceiling's MINIMUM is its
 * call's derived worst case plus the margin (`client/worstCases.ts`) — so no setting can put a ceiling at or below the
 * daemon's own worst case (`ceilings.test.ts`).
 */

interface NumberSetting {
  /** The key under `wslCare.`. */
  readonly key: string;
  readonly default: number;
  readonly minimum: number;
  readonly maximum: number;
  readonly description: string;
}

/** A ceiling's minimum: strictly above the daemon's worst case for its call. */
function above(worstS: number): number {
  return worstS + MARGIN_S;
}

/** `temp.scanMaxSeconds` of the Windows program: how long a look at the temp folder may read. */
const TEMP_SCAN_DEFAULT_S = 120;

const TIMEOUTS = {
  statusSeconds: { key: 'timeouts.statusSeconds', default: 20, minimum: above(WORST_CASE_S.status), maximum: 600, description: 'How long `status --json` may take before `wsl.exe` is stopped and the call reads "timed out", in seconds.' },
  windowsStatusSeconds: { key: 'timeouts.windowsStatusSeconds', default: 20, minimum: above(WORST_CASE_S.windowsStatus), maximum: 600, description: 'How long `status --json` of the bundled Windows daemon may take before it is stopped and the reading reads "timed out", in seconds — it waits one MCP CPU window, can wait for a drive that does not answer, and starts no process.' },
  serverStatusSeconds: { key: 'timeouts.serverStatusSeconds', default: 20, minimum: above(WORST_CASE_S.status), maximum: 120, description: 'How long one read of a server in `wslCare.sshHosts` may take, the connection included, before `ssh.exe` is stopped, in seconds.' },
  versionSeconds: { key: 'timeouts.versionSeconds', default: 20, minimum: above(WORST_CASE_S.version), maximum: 600, description: 'How long `--version` may take (also the privileged check before a cleanup, and the bundled Windows daemon\'s `--version`), in seconds.' },
  doctorSeconds: { key: 'timeouts.doctorSeconds', default: 120, minimum: above(WORST_CASE_S.doctor), maximum: 3600, description: 'How long `doctor --json` may take, in seconds — at least its worst case: four `systemctl show`, `systemctl --version` and `docker version`, each to its ceiling.' },
  previewSeconds: { key: 'timeouts.previewSeconds', default: 350, minimum: above(WORST_CASE_S.preview), maximum: 7200, description: 'How long `preview --all --json` (one Docker snapshot, up to 100 containers) may take, in seconds.' },
  previewPerDockerRowSeconds: { key: 'timeouts.previewPerDockerRowSeconds', default: 350, minimum: above(WORST_CASE_S.preview), maximum: 7200, description: 'A cleanup\'s preview (`act <ids> --preview`) takes ONE Docker snapshot per Docker row (A4–A7): its ceiling is this many seconds per Docker row, plus A9\'s snap listing and a margin.' },
  archivePreviewSeconds: { key: 'timeouts.archivePreviewSeconds', default: 630, minimum: above(WORST_CASE_S.archivePreview), maximum: 7200, description: 'How long `archive preview --json` (what the AI-session archive would move) and `archive list --json` (what it holds, the Archive page) may take, in seconds — above the daemon ceiling `archive.previewTimeoutSeconds` at its maximum (600).' },
  collectSeconds: { key: 'timeouts.collectSeconds', default: 180, minimum: 60, maximum: 1800, description: 'How long one call for the log database may take, in seconds: a page of runs from a machine (at most 3 MB, over SSH for a server), or storing it.' },
  logDatabaseSeconds: { key: 'timeouts.logDatabaseSeconds', default: 1200, minimum: 1020, maximum: 7200, description: 'How long moving, restoring or sharing the log database may take, in seconds. It is above the time after which the daemon itself gives up a copy to the shared folder.' },
  runReadSeconds: { key: 'timeouts.runReadSeconds', default: 20, minimum: above(WORST_CASE_S.runRead), maximum: 600, description: 'How long `runs show`, `runs` and `logs` may take, in seconds — and the archive calls that start no child: `archive status`, `archive check-base` and the archive folder write (`config set archive.baseFolder`, which judges the folder again). Raise it when the archive folder is on a slow network share.' },
  detachSeconds: { key: 'timeouts.detachSeconds', default: 690, minimum: above(WORST_CASE_S.detach), maximum: 7200, description: 'How long a cleanup\'s confirm or *Run full check now* may take to hand the run to its unit, in seconds — at least the daemon\'s worst case: the shown list, one `systemctl show` per queued request (up to 32), the start and one more `systemctl show`. A detach that outruns it is followed as "outcome unknown", never reported as failed.' },
  wslListSeconds: { key: 'timeouts.wslListSeconds', default: 15, minimum: WSL_LIST_MINIMUM_S, maximum: 300, description: 'How long each of the three `wsl.exe --list` questions asked before a daemon call may take, in seconds (measured: about 50 ms each, warm).' },
  stopSeconds: { key: 'timeouts.stopSeconds', default: 150, minimum: above(WORST_CASE_S.stop), maximum: 3600, description: 'How long *Stop* (`act --stop`, one `systemctl stop`) may take, in seconds.' },
  windowsTimeFixSeconds: { key: 'timeouts.windowsTimeFixSeconds', default: 180, minimum: 30, maximum: 3600, description: 'How long *Start Windows Time* may take, in seconds — it waits for YOU at the UAC prompt, then starts the Windows Time service and resyncs (up to three tries).' },
  windowsTimeGuardSeconds: { key: 'timeouts.windowsTimeGuardSeconds', default: 180, minimum: 30, maximum: 3600, description: 'How long installing or removing the Windows Time guard may take, in seconds — it waits for YOU at the UAC prompt, then registers or deletes one scheduled task.' },
  windowsTimeGuardQuerySeconds: { key: 'timeouts.windowsTimeGuardQuerySeconds', default: 30, minimum: 5, maximum: 300, description: 'How long the ONE read-only Task Scheduler read may take, in seconds. It feeds both the panel\'s *Windows Time guard* line and its Windows tasks lines. At the ceiling its PowerShell and everything it started are ended, and the panel says the read timed out.' },
  windowsTasksStageSeconds: { key: 'timeouts.windowsTasksStageSeconds', default: 60, minimum: 10, maximum: 600, description: 'How long the Windows daemon\'s `tasks render` (what the panel asks of the staged copy, to compare it with each registered task) and `tasks stage` may take, in seconds. A stage copies 13.7 MB and reads it back twice; a render reads one small file and the configuration.' },
  windowsTasksSeconds: { key: 'timeouts.windowsTasksSeconds', default: 60, minimum: 10, maximum: 600, description: "How long installing, removing or starting now the Windows tasks may take, in seconds — the ONE PowerShell that runs as you (not elevated, no UAC prompt) registers, deletes or starts a scheduled task. At the ceiling it and everything it started are ended, and the panel keeps the buttons held until the deadline of twice this number." },
  windowsTempPreviewSeconds: { key: 'timeouts.windowsTempPreviewSeconds', default: 180, minimum: above(TEMP_SCAN_DEFAULT_S), maximum: 3700, description: 'How long *Look first* on the page *Cleaning on Windows* may take, in seconds: it only reads what the cleanup of the Windows temp folder could delete. It must be longer than `temp.scanMaxSeconds` of the Windows program (120 by default), so raise both together. At this limit the look and everything it started are ended, and no result is shown.' },
  engineProbeSeconds: { key: 'timeouts.engineProbeSeconds', default: 20, minimum: 5, maximum: 120, description: 'How long the read-only check of which PowerShell runs elevated (PowerShell 7 resolved and signature-checked, else Windows PowerShell 5.1) may take, in seconds — read when the panel opens or refreshes and again right before every elevated Windows Time run (measured: 0.9–1.8 s).' },
  gpuQuerySeconds: { key: 'timeouts.gpuQuerySeconds', default: 20, minimum: 5, maximum: 120, description: 'How long the read-only query of Windows\' display adapters behind the panel\'s GPU alert may take, in seconds (measured: 0.6–1.5 s, once 6.2 s).' },
  gpuEnableSeconds: { key: 'timeouts.gpuEnableSeconds', default: 120, minimum: 30, maximum: 600, description: 'How long *Enable <GPU>* may take, in seconds — it waits for YOU at the UAC prompt, then enables one display adapter.' },
} as const satisfies Readonly<Record<string, NumberSetting>>;

const CLEANUP = {
  followPollSeconds: { key: 'cleanup.followPollSeconds', default: 4, minimum: 2, maximum: 60, description: 'While a cleanup is in flight, how often the focused window asks `status`, in seconds.' },
  unknownDetachFollowSeconds: { key: 'cleanup.unknownDetachFollowSeconds', default: 60, minimum: 10, maximum: 600, description: 'A detach whose outcome is unknown and named no run id: how long the panel looks for its run in `status.running` before it hands the question to the durable poll, in seconds.' },
  followCeilingMinutes: { key: 'cleanup.followCeilingMinutes', default: 30, minimum: 5, maximum: 1440, description: 'How long a cleanup is followed, while the daemon does not say that it still works, before it reads "state unknown" with its run id, in minutes (after one last read of its record).' },
  // The daemon sweeps a request after its own grace, `RequestSweep.Grace` (60 s): the host waits past it before it resolves
  // an unresolved confirm from the history.
  requestGraceSeconds: { key: 'cleanup.requestGraceSeconds', default: 90, minimum: 60 + MARGIN_S, maximum: 900, description: 'How long a confirm whose run id was never seen waits before it is resolved from the run history, in seconds (above the daemon\'s own 60 s request grace).' },
  previewRounds: { key: 'cleanup.previewRounds', default: 3, minimum: 1, maximum: 10, description: 'How many times a preview that expired before the last confirmation is taken again before the cleanup is given up, saying so.' },
  previewExpiryMinutes: { key: 'cleanup.previewExpiryMinutes', default: 5, minimum: 1, maximum: 60, description: 'A preview older than this when you confirm is taken again first, in minutes.' },
  recordReadTries: { key: 'cleanup.recordReadTries', default: 3, minimum: 1, maximum: 10, description: 'How many times the record of a finished cleanup is read (`runs show`, `runs`) before it reads "the record could not be read".' },
  recordReadBackoffSeconds: { key: 'cleanup.recordReadBackoffSeconds', default: 8, minimum: 1, maximum: 300, description: 'How much longer each new try of a failed record read waits than the one before, in seconds (the first try at once).' },
  settleAtOnce: { key: 'cleanup.settleAtOnce', default: 4, minimum: 1, maximum: 32, description: 'How many followed cleanups are settled at the same time in one poll.' },
  tombstoneMinutes: { key: 'cleanup.tombstoneMinutes', default: 10, minimum: 1, maximum: 1440, description: 'How long a cleanup another window removed from the shared journal is remembered as removed, so a stale list in a second window does not write it back, in minutes.' },
  resultsKept: { key: 'cleanup.resultsKept', default: 5, minimum: 1, maximum: 50, description: 'How many past cleanup results *Last cleanup* in the panel lists (newest first; the daemon keeps them all).' },
  journalEntries: { key: 'cleanup.journalEntries', default: 32, minimum: 4, maximum: 256, description: 'How many started cleanups whose result has not appeared yet the extension keeps following; past it a new cleanup is refused, none dropped.' },
} as const satisfies Readonly<Record<string, NumberSetting>>;

/**
 * The Windows Time guard's task (PLAN_windows_time_task.md D6): baked into the task when it is installed — a changed value
 * makes the panel say "install it again to update it".
 */
const GUARD = {
  guardEveryHours: { key: 'windowsTime.guard.everyHours', default: 4, minimum: 1, maximum: 168, description: 'The Windows Time guard runs every this many hours (besides at startup, at logon, when the Windows Time service logs that it is stopping and when its start type is changed). Applies when the guard is installed (again).' },
  guardMinMinutesBetweenStarts: { key: 'windowsTime.guard.minMinutesBetweenStarts', default: 10, minimum: 1, maximum: 1440, description: 'The Windows Time guard starts the service at most once in this many minutes, so it never loops against software that stops it again. Applies when the guard is installed (again).' },
  guardDelaySeconds: { key: 'windowsTime.guard.delaySeconds', default: 60, minimum: 0, maximum: 3600, description: 'How long after startup, a logon, the service\'s stop event or a change of its start type the Windows Time guard waits before it runs, in seconds (0 = at once). Applies when the guard is installed (again).' },
  guardTimeLimitMinutes: { key: 'windowsTime.guard.timeLimitMinutes', default: 5, minimum: 1, maximum: 60, description: 'How long one run of the Windows Time guard may take before Task Scheduler stops it, in minutes. Applies when the guard is installed (again).' },
} as const satisfies Readonly<Record<string, NumberSetting>>;

/** The GPU alert (PLAN_gpu_health.md D1, D2). */
const GPU = {
  gpuCheckMinutes: { key: 'gpu.checkMinutes', default: 15, minimum: 0, maximum: 1440, description: 'How often Windows\' display adapters are read for the GPU alert, in minutes, besides when the panel opens or is refreshed (0 = only then). Each read starts one Windows PowerShell.' },
  gpuEnableSettleSeconds: { key: 'gpu.enableSettleSeconds', default: 3, minimum: 0, maximum: 60, description: 'How long *Enable <GPU>*\'s elevated script waits after `Enable-PnpDevice` before it ends, so the re-read that follows sees the driver started, in seconds.' },
  gpuOllamaLogTailKiB: { key: 'gpu.ollamaLogTailKiB', default: 256, minimum: 16, maximum: 4096, description: 'How much of the end of Ollama\'s server.log is read for the device it last chose, in KiB.' },
} as const satisfies Readonly<Record<string, NumberSetting>>;

/** The Windows tasks' install and remove (WR-E3, PLAN_windows_runner.md §3.6, §3.8). */
const TASKS = {
  windowsTasksBusyRetrySeconds: { key: 'windowsTasks.busyRetrySeconds', default: 3, minimum: 1, maximum: 60, description: "How long a busy answer of the Windows daemon (another run holds its run lock) is waited out before the ONE retry of the stage or removal that asked, in seconds. A second busy answer is told, never looped." },
} as const satisfies Readonly<Record<string, NumberSetting>>;

/** The servers read over SSH. */
const SERVERS = {
  serversRefreshMinutes: { key: 'servers.refreshMinutes', default: 5, minimum: 1, maximum: 1440, description: 'How often the focused window reads each server in `wslCare.sshHosts`, in minutes. A server that failed three times is asked less often: up to an hour apart, or at the set interval if that is longer.' },
} as const satisfies Readonly<Record<string, NumberSetting>>;

const LOGS = {
  collectMinutes: { key: 'logs.collectMinutes', default: 30, minimum: 5, maximum: 1440, description: 'How often the focused window collects the run logs of each machine into the log database, in minutes.' },
  copyHours: { key: 'logs.copyHours', default: 24, minimum: 0, maximum: 168, description: 'How often the focused window copies the log database to the shared folder, in hours (0 = only by the button on the page *Log database*). It does nothing while no folder is chosen there.' },
  maxRunIndex: { key: 'logs.maxRunIndex', default: 9_999, minimum: 100, maximum: 100_000, description: 'The largest run-list index the Logs page may name (a bound on its messages; the host still checks the index against the list it read).' },
} as const satisfies Readonly<Record<string, NumberSetting>>;

/** Every number setting, by the name the code uses. */
export const NUMBER_SETTINGS = { ...TIMEOUTS, ...CLEANUP, ...GUARD, ...GPU, ...TASKS, ...SERVERS, ...LOGS } as const;

type NumberName = keyof typeof NUMBER_SETTINGS;

export type Numbers = { readonly [K in NumberName]: number };

export const NUMBER_NAMES = Object.keys(NUMBER_SETTINGS) as readonly NumberName[];

/** The defaults — what the extension uses when nothing is set, and what every test that sets nothing sees. */
export const DEFAULT_NUMBERS: Numbers = Object.fromEntries(NUMBER_NAMES.map((name) => [name, NUMBER_SETTINGS[name].default])) as Numbers;

/** One setting's value as read: an integer kept inside its range (a hand-edited value outside it is clamped), else the default. */
export function numberOf(setting: NumberSetting, value: unknown): number {
  if (typeof value !== 'number' || !Number.isInteger(value)) {
    return setting.default;
  }

  return Math.min(setting.maximum, Math.max(setting.minimum, value));
}

/** Every number, read through `get` (`getConfiguration('wslCare').get`) — at each use, so a changed setting applies at once. */
export function readNumbers(get: (key: string) => unknown): Numbers {
  return Object.fromEntries(NUMBER_NAMES.map((name) => [name, numberOf(NUMBER_SETTINGS[name], get(NUMBER_SETTINGS[name].key))])) as Numbers;
}
