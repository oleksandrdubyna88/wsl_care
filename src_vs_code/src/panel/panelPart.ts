import type { RowId } from '../cleanup/rowIds';
import type { RunOptions } from '../client/WslCareClient';
import type { RelaysControls } from '../relays/relaysView';
import type { Reminder } from '../reminders/reminders';
import type { OutcomeStore } from '../state/outcomeStore';
import type { WindowsDaemonView } from '../bundled/bundledView';
import type { PageMessage } from './messages';
import type { ArchiveControls, CleanupControls, GpuView, GuardView, PanelView, WindowsTasksView } from './view';
import { buildPanelView } from './viewModel';

/**
 * What the side panel and the *Now* half of the Logs page share: the host's actions, the view of this WSL built from them, and
 * the road from a page's message to an action. Nothing that a page sends reaches a client as data.
 */

export interface PanelActions {
  readonly refresh: (options?: RunOptions) => Promise<void>;
  readonly openSettings: () => void;
  readonly installDaemon: () => void;
  /** An old daemon, dry run left on (`reminders/remindersHost.ts`). */
  readonly reminders: () => readonly Reminder[];
  readonly onRemindersChange: (listener: () => void) => () => void;
  /** PLAN_windows_time_guard.md D7: *Start Windows Time* — the host's modal, then ONE elevated PowerShell. */
  readonly startWindowsTime: () => void;
  /** E6.S3: a row's *Clean* (`selected` false) or *Clean selected* — the host's transaction from here on. */
  readonly clean: (rowIds: readonly RowId[], selected: boolean) => void;
  readonly runFullCheck: () => void;
  /** The index into the stoppable runs the host read itself — never a run id from the page. */
  readonly stop: (index: number) => void;
  /** The cleanup controls, derived by the host from the daemon's state and its journal. */
  readonly cleanup: () => CleanupControls;
  /** Called whenever the cleanup state changes (the journal, a result, the optimistic flag); returns an unsubscribe. */
  readonly onCleanupChange: (listener: () => void) => () => void;
  /** E6.S4: *Logs* beside *Last cleanup* — the Logs page on the run `status.lastCleanup` names. */
  readonly openRunLogs: () => void;
  /** PLAN_windows_time_task.md: the guard's line (Task Scheduler's answer + the pending run), and its two flows. */
  readonly guard: () => GuardView;
  readonly onGuardChange: (listener: () => void) => () => void;
  readonly installWindowsTimeGuard: () => void;
  readonly removeWindowsTimeGuard: () => void;
  /** E10.S1: the archive's controls (the daemon's archive reads + the flow in flight), and its two flows. */
  readonly archive: () => ArchiveControls;
  readonly onArchiveChange: (listener: () => void) => () => void;
  readonly chooseArchiveFolder: () => void;
  readonly stopArchiving: () => void;
  /** E10.S1b: *Archive now* — A13 through the cleanup host's transaction. */
  readonly archiveNow: () => void;
  /** PLAN_gpu_health.md D6: the GPU alerts (Windows' answer + the pending enable), and *Enable <GPU>* by the adapter's index in the READ the button came from. */
  readonly gpu: () => GpuView;
  readonly onGpuChange: (listener: () => void) => () => void;
  readonly enableGpu: (index: number, readAt: number) => void;
  /** E10.S2a: *Open archive…* — the Archive page, which reads `archive list` itself. */
  readonly openArchive: () => void;
  /** S7b.2b: the client-gone relays' line and button (the cleanup host's; its changes arrive with the cleanup's). */
  readonly relays: () => RelaysControls;
  /** S7b.2b: *Stop client-gone relays* — A21 through the cleanup host's transaction. */
  readonly stopRelays: () => void;
  /** E7.S5a: the bundled Windows daemon's row — read on the panel's refresh, never at activation. */
  readonly windowsDaemon: () => WindowsDaemonView;
  readonly onWindowsDaemonChange: (listener: () => void) => () => void;
  /** WR-E2: the Windows tasks' lines — the shared Task Scheduler read and the staged copy's probe (`windowsTasks/tasksHost.ts`). */
  readonly windowsTasks: () => WindowsTasksView;
  readonly onWindowsTasksChange: (listener: () => void) => () => void;
  /** WR-E3: the Windows tasks' three buttons — each ONE unelevated PowerShell, after the host's own modal (`windowsTasks/tasksFlow.ts`). */
  readonly installWindowsWatchTask: () => void;
  readonly installWindowsArchiveTask: () => void;
  readonly removeWindowsTasks: () => void;
  /** WR-E4: *Run the Windows watch now* and *Archive Windows sessions now* — ONE unelevated PowerShell asking Task Scheduler to start the registered task. */
  readonly runWindowsWatchTask: () => void;
  readonly runWindowsArchiveTask: () => void;
}


/** The full view of this WSL. */
export function panelViewOf(store: OutcomeStore, actions: PanelActions): PanelView {
  return buildPanelView(store.snapshot(), actions.cleanup(), actions.guard(), actions.archive(), actions.gpu(), actions.relays(), actions.windowsDaemon(), actions.windowsTasks(), actions.reminders());
}

/** Every change that the full view shows; returns one unsubscribe. */
export function onPanelChange(store: OutcomeStore, actions: PanelActions, listener: () => void): () => void {
  const stops = [
    store.onChange(listener), actions.onCleanupChange(listener), actions.onGuardChange(listener), actions.onArchiveChange(listener), actions.onGpuChange(listener),
    actions.onWindowsDaemonChange(listener), actions.onWindowsTasksChange(listener), actions.onRemindersChange(listener),
  ];

  return () => { stops.forEach((stop) => stop()); };
}

/**
 * What reaches the actions of this WSL and this computer while a SERVER is chosen; check, clean and stop go to the server's session
 * (`side/pages.ts`). The alert of this PC's graphics card stands above every machine, so its button works there too.
 */
const ON_A_SERVER: ReadonlySet<PageMessage['type']> = new Set(['refresh', 'openSettings', 'openRunLogs', 'installDaemon', 'enableGpu']);

export function allowedOn(message: PageMessage, serverChosen: boolean): boolean {
  return !serverChosen || ON_A_SERVER.has(message.type);
}

type Handlers = { readonly [K in PageMessage['type']]: (m: Extract<PageMessage, { type: K }>) => void };

function handlersOf(actions: PanelActions): Handlers {
  return {
    // The page's own two are its host's: they reach no action.
    ready: () => undefined,
    rendered: () => undefined,
    refresh: () => { void actions.refresh(); },
    startWsl: () => { void actions.refresh({ startIfStopped: true }); },
    openSettings: () => actions.openSettings(),
    installDaemon: () => actions.installDaemon(),
    startWindowsTime: () => actions.startWindowsTime(),
    installWindowsTimeGuard: () => actions.installWindowsTimeGuard(),
    removeWindowsTimeGuard: () => actions.removeWindowsTimeGuard(),
    installWindowsWatchTask: () => actions.installWindowsWatchTask(),
    installWindowsArchiveTask: () => actions.installWindowsArchiveTask(),
    removeWindowsTasks: () => actions.removeWindowsTasks(),
    runWindowsWatchTask: () => actions.runWindowsWatchTask(),
    runWindowsArchiveTask: () => actions.runWindowsArchiveTask(),
    chooseArchiveFolder: () => actions.chooseArchiveFolder(),
    stopArchiving: () => actions.stopArchiving(),
    archiveNow: () => actions.archiveNow(),
    openArchive: () => actions.openArchive(),
    stopRelays: () => actions.stopRelays(),
    clean: (m) => actions.clean(m.rowIds, false),
    cleanSelected: (m) => actions.clean(m.rowIds, true),
    runFullCheck: () => actions.runFullCheck(),
    stop: (m) => actions.stop(m.index),
    openRunLogs: () => actions.openRunLogs(),
    enableGpu: (m) => actions.enableGpu(m.index, m.readAt),
  };
}

export function runPageMessage(message: PageMessage, actions: PanelActions): void {
  (handlersOf(actions)[message.type] as (m: PageMessage) => void)(message);
}
