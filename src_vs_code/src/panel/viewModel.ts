import type { VerbOutcome } from '../client/outcome';
import { failureText } from '../failureText';
import type { Snapshot } from '../state/outcomeStore';
import { FIELD_MAP, isArriving, SECTIONS, type FieldRow, type ReadRow } from './fieldMap';
import { at, unavailableAncestor } from './jsonPath';
import { isUnavailable, list, unavailableText, type Json } from './read';
import { RENDERERS, type Rendered } from './rowRenderers';
import type { CleanupControls, PanelView, ViewLevel, ViewRow, ViewSection } from './view';
import { NO_ARCHIVE, type ArchiveControls } from '../archive/archiveView';
import { NO_WINDOWS_DAEMON, type WindowsDaemonView } from '../bundled/bundledView';
import type { GpuView } from '../gpu/gpuState';
import { NO_RELAYS, type RelaysControls } from '../relays/relaysView';
import { NO_WINDOWS_TASKS, type WindowsTasksView } from '../windowsTasks/tasksView';
import type { Reminder } from '../reminders/reminders';
import type { GuardView } from '../windowsTime/guardState';
import { windowsTimeNeedsFix } from '../windowsTime/windowsTimeNeed';
import { newestVolumes, withNewest } from '../volumes/newestVolumes';

/**
 * The panel's view, a pure function of the store's snapshot and `FIELD_MAP` — so what the page shows is exactly what
 * the table (and the document generated from it) says. For each row, in this order:
 *
 * 1. it `arrives` in a later epic → "arrives in E# — why";
 * 2. its verb was not asked yet → "checking…";
 * 3. its verb failed (stopped, not installed, a newer schema …) → that failure's short state — per verb, so an unknown
 *    `preview` major blanks only the rows read from `preview` (plan §6);
 * 4. its path is absent from the answer → "update the daemon to see this" (the compatibility rule: never 0) — unless an
 *    ANCESTOR on the path was answered `available: false` (`vm`, `vm.memory`), which then reads as 5 with ITS reason;
 * 5. the figure is `available: false` → "unavailable — <reason>";
 * 6. otherwise its kind's renderer.
 *
 * The Windows volumes are the exception (#239): WSL and the Windows program both read them, and the newer reading is shown, also while WSL
 * is stopped.
 */

const MISSING = 'update the daemon to see this';

const PLAIN: Omit<ViewRow, 'id' | 'label' | 'value'> = { state: 'value', level: 'none', headers: [], items: [] };

function row(field: FieldRow, rendered: Rendered): ViewRow {
  return { ...PLAIN, ...rendered, id: field.id, label: field.label };
}

/** A path with no value: 'unavailable — <reason>' when an ancestor was answered unavailable (it then has no children),
 * else 'update the daemon to see this' — the field is genuinely absent, an older daemon. */
function absent(body: unknown, path: string): Rendered {
  const parent = unavailableAncestor(body, path);

  return parent === undefined ? { value: MISSING, state: 'missing' } : { value: unavailableText(parent), state: 'unavailable' };
}

function fromAnswer(field: ReadRow, outcome: Extract<VerbOutcome, { kind: 'answered' }>): Rendered {
  const body = 'body' in outcome.answer ? outcome.answer.body : undefined;
  const value = at(body, field.path);
  if (value === undefined) {
    return absent(body, field.path);
  }

  return isUnavailable(value) ? { value: unavailableText(value), state: 'unavailable' } : RENDERERS[field.kind](value);
}

function fromOutcome(field: ReadRow, outcome: VerbOutcome | undefined): Rendered {
  if (outcome === undefined) {
    return { value: 'checking…', state: 'checking' };
  }

  return outcome.kind === 'answered' ? fromAnswer(field, outcome) : { value: failureText(outcome).label, state: 'blocked' };
}

function rowFor(field: FieldRow, snapshot: Snapshot): ViewRow {
  if (isArriving(field)) {
    return row(field, { value: `arrives in ${field.arrives} — ${field.why}`, state: 'arrives' });
  }

  return row(field, fromNewest(field, snapshot) ?? fromOutcome(field, snapshot[field.verb]));
}

/** The two rows that show `disk.volumeFree`: its own, and its line in the list of all verdicts. Nothing when there is nothing to show. */
const NEWEST: Readonly<Record<string, (newest: Json, snapshot: Snapshot) => unknown>> = {
  'disk.volumes': (newest) => newest,
  'health.verdicts': (newest, { status }) => {
    const verdicts = list(statusBody(status), 'verdicts');

    return verdicts.length === 0 ? undefined : withNewest(verdicts, newest);
  },
};

function fromNewest(field: ReadRow, snapshot: Snapshot): Rendered | undefined {
  const newest = newestVolumes(snapshot);
  const value = newest && NEWEST[field.id]?.(newest.raw, snapshot);

  return value === undefined ? undefined : RENDERERS[field.kind](value);
}

function sections(snapshot: Snapshot): ViewSection[] {
  return SECTIONS.map((section) => ({ id: section.id, title: section.title, rows: FIELD_MAP.filter((f) => f.section === section.id).map((f) => rowFor(f, snapshot)) }));
}

function distroOf(snapshot: Snapshot): string {
  const status = snapshot.status;
  return status !== undefined && status.kind === 'answered' ? ` — ${status.distro}` : '';
}

function failureNotice(status: Exclude<VerbOutcome, { kind: 'answered' }>): { notice: string; noticeLevel: ViewLevel } {
  return { notice: failureText(status).sentence, noticeLevel: status.kind === 'stopped' ? 'warn' : 'critical' };
}

type Notice = Pick<PanelView, 'notice' | 'noticeLevel'>;

/** The sentence above the sections: the status failure's, or "asking", or nothing. */
export function statusNotice(snapshot: Snapshot): Notice {
  const status = snapshot.status;
  if (status !== undefined && status.kind !== 'answered') {
    return failureNotice(status);
  }

  return { notice: snapshot.checking ? 'Asking the daemon…' : '', noticeLevel: 'none' };
}

/** The button a status failure offers first: start a stopped distribution, or install a missing daemon (E5.S3). */
const FIRST_ACTION: Partial<Record<VerbOutcome['kind'], PanelView['actions'][number]>> = {
  stopped: { id: 'startWsl', label: 'Start WSL and check' },
  notInstalled: { id: 'installDaemon', label: 'Install daemon' },
};

const UPDATE_DAEMON: PanelView['actions'][number] = { id: 'installDaemon', label: 'Update daemon' };

/** PLAN_windows_time_guard.md D7: offered while the newest status carries the daemon's verdict that Windows' clock needs it. */
const WINDOWS_TIME: PanelView['actions'][number] = { id: 'startWindowsTime', label: 'Start Windows Time' };

function statusBody(status: VerbOutcome | undefined): unknown {
  return status?.kind === 'answered' && 'body' in status.answer ? status.answer.body : undefined;
}

function windowsTimeAction(snapshot: Snapshot): PanelView['actions'] {
  return windowsTimeNeedsFix(statusBody(snapshot.status)) ? [WINDOWS_TIME] : [];
}

/** The buttons that repair something now; none when nothing needs the person. */
export function repairActions(snapshot: Snapshot, reminders: readonly Reminder[]): PanelView['actions'] {
  const update = reminders.some((r) => r.id === 'oldDaemon') ? [UPDATE_DAEMON] : [];
  const first = snapshot.status === undefined ? undefined : FIRST_ACTION[snapshot.status.kind];

  return [...(first === undefined ? [] : [first]), ...update, ...windowsTimeAction(snapshot)];
}

const REFRESH: PanelView['actions'][number] = { id: 'refresh', label: 'Refresh' };

function actions(snapshot: Snapshot, reminders: readonly Reminder[]): PanelView['actions'] {
  return [...repairActions(snapshot, reminders), REFRESH, { id: 'openSettings', label: 'Settings' }];
}

/** The controls before the host has derived any (the page greys every cleanup button). */
export const NO_CLEANUP: CleanupControls = { enabled: false, state: '', stateLevel: 'none', reason: 'checking…', rows: [], fullCheck: false, stop: undefined, stopText: '', results: [], dockerAfter: '' };

/** The guard's line before the host has read Task Scheduler. */
const NO_GUARD: GuardView = { line: 'Windows Time guard: checking…', level: 'none', buttons: [], engine: '' };

/** The GPU part before the host has read Windows (or off Windows): nothing to show. */
export const NO_GPU: GpuView = { alerts: [], line: '' };

/** The daemon-side hosts' parts: the cleanup controls (E6.S3) and the Windows Time guard's view, each its "not derived yet" value until given. */
function hostParts(cleanup: CleanupControls = NO_CLEANUP, guard: GuardView = NO_GUARD): Pick<PanelView, 'cleanup' | 'windowsTimeGuard'> {
  return { cleanup, windowsTimeGuard: guard };
}

/** The archive host's controls (E10.S1) and the GPU host's view (PLAN_gpu_health.md), each its "not read yet" value until given. */
function sideParts(archive: ArchiveControls = NO_ARCHIVE, gpu: GpuView = NO_GPU): Pick<PanelView, 'archive' | 'gpu'> {
  return { archive, gpu };
}

/** `cleanup` is the host's derivation (`cleanup/cleanupView.ts`) — this module reads nothing of the root paths; `guard` is the
 * Windows Time guard host's (`windowsTime/guardHost.ts`); `archive` the archive host's (`archive/archiveHost.ts`, E10.S1); `gpu` the
 * GPU host's (`gpu/gpuHost.ts`, PLAN_gpu_health.md); `relays` the cleanup host's relays part (S7b.2b). Each absent one is its "not yet" value. */
export function buildPanelView(snapshot: Snapshot, cleanup?: CleanupControls, guard?: GuardView, archive?: ArchiveControls, gpu?: GpuView, relays?: RelaysControls, windowsDaemon?: WindowsDaemonView, windowsTasks?: WindowsTasksView, reminders: readonly Reminder[] = []): PanelView {
  return { heading: `AI OS Care${distroOf(snapshot)}`, ...statusNotice(snapshot), reminders, actions: actions(snapshot, reminders), sections: sections(snapshot), ...hostParts(cleanup, guard), ...sideParts(archive, gpu), relays: relaysOr(relays), windowsDaemon: windowsDaemon ?? NO_WINDOWS_DAEMON, windowsTasks: windowsTasks ?? NO_WINDOWS_TASKS };
}

/** S7b.2b: the relays' part, or none (a caller that derives no relays — the tests of other parts). */
function relaysOr(relays: RelaysControls | undefined): RelaysControls {
  return relays === undefined ? NO_RELAYS : relays;
}

/** Rows about Windows' side of WSL: a server has none of them. */
const WSL_ROWS: ReadonlySet<string> = new Set(['disk.volumes', 'disk.vhdx', 'holders.mnt']);

/** The rows that a server's `status` and `preview` answer; its `doctor` is asked on the Machines page. Their section ids are their own, so the page hangs no button of this WSL on them. */
function serverSections(snapshot: Snapshot): ViewSection[] {
  const rows = FIELD_MAP.filter((f) => !isArriving(f) && f.verb !== 'doctor' && !WSL_ROWS.has(f.id));

  return SECTIONS.map(({ id, title }) => ({ id: `server-${id}`, title, rows: rows.filter((f) => f.section === id).map((f) => rowFor(f, snapshot)) })).filter((s) => s.rows.length > 0);
}

/** The *Now* page of a server: `first`, then its rows. */
export function buildServerPage(name: string, notice: Notice, snapshot: Snapshot, first: readonly ViewSection[]): PanelView {
  return {
    heading: `AI OS Care — ${name}`, ...notice, reminders: [], actions: [REFRESH], sections: snapshot.status?.kind === 'answered' ? [...first, ...serverSections(snapshot)] : [],
    ...hostParts(NO_CLEANUP, { ...NO_GUARD, line: '' }), ...sideParts(), relays: NO_RELAYS, windowsDaemon: NO_WINDOWS_DAEMON, windowsTasks: NO_WINDOWS_TASKS,
  };
}
