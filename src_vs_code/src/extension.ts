import * as vscode from 'vscode';

import { buildVersion } from './buildStamp';
import { commandsOf } from './commands';
import { WslCareClient, type RunOptions } from './client/WslCareClient';
import type { ReadOutcome } from './client/outcome';
import type { RunRead } from './client/verbs';
import { WindowsCareClient } from './client/WindowsCareClient';
import { ceilingMs } from './client/ceilings';
import { BUNDLED_DAEMON } from './client/handshake';
import { BundledHost } from './bundled/bundledHost';
import { installUiFor, newInstallRecorder, type InstallRecorder } from './install/installUi';
import * as fs from 'node:fs';
import * as os from 'node:os';
import * as path from 'node:path';
import { performance } from 'node:perf_hooks';

import { ArchiveHost } from './archive/archiveHost';
import { newArchiveRecorder, type ArchiveRecorder } from './archive/archiveRecorder';
import { archiveUiFor } from './archive/archiveUi';
import { ArchivePanel } from './archivePage/archivePanel';
import { CleanupHost } from './cleanup/cleanupHost';
import { newCleanRecorder, type CleanRecorder } from './cleanup/cleanRecorder';
import { helpPage } from './help/helpPanel';
import { gpuPanelActions, gpuParts, gpuRegistrations, type GpuParts } from './gpu/gpuWiring';
import { cleanUiFor } from './cleanup/cleanUi';
import { logDatabaseOf, type LogDatabase } from './logDatabase/logWiring';
import { logDatabasePage } from './logPage/logPageWiring';
import { lastCleanupPeriod } from './logsPage/logsController';
import { RecordedHistory } from './logsPage/recordedHistory';
import { LogsPanel } from './logsPage/logsPanel';
import { MachinesHost, statusOf } from './machinesPage/machinesHost';
import { MachinesPanel } from './machinesPage/machinesPanel';
import type { PanelActions } from './panel/panelPart';
import { SettingsFlow } from './settingsPage/settingsFlow';
import { chosenBuildFolders } from './settingsPage/chosenBuildFolders';
import { SettingsPanel } from './settingsPage/settingsPanel';
import { PanelProvider } from './side/panelProvider';
import { Poller, type Timers } from './poll/poller';
import { chooseRunner, runnerFor, type RunnerChoice } from './process/runnerSelection';
import { CleanupController } from './root/cleanupController';
import { readNumbers, type Numbers } from './settings/numbers';
import { OutcomeStore } from './state/outcomeStore';
import { daemonLimitsOf, type DaemonLimits } from './shared/daemonLimits';
import { ServersHost } from './servers/serversHost';
import { ServerSessions } from './servers/serverSessions';
import { MachineChoice } from './servers/machineChoice';
import { serversMark } from './servers/serversView';
import { SshCareClient } from './servers/SshCareClient';
import { sshHostsOf } from './servers/sshHosts';
import { Pages } from './side/pages';
import { StatusBar } from './statusBar/statusBar';
import { clientRunner, readPickedBy, type WslCareTestApi } from './testApi';
import { fileInfoOf } from './powershell/elevatedEngine';
import { EngineHost } from './powershell/engineHost';
import { engineQueryFor, newEngineRecorder, type EngineRecorder } from './powershell/engineRecorder';
import { SchedulerHost } from './scheduler/schedulerHost';
import { TasksHost } from './windowsTasks/tasksHost';
import { sweepPending as sweepTasksPending } from './windowsTasks/tasksPending';
import { newTasksRecorder, tasksUiFor, type TasksRecorder } from './windowsTasks/tasksUi';
import { WindowsTimeGuardHost, type GuardUi } from './windowsTime/guardHost';
import { sweepPending } from './windowsTime/guardPending';
import type { GuardOptions } from './windowsTime/guardTask';
import { QUERY_SCRIPT } from './windowsTime/guardScripts';
import { guardUiFor, newGuardRecorder, recordingQuery, type GuardRecorder } from './windowsTime/guardUi';
import { RemindersHost } from './reminders/remindersHost';
import { startWindowsTime } from './windowsTime/windowsTimeFix';
import { newWindowsTimeRecorder, windowsTimeUiFor, type WindowsTimeRecorder } from './windowsTime/windowsTimeUi';
import { distroSettingText } from './wsl/distros';
import { DEFAULT_TARGET } from './wsl/distroTarget';

/**
 * AI OS Care — the extension over the `wsl-care` daemon (plan §7, E5–E6). It runs on the Windows side
 * (`extensionKind: ["ui"]`) and reaches the daemon only through `WslCareClient`, which starts the absolute
 * `%SystemRoot%\System32\wsl.exe` with one of four read-only verbs (and, since E6.S3, the two run reads) — and, since E6.S2,
 * through the cleanup controller (`root/cleanupController.ts`), the ONE host-side holder of the root boundary
 * (`root/rootCall.ts`: a closed union of five root calls). E6.S3 hangs the buttons on it (`cleanup/cleanupHost.ts`): the
 * panel's closed messages reach the host transaction (`cleanup/cleanFlow.ts`), whose runs are written to `globalState`
 * and followed by the durable poll (`cleanup/runFollower.ts`) to their end — across a reload.
 *
 * E5.S2 hangs on it: the status bar (`statusBar/`), the panel (`panel/`), both reading ONE store of the newest
 * outcomes (`state/outcomeStore.ts`), and the poller (`poll/poller.ts`) that decides when the daemon is asked — the
 * focused window only, `status` only, never a `-d` call to a stopped distribution. Activation asks `status` once when
 * the window is focused (it is no longer "starts no process": the bar needs a first answer).
 *
 * E5.S3 adds *Install daemon* (`install/`): a command and a panel button that validate the distribution, show the pinned
 * command in a modal and TYPE it into a terminal in that distribution — never run it.
 *
 * E6.S4 adds the Logs page (`logsPage/`): a `WebviewPanel` opened by *Logs* in the panel title (`wslCare.openLogs`) and
 * beside *Last cleanup* (that run), restored after a reload by its serializer; its period persisted in `globalState`, its
 * reads (`logs` / `runs` / `runs show`) the client's unprivileged run reads.
 *
 * E10.S2a adds the Archive page (`archivePage/`): a `WebviewPanel` opened by *Open archive…* in the panel's archive section and by
 * `wslCare.openArchive`, restored after a reload by its serializer; its one read is the client's unprivileged `archive list --json`.
 */

const OPEN_PANEL = 'wslCare.openPanel';

const REAL_TIMERS: Timers = {
  every: (ms, run) => {
    const handle = setInterval(run, ms);
    return () => clearInterval(handle);
  },
  nowMs: () => performance.now(),
};

const ONE_SHOT = {
  after: (ms: number, run: () => void): (() => void) => {
    const handle = setTimeout(run, ms);
    return () => clearTimeout(handle);
  },
};

/** Every number setting (`settings/numbers.ts`), read NOW — each user reads it at each use, so a change applies at once. */
function numbers(): Numbers {
  return readNumbers((key) => settings().get<unknown>(key));
}

/** The daemon's published limits from the store's newest `status` (daemon #17) — the fallback until one answers them. */
function limitsOf(store: OutcomeStore): DaemonLimits {
  const status = store.snapshot().status;

  return daemonLimitsOf(status !== undefined && status.kind === 'answered' && status.answer.verb === 'status' ? status.answer.body : undefined);
}

function settings(): vscode.WorkspaceConfiguration {
  // Application-scoped (package.json): a workspace's .vscode/settings.json cannot steer either setting.
  return vscode.workspace.getConfiguration('wslCare');
}

/** `wslCare.distro` as settings.json holds it (a hand-edited value may be any JSON type) — read by the client for every
 * call and, as `distroSettingText`, by the poller to stamp each round with its target. */
function distroSetting(): unknown {
  return settings().get<unknown>('distro', '');
}

interface Parts {
  readonly testMode: boolean;
  readonly client: WslCareClient;
  readonly runner: ReturnType<typeof clientRunner>;
  readonly cleanup: CleanupController;
  readonly install: InstallRecorder;
  readonly windowsTime: WindowsTimeRecorder;
  readonly guardRecorder: GuardRecorder;
  readonly guard: WindowsTimeGuardHost;
  /** The ONE Task Scheduler read of every task under `\wsl-care` (WR-E2) — the guard's and the Windows tasks' part alike. */
  readonly scheduler: SchedulerHost;
  /** WR-E2: the Windows tasks' part of the panel — the shared Task Scheduler read plus the staged copy's probe (read only). */
  readonly tasks: TasksHost;
  /** WR-E3: the Windows tasks' recorded document, prompts, requests and reports in Test mode — and the answers they give. */
  readonly tasksRecorder: TasksRecorder;
  /** Which PowerShell runs the Windows Time runs elevated (PLAN_pwsh_engine_windows_time.md §11 R3). */
  readonly engine: EngineHost;
  readonly engineRecorder: EngineRecorder;
  readonly gpu: GpuParts;
  /** E7.S5a: the bundled Windows daemon's row — the client of bin/wsl-care.exe, on the SAME runner seam as the client. */
  readonly bundled: BundledHost;
  readonly cleanRecorder: CleanRecorder;
  readonly host: CleanupHost;
  readonly archive: ArchiveHost;
  readonly archiveRecorder: ArchiveRecorder;
  readonly choice: RunnerChoice;
  readonly calls: string[];
  readonly store: OutcomeStore;
  readonly poller: Poller;
  readonly servers: ServersHost;
  readonly ssh: SshCareClient;
  readonly sessions: ServerSessions;
  /** Brings the run logs of every machine into the log database. */
  readonly logDatabase: LogDatabase;
  readonly focus: { override: boolean | undefined };
  readonly log: vscode.LogOutputChannel;
}

function build(context: vscode.ExtensionContext): Parts {
  const testMode = context.extensionMode === vscode.ExtensionMode.Test;
  const choice = chooseRunner(testMode, process.env);
  const calls: string[] = [];
  // ONE runner for the read-only client and the root controller: the same seam, the same Test-mode fake or closed runner.
  const runner = clientRunner(testMode, runnerFor(choice), calls);
  const client = new WslCareClient({
    runner,
    platform: process.platform,
    env: process.env,
    distroSetting,
    numbers,
    limits: () => limitsOf(store),
  });
  const cleanup = new CleanupController({ client, runner, now: () => performance.now(), sleep: (ms) => new Promise((resolve) => { setTimeout(resolve, ms); }), numbers });
  const store = new OutcomeStore();
  const focus: { override: boolean | undefined } = { override: undefined };
  const windowsClient = windowsClientOf(context, runner);
  const ssh = new SshCareClient({ runner, platform: process.platform, env: process.env, timeoutMs: () => numbers().serverStatusSeconds * 1000, slowTimeoutMs: (verb) => ceilingMs(numbers(), { call: verb }) + 10_000 });
  const servers = serversHostOf(ssh, focus, (line) => { log.error(line); });
  const poller = pollerOf(client, cleanup, windowsClient, store, focus);

  const cleanRecorder = newCleanRecorder();
  // The extension's log (review C11): a fault at a button's detached edge is written here as well as told.
  const log = vscode.window.createOutputChannel('AI OS Care', { log: true });
  context.subscriptions.push(log);
  const host = new CleanupHost({
    durable: context.globalState, controller: cleanup, read: (request, target) => client.read(request, target), outcomes: store,
    askStatus: (target) => poller.askStatus(target), refreshPanel: () => poller.refreshPanel(), focused: () => focus.override ?? vscode.window.state.focused,
    ui: cleanUiFor(testMode, cleanRecorder), timers: ONE_SHOT, now: () => performance.now(), wallNow: () => Date.now(), log: (line) => log.error(line), numbers,
  });

  const guardRecorder = newGuardRecorder();
  const engineRecorder = newEngineRecorder();
  const engine = engineHostOf(testMode, engineRecorder);
  const guardUi = guardUiFor(testMode, guardRecorder, runnerFor({ kind: 'real' }), context.subscriptions);
  const scheduler = schedulerOf(testMode, guardRecorder);
  const guard = windowsTimeGuard(context, guardUi, scheduler, engine);
  const tasksRecorder = newTasksRecorder();
  const archiveRecorder = newArchiveRecorder();
  const archive = archiveHostOf(testMode, client, runner, store, host, archiveRecorder, log);

  return {
    testMode, client, runner, cleanup, install: newInstallRecorder(), windowsTime: newWindowsTimeRecorder(), guardRecorder, guard, scheduler, engine, engineRecorder, tasksRecorder, cleanRecorder, host, archive, archiveRecorder, choice, calls, store, poller, focus, log,
    ssh, servers, sessions: sessionsOf(context, { ssh, servers, runner, focus, log, ui: cleanUiFor(testMode, cleanRecorder) }), logDatabase: logDatabaseOf({ runner, wsl: client, windows: windowsClient, ssh, store, servers, numbers, focused: () => focus.override ?? vscode.window.state.focused, every: REAL_TIMERS.every, log: (line) => { log.error(line); } }),
    bundled: new BundledHost({ version: () => windowsClient.version(), pin: BUNDLED_DAEMON }),
    tasks: tasksHostOf(context, { testMode, recorder: tasksRecorder, scheduler, windowsClient, engine, log: (line) => log.error(line) }),
    gpu: gpuParts(context, testMode, numbers, (line) => log.error(line)),
  };
}

/**
 * E7.S5a (research/PLAN_bundle_windows_binary.md §3.7): the bundled exe's client on the SAME runner as the read-only client — the
 * Test-mode fake or the closed runner, never the Windows-Time real runner — so `test:host` never starts the real exe. It starts
 * `<extension>/bin/wsl-care.exe --version` only when the panel asks (its refresh), never at activation.
 */
/**
 * The panel's members of the Windows parts: the bundled daemon's row (E7.S5a) and — WR-E2 — the Windows tasks' lines, each its view
 * and its change.
 */
function windowsPanelActions(bundled: BundledHost, windowsTasks: TasksHost): Pick<PanelActions, 'windowsDaemon' | 'onWindowsDaemonChange' | 'windowsTasks' | 'onWindowsTasksChange'> {
  return {
    windowsDaemon: () => bundled.view(),
    onWindowsDaemonChange: (listener) => bundled.onChange(listener),
    windowsTasks: () => windowsTasks.view(),
    onWindowsTasksChange: (listener) => windowsTasks.onChange(listener),
  };
}

/** The servers read over SSH, on the same runner as every other read. */
function serversHostOf(client: SshCareClient, focus: { readonly override: boolean | undefined }, log: (line: string) => void): ServersHost {
  return new ServersHost({
    hosts: () => sshHostsOf(settings().get<unknown>('sshHosts')), read: (alias) => client.status(alias), focused: () => focus.override ?? vscode.window.state.focused,
    now: () => performance.now(), refreshMs: () => numbers().serversRefreshMinutes * 60_000, every: REAL_TIMERS.every, log,
  });
}

interface SessionParts extends Pick<Parts, 'ssh' | 'servers' | 'focus' | 'log'> {
  readonly runner: ReturnType<typeof clientRunner>;
  readonly ui: ReturnType<typeof cleanUiFor>;
}

/** Check, clean and stop on the servers, on the same runner and with the same questions as in this WSL. */
function sessionsOf(context: vscode.ExtensionContext, { ssh, servers, runner, focus, log, ui }: SessionParts): ServerSessions {
  return new ServerSessions(servers, {
    ssh, runner, durable: context.globalState, ui, timers: ONE_SHOT, sleep: (ms) => new Promise((resolve) => { setTimeout(resolve, ms); }),
    focused: () => focus.override ?? vscode.window.state.focused, now: () => performance.now(), wallNow: () => Date.now(), numbers,
    log: (line) => { log.error(line); }, seen: (alias, read) => { servers.seen(alias, read); },
  });
}

/** WSL's list; on an answer the controller forgets the root check of every distribution it no longer holds (the client prunes its own maps). */
async function listedDistros(client: WslCareClient, cleanup: CleanupController): ReturnType<WslCareClient['listDistros']> {
  const list = await client.listDistros();
  if ('distros' in list) {
    cleanup.forgetUnlisted(list.distros.map((info) => info.name));
  }

  return list;
}

/** The poller: the distribution's client, and — E19.S2b — the bundled Windows daemon's `status` on the same tick, only where its client can start the exe. */
function pollerOf(client: WslCareClient, cleanup: CleanupController, windowsClient: WindowsCareClient, store: OutcomeStore, focus: { readonly override: boolean | undefined }): Poller {
  return new Poller({
    run: (verb, target, options) => client.run(verb, target, options),
    listDistros: () => listedDistros(client, cleanup),
    store,
    focused: () => focus.override ?? vscode.window.state.focused,
    refreshSeconds: () => settings().get<unknown>('refreshSeconds'),
    timers: REAL_TIMERS,
    target: () => distroSettingText(distroSetting()),
    windows: { usable: () => typeof windowsClient.exe() === 'string', status: () => windowsClient.status() },
  });
}

/**
 * ONE client of the bundled exe, shared by the panel's Windows row (`--version`), the poller (`status`, E19.S2b) and the Windows
 * tasks' part (WR-E2: the bundled exe's digest and `tasks render` on the staged copy); the `status` ceiling is the `windowsStatus` call
 * of `client/ceilings.ts`, `tasks render`'s is `wslCare.timeouts.windowsTasksStageSeconds` — each read from the settings at every call.
 * The staged copy lives under the profile's `%LOCALAPPDATA%`, which the client takes as an option and derives the folder from.
 */
function windowsClientOf(context: vscode.ExtensionContext, runner: ReturnType<typeof clientRunner>): WindowsCareClient {
  const localAppData = process.env.LOCALAPPDATA;

  return new WindowsCareClient({
    runner,
    platform: process.platform,
    extension: { scheme: context.extensionUri.scheme, fsPath: context.extensionUri.fsPath },
    timeoutMs: () => numbers().versionSeconds * 1000,
    statusTimeoutMs: () => ceilingMs(numbers(), { call: 'windowsStatus' }),
    tasksTimeoutMs: () => numbers().windowsTasksStageSeconds * 1000,
    ...(localAppData === undefined ? {} : { localAppData }),
  });
}

/** What the Windows tasks' host is built from: the shared Task Scheduler read, the one client of the bundled exe, the shared engine read and the Test-mode recorder. */
interface TasksParts {
  readonly testMode: boolean;
  readonly recorder: TasksRecorder;
  readonly scheduler: SchedulerHost;
  readonly windowsClient: WindowsCareClient;
  readonly engine: EngineHost;
  readonly log: (line: string) => void;
}

/**
 * The Windows tasks' part: it consumes the ONE Task Scheduler read and probes the staged copy through the shared client (WR-E2); since WR-E3 its
 * install and remove run ONE UNELEVATED PowerShell each — the engine `engine` chose, through the REAL runner (a recorder in Test mode, where the
 * tripwire would refuse the real thing besides). A pending run past its deadline is swept at activation, so nothing stays "waiting" after a crash.
 */
function tasksHostOf(context: vscode.ExtensionContext, parts: TasksParts): TasksHost {
  // A store that refuses leaves the record to its deadline: logged, never an unhandled rejection. (The guard's own sweep line is unchanged.)
  void sweepTasksPending(context.globalState, Date.now()).catch((e: unknown) => { parts.log(`Windows tasks: the sweep of a stale pending record failed: ${String(e)}`); });

  return new TasksHost({
    scheduler: parts.scheduler,
    client: parts.windowsClient,
    pin: BUNDLED_DAEMON,
    formatInstant: (iso) => new Date(iso).toLocaleString(),
    ui: tasksUiFor(parts.testMode, parts.recorder, runnerFor({ kind: 'real' }), context.subscriptions),
    engine: parts.engine,
    durable: context.globalState,
    nowUtcMs: () => Date.now(),
    sleep: (ms) => new Promise((resolve) => { setTimeout(resolve, ms); }),
    opTimeoutMs: () => numbers().windowsTasksSeconds * 1000,
    stageTimeoutMs: () => numbers().windowsTasksStageSeconds * 1000,
    busyRetryMs: () => numbers().windowsTasksBusyRetrySeconds * 1000,
    extensionFolder: context.extensionUri.fsPath,
    log: parts.log,
  });
}

/**
 * E10.S1: the archive's reads and its one user-layer write go through the SAME runner and the client's target checks.
 * E10.S1b: Archive now is greyed while a cleanup is in flight; the cleanup's changes re-render the archive's controls; the
 * archive host refuses on its own conditions first, then the cleanup host runs A13 through its transaction. (Its own
 * function since the GPU host joined `build()`, which the line bound then held to 50.)
 */
function archiveHostOf(testMode: boolean, client: WslCareClient, runner: ReturnType<typeof clientRunner>, store: OutcomeStore, host: CleanupHost, recorder: ArchiveRecorder, log: vscode.LogOutputChannel): ArchiveHost {
  return new ArchiveHost({
    read: (request, target) => client.read(request, target), target: (target) => client.rootTarget(target), runner, outcomes: store, ui: archiveUiFor(testMode, recorder),
    log: (line) => log.error(line), numbers, limits: () => limitsOf(store),
    cleanupFree: () => host.controls().enabled, onCleanupChange: (listener) => host.onChange(listener), archiveNow: (target) => host.archiveNow(target),
  });
}

/** The Windows Time guard's settings, read NOW (PLAN_windows_time_task.md D6): the task is built from them at install. */
function guardOptions(): GuardOptions {
  const n = numbers();
  return {
    setAutomaticStart: settings().get<boolean>('windowsTime.setAutomaticStart', true) !== false,
    everyHours: n.guardEveryHours,
    minMinutesBetweenStarts: n.guardMinMinutesBetweenStarts,
    delaySeconds: n.guardDelaySeconds,
    timeLimitMinutes: n.guardTimeLimitMinutes,
  };
}

/**
 * The engine read (PLAN_pwsh_engine_windows_time.md §11 R3): the REAL runner (never the fake wsl.exe; a recorder in Test mode),
 * shared by *Start Windows Time* and the guard's install / remove, and read again by the panel's refresh.
 */
function engineHostOf(testMode: boolean, recorder: EngineRecorder): EngineHost {
  return new EngineHost({ env: process.env, fileInfo: fileInfoOf, timeoutMs: () => numbers().engineProbeSeconds * 1000, query: engineQueryFor(testMode, recorder, runnerFor({ kind: 'real' })) });
}

/**
 * The Windows Time guard (PLAN_windows_time_task.md): its host reads Task Scheduler through the REAL runner (never the fake
 * wsl.exe; a recorder in Test mode), and its install / remove run ONE elevated PowerShell each — the engine `engine` chose.
 * A pending run past its deadline is swept at activation, so nothing stays "waiting" after a crash.
 */
function windowsTimeGuard(context: vscode.ExtensionContext, ui: GuardUi, scheduler: SchedulerHost, engine: EngineHost): WindowsTimeGuardHost {
  void sweepPending(context.globalState, Date.now());

  return new WindowsTimeGuardHost({
    env: process.env,
    options: guardOptions,
    opTimeoutMs: () => numbers().windowsTimeGuardSeconds * 1000,
    ui,
    scheduler,
    durable: context.globalState,
    nowUtcMs: () => Date.now(),
    formatInstant: (iso) => new Date(iso).toLocaleString(),
    engine,
  });
}

/**
 * The ONE Task Scheduler read of every task under `\wsl-care` (WR-E2), in `src/scheduler/`: its script is the guard's facts plus the
 * folder's tasks (`windowsTime/guardScripts.ts`), its capability to run it comes from the process layer — the real UNELEVATED
 * runner, or the recorder in Test mode — and is not one of the guard's surfaces; bounded by
 * `wslCare.timeouts.windowsTimeGuardQuerySeconds`. The guard and the Windows tasks' part both consume it.
 */
function schedulerOf(testMode: boolean, recorder: GuardRecorder): SchedulerHost {
  const query = testMode ? recordingQuery(recorder) : runnerFor({ kind: 'real' });

  return new SchedulerHost({ env: process.env, queryTimeoutMs: () => numbers().windowsTimeGuardQuerySeconds * 1000, script: QUERY_SCRIPT, query });
}

/** Two subscriptions as one: the guard's part re-renders on Task Scheduler's answers AND on the engine read's (D6). */
function bothChanges(first: () => void, second: () => void): () => void {
  return () => { first(); second(); };
}

/** A guard flow from a button or the palette — its faults logged at the detached edge, never thrown into VS Code. */
function guardFlow(parts: Parts, op: 'install' | 'remove'): () => void {
  return () => { void parts.guard.run(op).catch((e: unknown) => { parts.log.error(`Windows Time guard ${op} failed: ${String(e)}`); }); };
}

/** The three flows of the Windows tasks, as the panel's buttons and the palette commands run them. */
type TasksFlows = Pick<PanelActions, 'installWindowsWatchTask' | 'installWindowsArchiveTask' | 'removeWindowsTasks' | 'runWindowsWatchTask' | 'runWindowsArchiveTask'>;

/** A Windows tasks flow from a button or the palette — its faults logged at the detached edge, never thrown into VS Code. */
function tasksFlow(parts: Parts, op: Parameters<TasksHost['run']>[0]): () => void {
  return () => { void parts.tasks.run(op).catch((e: unknown) => { parts.log.error(`Windows tasks ${op.kind} failed: ${String(e)}`); }); };
}

function tasksFlowsOf(parts: Parts): TasksFlows {
  return {
    installWindowsWatchTask: tasksFlow(parts, { kind: 'install', task: 'watch' }),
    installWindowsArchiveTask: tasksFlow(parts, { kind: 'install', task: 'archive' }),
    removeWindowsTasks: tasksFlow(parts, { kind: 'remove' }),
    runWindowsWatchTask: tasksFlow(parts, { kind: 'run', task: 'watch' }),
    runWindowsArchiveTask: tasksFlow(parts, { kind: 'run', task: 'archive' }),
  };
}

const SSH_CONFIG = '.ssh/config';

/** The person's own OpenSSH configuration; `''` when there is none. */
async function sshConfigText(): Promise<string> {
  return fs.promises.readFile(path.join(os.homedir(), SSH_CONFIG), 'utf8').catch(() => '');
}

/** The Machines page: install, update and check the daemon of this WSL and of the servers. The terminal is real, or recorded in Test mode. */
function machinesPanel(context: vscode.ExtensionContext, parts: Parts, refreshWsl: () => Promise<void>): { readonly page: MachinesPanel; readonly machinesHost: MachinesHost } {
  const { client, ssh, servers, store, poller, log, testMode } = parts;
  const machinesHost = new MachinesHost({
    client, ssh, servers, wslStatus: () => store.snapshot().status, sshConfig: () => (testMode ? Promise.resolve('') : sshConfigText()), ui: installUiFor(testMode, parts.install),
    readWsl: async () => {
      const outcome = await poller.askStatus(DEFAULT_TARGET);
      // The other figures of the panel take longer, and the page does not wait for them.
      void refreshWsl();

      return outcome;
    },
    savedHosts: () => { const saved = settings().get<unknown>('sshHosts'); return Array.isArray(saved) ? saved as readonly unknown[] : []; },
    saveHosts: async (hosts) => { await settings().update('sshHosts', hosts, vscode.ConfigurationTarget.Global); },
  });
  const page = new MachinesPanel(context.extensionUri, machinesHost, (line) => { log.error(line); });
  context.subscriptions.push(page, { dispose: servers.onChange(() => { page.changed(); }) }, { dispose: store.onChange(() => { page.changed(); }) });

  return { page, machinesHost };
}

/**
 * *Start Windows Time* (PLAN_windows_time_guard.md D7): the modal shows the exact commands, ONE elevated PowerShell runs
 * them through the real runner (never the fake wsl.exe, never in Test mode — a recorder there), and a finished fix starts
 * *Run full check now* so the daemon's persisted verdicts show the result. One fix at a time: a second click while one runs
 * starts nothing (the progress notification says what is running).
 */
function windowsTimeFixer(parts: Parts): () => void {
  const ui = windowsTimeUiFor(parts.testMode, parts.windowsTime, runnerFor({ kind: 'real' }));
  let running = false;

  return () => {
    if (running) {
      return;
    }
    running = true;
    void startWindowsTime({
      env: process.env,
      setAutomaticStart: () => settings().get<boolean>('windowsTime.setAutomaticStart', true) !== false,
      timeoutMs: () => numbers().windowsTimeFixSeconds * 1000,
      afterDone: () => { void parts.host.runFullCheck(DEFAULT_TARGET); },
      engine: parts.engine,
      ...ui,
    }).catch((e: unknown) => { parts.log.error(`Start Windows Time failed: ${String(e)}`); }).finally(() => { running = false; });
  };
}

/** The Logs page: its history and its *Now* half are the chosen machine's (`side/pages.ts`). */
function logsPanel(context: vscode.ExtensionContext, parts: Parts, pages: () => Pages, choice: MachineChoice): LogsPanel {
  const { log, logDatabase: { collector, store } } = parts;
  const wallNow = (): number => Date.now();
  const history = new RecordedHistory({
    collected: () => collector.view(), store, choice, readMachine: (request) => pages().read(request), status: () => pages().status(), wallNow,
  });

  const logs = new LogsPanel(context.extensionUri, {
    durable: context.globalState, read: (request) => history.read(request), round: (requests) => history.round(requests), recorded: () => history.state(),
    openLogDatabase: () => { void vscode.commands.executeCommand('wslCare.openLogDatabase'); }, machine: () => history.key(), status: () => history.status(), wallNow, numbers,
  }, {
    view: () => pages().nowView(), machines: (tab) => history.machines(pages().machines(tab)), refresh: () => pages().refresh(), page: (message) => pages().page(message),
    machine: (message) => { history.choose(message); }, source: (id) => history.chooseSource(id),
  }, (line) => log.error(line));
  context.subscriptions.push({ dispose: collector.onChange(() => { logs.changed(); }) });

  return logs;
}

/** What the timer of the shown machine leaves out, from its last `status`. */
function timerSkips(choice: MachineChoice, store: OutcomeStore): unknown {
  const server = choice.server();
  const answer = server === undefined ? statusOf(store.snapshot().status) : server.good?.read.answer;

  return answer?.body.timerSkips;
}

/** The Settings page: the settings of the chosen machine, and the changes of this WSL's. */
function settingsPanel(context: vscode.ExtensionContext, parts: Parts, choice: MachineChoice): SettingsPanel {
  const { client, ssh, store, log } = parts;
  const read = (request: RunRead): Promise<ReadOutcome> => client.read(request, DEFAULT_TARGET);
  const ui = cleanUiFor(parts.testMode, parts.cleanRecorder);

  return new SettingsPanel(context.extensionUri, {
    server: () => choice.server()?.alias,
    machine: () => `${choice.key()}|${distroSettingText(distroSetting())}`,
    read: () => { const server = choice.server(); return server === undefined ? read({ read: 'configGet' }) : ssh.read(server.alias, { read: 'configGet' }); },
    skips: () => timerSkips(choice, store),
    buildFolders: chosenBuildFolders(parts.host, parts.sessions, choice),
    flow: (bound) => new SettingsFlow({ read, bound, target: () => client.rootTarget(DEFAULT_TARGET), confirm: (modal) => ui.confirm(modal), runner: parts.runner, numbers, limits: () => limitsOf(store), wallNow: () => Date.now() }),
    extensionSettings: () => { void vscode.commands.executeCommand('workbench.action.openSettings', '@ext:remsoftdev.ai-os-care'); },
    logDatabase: () => { void vscode.commands.executeCommand('wslCare.openLogDatabase'); },
    chooseArchiveFolder: (distro) => parts.archive.choose(DEFAULT_TARGET, distro),
  }, (line) => { log.error(line); });
}

/** The Settings page follows the chosen machine and the distribution of the setting. */
function settingsSubscriptions(page: SettingsPanel, choice: MachineChoice, { servers, store, host, sessions }: Parts): vscode.Disposable[] {
  const follow = (): void => { page.machineChanged(); };
  const folders = (): void => { page.buildFoldersChanged(); };

  return [
    page, { dispose: choice.onChange(follow) }, { dispose: servers.onChange(follow) },
    { dispose: store.onChange(folders) }, { dispose: host.onChange(folders) }, { dispose: sessions.onChange(folders) },
    vscode.workspace.onDidChangeConfiguration((event) => { if (event.affectsConfiguration('wslCare.distro')) { follow(); } }),
  ];
}

/** The side panel: the short view of the chosen machine, and the switch. */
function sidePanel(context: vscode.ExtensionContext, pages: Pages, choice: MachineChoice): PanelProvider {
  return new PanelProvider(context.extensionUri, {
    view: () => pages.sideView(), machines: () => pages.machines(), onChange: (listener) => pages.onChange(listener), refresh: () => pages.refresh(), page: (message) => pages.page(message),
    machine: (message) => { if (message.type === 'machine') { choice.choose(message.key); } else { void vscode.commands.executeCommand('wslCare.openLogs'); } },
  });
}

/** The reminders (#216): an old daemon and dry run left on. In Test mode the notification is not shown and counts as dismissed. */
function remindersOf(context: vscode.ExtensionContext, parts: Parts, update: () => void): RemindersHost {
  const host = new RemindersHost({
    read: (request) => parts.client.read(request, DEFAULT_TARGET), status: () => parts.store.snapshot().status, wallNow: () => Date.now(), seen: context.globalState, update,
    offer: async (old) => !parts.testMode
      && (await vscode.window.showInformationMessage(`AI OS Care: daemon ${old.installed} is installed, ${old.available} is available.`, 'Update', 'Later')) === 'Update',
  });
  context.subscriptions.push({ dispose: parts.store.onChange(() => { void host.statusChanged().catch((e: unknown) => { parts.log.error(`reminders: ${String(e)}`); }); }) });

  return host;
}

/**
 * The panel's refresh: the ONE shared Task Scheduler read — the guard host and the Windows tasks' host both FOLLOW its change, neither
 * asks it itself (WR-E2, the coai code round finding 0) — and the tasks' probe of the staged copy, the panel round (`status`,
 * `preview`, `doctor`) and, once that round's `status` is in the store (its capabilities decide what is asked), the archive's two
 * reads (E10.S1) — never more often. These are the ONE call sites of the shared read and of the probe: they run when the panel
 * opens, becomes visible or is refreshed, and nowhere else (an elevated guard run answering reads once more, through the guard).
 */
function panelRefresh(parts: Parts, reminders: RemindersHost): (options?: RunOptions) => Promise<void> {
  return (options) => {
    void parts.scheduler.refresh();
    void parts.tasks.refresh();
    void parts.engine.refresh();
    void parts.bundled.refresh();
    void parts.gpu.host.refresh();
    parts.servers.refresh();
    const round = parts.poller.refreshPanel(options);
    void round.then(() => reminders.refresh()).catch((e: unknown) => { parts.log.error(`reminders: the refresh failed: ${String(e)}`); });
    void round.then(() => parts.archive.refresh()).catch((e: unknown) => { parts.log.error(`archive: the refresh failed: ${String(e)}`); });

    return round;
  };
}

/** E10.S1: the archive's part of the panel — its controls, their changes, and its two flows (the panel button and the command). */
function archiveActions(parts: Parts, page: ArchivePanel): Pick<PanelActions, 'archive' | 'onArchiveChange' | 'chooseArchiveFolder' | 'stopArchiving' | 'archiveNow' | 'openArchive'> {
  return {
    archive: () => parts.archive.view(),
    onArchiveChange: (listener) => parts.archive.onChange(listener),
    chooseArchiveFolder: () => { void parts.archive.choose(DEFAULT_TARGET); },
    stopArchiving: () => { void parts.archive.stop(DEFAULT_TARGET); },
    // E10.S1b own review #1: the archive host refuses on the archive's conditions, then hands it to the cleanup host (its own).
    archiveNow: () => { void parts.archive.archiveNow(DEFAULT_TARGET); },
    // E10.S2a: the Archive page — it reads the list itself.
    openArchive: () => { void page.show(); },
  };
}

/** S7b.2b: the client-gone relays' line and button — the cleanup host's — and *Stop client-gone relays* (the button and the command). */
function relayActions(parts: Parts): Pick<PanelActions, 'relays' | 'stopRelays'> {
  return {
    relays: () => parts.host.relays(),
    stopRelays: () => { void parts.host.stopRelays(DEFAULT_TARGET); },
  };
}

/** The panel's parts beyond the cleanup and the guard: the archive's (E10.S1), the relays' (S7b.2b) and the Windows tasks' five flows (WR-E3, WR-E4). */
function panelExtras(parts: Parts, page: ArchivePanel): ReturnType<typeof archiveActions> & ReturnType<typeof relayActions> & TasksFlows {
  return { ...archiveActions(parts, page), ...relayActions(parts), ...tasksFlowsOf(parts) };
}

function archivePanel(context: vscode.ExtensionContext, parts: Parts): ArchivePanel {
  const { client, store, log, host } = parts;
  // E10.S2b: *Restore* is the cleanup host's — the page hands it entry ids as text and reads its facts; it never touches root/.
  const restore = { facts: () => ({ inFlight: host.restoreInFlight(), state: host.controls().state, blocker: host.restoreBlocker() }), start: (ids: readonly string[]) => host.restore(ids, DEFAULT_TARGET) };

  return new ArchivePanel(context.extensionUri, { read: (request) => client.read(request, DEFAULT_TARGET), status: () => store.snapshot().status, restore }, (line) => log.error(line));
}

/** The Archive page (E10.S2a): itself, its command (also the archive section's *Open archive…*), the status and the restore (E10.S2b) it follows, its serializer. */
function archivePageSubscriptions(page: ArchivePanel, store: OutcomeStore, host: CleanupHost): vscode.Disposable[] {
  return [
    page,
    vscode.commands.registerCommand('wslCare.openArchive', () => page.show()),
    { dispose: store.onChange(() => page.statusChanged()) },
    { dispose: host.onChange(() => page.restoreChanged()) },
    vscode.window.registerWebviewPanelSerializer(ArchivePanel.viewType, { deserializeWebviewPanel: (restored) => { page.restore(restored); return Promise.resolve(); } }),
  ];
}

/** The Logs page (E6.S4): itself, its title-bar command, the changes it follows, and its serializer for a reload. */
function logsSubscriptions(logs: LogsPanel, pages: Pages): vscode.Disposable[] {
  return [
    logs,
    vscode.commands.registerCommand('wslCare.openLogs', () => logs.show()),
    { dispose: pages.onMachineChange(() => logs.changed()) },
    { dispose: pages.onAge(() => { logs.aged(); }) },
    vscode.window.registerWebviewPanelSerializer(LogsPanel.viewType, { deserializeWebviewPanel: (restored) => { logs.restore(restored); return Promise.resolve(); } }),
  ];
}

interface Flows {
  readonly refresh: PanelActions['refresh'];
  readonly install: () => void;
  readonly openRunLogs: () => void;
  readonly openSettings: () => void;
  readonly reminders: RemindersHost;
  readonly archivePage: ArchivePanel;
}

/** What the buttons do on this WSL. */
function panelActions(parts: Parts, flows: Flows): PanelActions {
  const { host } = parts;

  return {
    refresh: flows.refresh,
    openSettings: flows.openSettings,
    installDaemon: flows.install,
    startWindowsTime: windowsTimeFixer(parts),
    clean: (rowIds, selected) => { void host.clean(rowIds, selected, DEFAULT_TARGET); },
    runFullCheck: () => { void host.runFullCheck(DEFAULT_TARGET); },
    stop: (index) => { void host.stop(index, DEFAULT_TARGET); },
    cleanup: () => host.controls(),
    onCleanupChange: (listener) => host.onChange(listener),
    openRunLogs: flows.openRunLogs,
    guard: () => parts.guard.view(),
    onGuardChange: (listener) => bothChanges(parts.guard.onChange(listener), parts.engine.onChange(listener)),
    installWindowsTimeGuard: guardFlow(parts, 'install'),
    removeWindowsTimeGuard: guardFlow(parts, 'remove'),
    ...flows.reminders.panelPart(),
    ...panelExtras(parts, flows.archivePage),
    ...gpuPanelActions(parts.gpu),
    ...windowsPanelActions(parts.bundled, parts.tasks),
  };
}

function wire(context: vscode.ExtensionContext, parts: Parts): { bar: StatusBar; panel: PanelProvider; logs: LogsPanel; archivePage: ArchivePanel; settingsPage: SettingsPanel; machines: MachinesPanel } {
  const { poller, store, focus, host } = parts;
  const install = (): void => { machines.show(); };
  const choice = new MachineChoice({ durable: context.globalState, servers: () => parts.servers.view(), log: (line) => parts.log.error(line) });
  const logs = logsPanel(context, parts, () => pages, choice);
  const archivePage = archivePanel(context, parts);
  const bar = new StatusBar(store, OPEN_PANEL, { mark: () => parts.gpu.host.barMark(), onChange: (listener) => parts.gpu.host.onChange(listener) }, { mark: () => serversMark(parts.servers.view()), onChange: (listener) => parts.servers.onChange(listener) });
  const reminders = remindersOf(context, parts, install);
  const refreshAll = panelRefresh(parts, reminders);
  const settingsPage = settingsPanel(context, parts, choice);
  const { page: machines, machinesHost } = machinesPanel(context, parts, refreshAll);
  logDatabasePage(context, { ...parts, machinesHost, openMachines: install, showRuns: (id) => { void logs.showRunsOf(id); }, numbers, settings });
  helpPage(context, { settings, version: buildVersion(), log: (line) => { parts.log.error(line); } });
  const actions = panelActions(parts, { refresh: refreshAll, install, openSettings: () => settingsPage.show(), openRunLogs: () => { void logs.show(lastCleanupPeriod(pages.status())); }, reminders, archivePage });
  const pages: Pages = new Pages({
    store, actions, choice, servers: parts.servers, sessions: parts.sessions, readWsl: (request) => parts.client.read(request, DEFAULT_TARGET), readServer: (alias, request) => parts.ssh.read(alias, request),
    visible: () => panel.isVisible(), now: () => performance.now(), every: REAL_TIMERS.every, wallNow: () => Date.now(), log: (line) => parts.log.error(line),
  });
  const panel: PanelProvider = sidePanel(context, pages, choice);
  context.subscriptions.push(
    bar,
    panel,
    pages,
    { dispose: () => poller.dispose() },
    { dispose: () => { host.dispose(); parts.archive.dispose(); parts.sessions.dispose(); parts.logDatabase.dispose(); parts.servers.dispose(); } },
    vscode.window.registerWebviewViewProvider(PanelProvider.viewId, panel),
    vscode.commands.registerCommand(OPEN_PANEL, () => vscode.commands.executeCommand(`${PanelProvider.viewId}.focus`)),
    ...commandsOf(actions, () => pages.refresh(), () => { settingsPage.showBuildFolders(); }),
    ...settingsSubscriptions(settingsPage, choice, parts), ...logsSubscriptions(logs, pages), ...archivePageSubscriptions(archivePage, store, host),
    vscode.window.onDidChangeWindowState((state) => { if (focus.override === undefined) { poller.focusChanged(state.focused); host.start(); parts.sessions.start(); parts.servers.look(); } }),
    ...settingsListeners(parts, panel, refreshAll),
  );

  return { bar, panel, logs, archivePage, settingsPage, machines };
}

/** Every setting a host re-reads the moment it changes — and the GPU story's own command and listener (`gpu/gpuWiring.ts`). */
function settingsListeners(parts: Parts, panel: PanelProvider, refreshAll: () => Promise<void>): vscode.Disposable[] {
  return [
    vscode.workspace.onDidChangeConfiguration((event) => configurationChanged(event, parts, panel, refreshAll)),
    ...gpuRegistrations(parts.gpu),
    // A guard setting re-derives the guard's line at once: "install it again to update it" follows the setting (gemini).
    vscode.workspace.onDidChangeConfiguration((event) => { if (event.affectsConfiguration('wslCare.windowsTime')) { parts.guard.settingsChanged(); } }),
  ];
}

function configurationChanged(event: vscode.ConfigurationChangeEvent, parts: Parts, panel: PanelProvider, refreshAll: () => Promise<void>): void {
  const changed: Readonly<Record<string, () => void>> = {
    'wslCare.refreshSeconds': () => { parts.poller.settingsChanged(); },
    'wslCare.sshHosts': () => { parts.servers.hostsChanged(); },
    'wslCare.distro': () => { void (panel.isVisible() ? refreshAll() : parts.poller.tick()); },
  };
  Object.entries(changed).filter(([key]) => event.affectsConfiguration(key)).forEach(([, apply]) => { apply(); });
}

function testApi(parts: Parts, { bar, panel, logs, archivePage, settingsPage, machines }: ReturnType<typeof wire>): WslCareTestApi {
  const { poller, calls, focus } = parts;

  return {
    calls: () => [...calls],
    resetCalls: () => { calls.length = 0; },
    runnerKind: () => parts.choice.kind,
    statusBar: () => bar.view(),
    setFocused: (focused) => { focus.override = focused; poller.focusChanged(focused); parts.host.start(); },
    tick: () => poller.tick(),
    refreshPanel: () => poller.refreshPanel(),
    startWsl: () => poller.refreshPanel({ startIfStopped: true }),
    settled: () => poller.settled(),
    listDistros: () => poller.listDistros(),
    readPicked: (name, options) => readPickedBy(poller, name, options),
    lastRendered: () => panel.lastRendered(),
    install: () => parts.install,
    windowsTime: () => parts.windowsTime,
    windowsTimeGuard: () => parts.guard,
    windowsTasks: () => parts.tasks,
    tasksRecorder: () => parts.tasksRecorder,
    guardRecorder: () => parts.guardRecorder,
    gpu: () => parts.gpu.host,
    gpuRecorder: () => parts.gpu.recorder,
    bundled: () => parts.bundled,
    cleanup: () => parts.cleanup,
    cleanupHost: () => parts.host,
    cleanRecorder: () => parts.cleanRecorder,
    logs: () => logs,
    archivePage: () => archivePage,
    settingsPage: () => settingsPage,
    machinesPage: () => machines,
    archive: () => parts.archive,
    archiveRecorder: () => parts.archiveRecorder,
    buildVersion,
  };
}

export function activate(context: vscode.ExtensionContext): WslCareTestApi | undefined {
  const parts = build(context);
  const wired = wire(context, parts);
  parts.poller.start();
  parts.host.start();
  parts.sessions.start();
  parts.gpu.host.start();
  if (!parts.testMode) {
    parts.logDatabase.start();
  }

  return context.extensionMode === vscode.ExtensionMode.Test ? testApi(parts, wired) : undefined;
}

export function deactivate(): void {
  // Everything is disposed through context.subscriptions.
}
