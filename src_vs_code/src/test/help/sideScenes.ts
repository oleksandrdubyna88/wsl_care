import type { CleanupControls, GpuView } from '../../panel/view';
import { gpuView, withEngineLine } from '../../gpu/gpuState';
import { firstModal } from '../../cleanup/modalText';
import type { HeldPreview } from '../../root/rootOutcome';
import { switchView, withWindows, type LogsTab, type SwitchView } from '../../servers/switchView';
import type { Machine } from '../../servers/machines';
import { buildSideView, type SideInput } from '../../side/sideViewModel';
import type { Totals } from '../../side/totalsHost';
import type { Snapshot } from '../../state/outcomeStore';
import { answered, type Body } from '../support/outcomes';
import { SSH_SETTING } from './drawnScenes';
import { pageFrame, question, sideHead, type Frame, type Scene, type Show } from './stage';
import { CLEAN_ROWS, key, memoryOf, NOW, snapshot, statusOutcome, VERDICTS } from './world';
import { newestVolumes } from '../../volumes/newestVolumes';

const GB = 1e9;

export const MACHINES: readonly Machine[] = [
  { key: key('wsl'), name: 'This WSL', kind: 'this PC', level: 'warn', line: 'Read just now' },
  { key: key('ssh:web'), name: 'web', kind: 'server', level: 'warn', line: 'Read 2 min ago' },
  { key: key('ssh:build'), name: 'build', kind: 'server', level: 'ok', line: 'Read 2 min ago' },
];

const NOT_INSTALLED: SwitchView = switchView([{ key: key('wsl'), name: 'This WSL', kind: 'this PC', level: 'none', line: 'Daemon not installed. No figures yet' }], key('wsl'));

export function machinePost(chosen: string, tab?: LogsTab, machines = MACHINES): { readonly type: 'machines'; readonly view: SwitchView } {
  const view = switchView(machines, key(chosen), tab);

  return { type: 'machines', view: tab === undefined ? view : withWindows(view, false) };
}

/** The page Logs with Windows chosen: it has the view History alone. */
export function windowsPost(): { readonly type: 'machines'; readonly view: SwitchView } {
  return { type: 'machines', view: withWindows(switchView(MACHINES, key('wsl'), 'history'), true) };
}

export const NO_GPU: GpuView = { alerts: [], line: 'GPU: Example Graphics 700 — working (checked 10:12)' };

export const CONTROLS: CleanupControls = {
  enabled: true, state: '', stateLevel: 'none', reason: '', rows: CLEAN_ROWS.map(([rowId, , count, size]) => ({ rowId, label: `Clean ${rowId}`, enabled: true, note: `${count} · ${size.toFixed(1)} GB` })), fullCheck: true, stop: undefined, stopText: '', results: [],
  dockerAfter: 'Docker now: 28.9 GB reclaimable (docker system df, read at 2027-01-15 09:00 UTC)',
};

const TOTALS: Totals = {
  day: { runs: 7, cleanups: 2, freedBytes: 3.9 * GB }, week: { runs: 44, cleanups: 9, freedBytes: 21.6 * GB }, month: { runs: 186, cleanups: 31, freedBytes: 74.2 * GB },
  lastCheck: { startedAt: '2027-01-15T09:00:00Z', trigger: 'timer', outcome: 'completed' }, wouldFreeBytes: undefined,
};

type Parts = Partial<Omit<SideInput, 'controls' | 'totals'>> & { readonly controls?: Partial<CleanupControls>; readonly totals?: Partial<Totals>; readonly machines?: readonly Machine[] };

const NO_PROBLEM = { title: '', text: '', level: 'none', next: '' } as const;

function sidePost({ controls, totals, machines: _machines, ...parts }: Parts): unknown {
  const answers = parts.snapshot ?? snapshot();
  const input: SideInput = {
    problem: NO_PROBLEM, failed: false, old: 'no', reminders: [], actions: [], gpu: NO_GPU, server: false, snapshot: answers, shown: answers, volumes: newestVolumes(answers), wallNow: NOW,
    ...parts, controls: { ...CONTROLS, ...controls }, totals: { ...TOTALS, ...totals },
  };

  return { type: 'side', view: buildSideView(input) };
}

function side(parts: Parts, show: Show = {}, ms?: number, chosen = 'wsl'): Frame {
  return pageFrame('side', [machinePost(chosen, undefined, parts.machines), sidePost(parts)], { head: sideHead(), side: true, ...show }, ms);
}

const BUSY: Partial<CleanupControls> = { enabled: false, fullCheck: false, rows: [], reason: 'a run is in flight' };

/** The status after a full check: less swap, and a run of now. */
function measured(): Snapshot {
  const verdicts = VERDICTS.map((v) => (v.id === 'memory.available' ? { ...v, value: '46.8 %' } : v));

  return { ...snapshot(), status: statusOutcome({ ...memoryOf(46.8, 5.1), verdicts }) };
}

const VOLUMES = Array.from({ length: 9 }, (_, i) => String(i + 1).repeat(64));

const CLOCK_STOPPED: Snapshot = { ...snapshot(), status: statusOutcome({ verdicts: [{ ...VERDICTS[0], id: 'clock.timeService', level: 'warn', value: 'Stopped, StartType Manual', reason: "the Windows Time service is not running, so nothing corrects Windows' clock" }, ...VERDICTS] }) };

const PREVIEW: HeldPreview = {
  distro: 'Ubuntu', target: { kind: 'default' } as never, ids: ['A4', 'A6', 'A7'] as never, a4: { names: VOLUMES, count: VOLUMES.length, truncated: false, cap: 500 } as never, takenAtMs: NOW, productVersion: undefined,
  actions: [['A4', 'anonymous volumes no container uses, first seen unattached at least 1 day ago', 9, 2.6], ['A6', 'dangling images (no name, no tag) no container uses', 14, 5.9], ['A7', 'build cache neither in use nor shared', 61, 11.4]]
    .map(([id, what, count, size]) => ({ id: id as never, status: 'previewed', reason: '', what: String(what), available: true, count: Number(count), bytes: Number(size) * GB, items: [], details: [] })),
};

/** The same after the cleanup: Docker has little left. */
function cleaned(): Snapshot {
  const before = snapshot();
  const body = { lastCleanup: { runId: '20270115T091100Z-3188', startedAt: '2027-01-15T09:11:00+00:00', trigger: 'manual', freedBytes: 19.9 * GB, count: 84 } };

  return { ...before, status: statusOutcome(body), preview: answered('preview', { schemaVersion: 1, side: 'wsl', rows: [{ id: 'A7', action: 'A7', what: 'build cache neither in use nor shared', auto: true, available: true, count: 0, reclaimableBytes: 0 }], totals: { available: true, types: [] } }) };
}

function asked(): string {
  const { message, detail, confirm } = firstModal(PREVIEW, true);

  return question(message, detail, [confirm, 'Cancel']);
}

const GPU_OFF = withEngineLine(gpuView({ kind: 'read', atUtcMs: 1, adapters: [{ name: 'Example Graphics 700', code: 22, id: 'PCI\\VEN_1002&DEV_0000' }] } as never, undefined, undefined, () => '10:12'), 'Windows PowerShell 5.1');

const WEB_VALUES: Readonly<Record<string, Body>> = {
  'memory.available': { value: '22.0 %', level: 'warn' }, 'memory.swap': { value: '1.20 GiB', level: 'ok' }, 'disk.root': { value: '71.3 %' },
};

const WEB: Parts = { server: true, snapshot: { ...snapshot(), status: statusOutcome({ verdicts: VERDICTS.map((v) => ({ ...v, ...WEB_VALUES[String(v.id)] })) }) }, controls: { ...CONTROLS, rows: CONTROLS.rows.slice(3, 6) } };

const FEW = { runs: 1, cleanups: 0, freedBytes: 0 };
const FIRST_DAY: Partial<Totals> = { day: FEW, week: FEW, month: FEW, lastCheck: { startedAt: '2027-01-15T09:10:00Z', trigger: 'manual', outcome: 'completed' } };

export const SIDE_FRAMES = {
  missing: pageFrame('side', [{ type: 'machines', view: NOT_INSTALLED }, sidePost({
    problem: { title: 'Daemon not installed', text: 'The wsl-care daemon is not installed in "Ubuntu" (/opt/wsl-care/bin/wsl-care is missing).', level: 'critical', next: '' }, failed: true, actions: [{ id: 'installDaemon', label: 'Install daemon' }], controls: { ...BUSY, reason: 'daemon not installed' }, gpu: { alerts: [], line: '' },
    snapshot: { status: { kind: 'notInstalled', distro: 'Ubuntu' } as never, preview: undefined, doctor: undefined, checking: false },
    totals: { day: 'notRead', week: 'notRead', month: 'notRead', lastCheck: 'notRead' },
  })], { head: sideHead(), side: true, lit: ['button[data-action="installDaemon"]'] }, 2600),
  /** The same panel a day after the installation: the numbers are small. */
  filled: side({ totals: FIRST_DAY, machines: MACHINES.slice(0, 1), snapshot: { ...snapshot(), status: statusOutcome({ lastCleanup: { available: false } }) } }, {}, 3600),
};

export const SIDE_SCENES: readonly Scene[] = [
  { name: 'panel', width: 430, frames: [side({})] },
  {
    name: 'check', width: 430, frames: [
      side({}, { lit: ['button[data-full-check]'] }, 2000),
      side({ controls: { ...BUSY, state: 'Checking… the full check' } }, {}, 2200),
      side({ snapshot: measured(), totals: { lastCheck: { startedAt: '2027-01-15T09:11:30Z', trigger: 'manual', outcome: 'completed' }, day: { runs: 8, cleanups: 2, freedBytes: 3.9 * GB } } }, { lit: ['tr[data-row="lastCheck"]'] }, 3600),
    ],
  },
  {
    name: 'clean', width: 430, frames: [
      side({}, { lit: ['button[data-clean]'] }, 2000),
      side({}, { over: asked() }, 4600),
      side({ controls: { ...BUSY, state: 'Cleaning… A7' } }, {}, 2000),
      side({
        snapshot: cleaned(), totals: { day: { runs: 8, cleanups: 3, freedBytes: 23.8 * GB }, week: { runs: 45, cleanups: 10, freedBytes: 41.5 * GB }, month: { runs: 187, cleanups: 32, freedBytes: 94.1 * GB } },
        controls: { rows: [], results: [{ sentence: 'Run 20270115T091100Z-3188 (A4, A6, A7) is done: freed 19.9 GB, 84 objects removed.', level: 'ok' }] },
      }, {}, 3800),
    ],
  },
  { name: 'clean-stuck', width: 430, frames: [side({ totals: { lastCheck: { startedAt: '2027-01-15T08:00:00Z', trigger: 'timer', outcome: 'completed' } }, controls: { ...BUSY, reason: 'a run is wedged', state: 'Wedged: run 20270115T083000Z-3050 (A7) — run 20270115T083000Z-3050 is wedged: pid 3050 is alive and beating but made no step for 24 min (A7); nothing was killed - stop it (act --stop), then run again', stateLevel: 'critical', stop: { index: 0, label: 'Stop run 20270115T083000Z-3050' } } }, { lit: ['button[data-stop]'] })] },
  { name: 'gpu', width: 430, frames: [side({ gpu: GPU_OFF }, { press: ['button[data-alert-line]'], lit: ['button[data-gpu-action]'], without: ['section[data-section="cleanup"]', 'section[data-section="thisPc"]'] })] },
  { name: 'windows-time', width: 430, frames: [side({ snapshot: CLOCK_STOPPED, actions: [{ id: 'startWindowsTime', label: 'Start Windows Time' }] }, { lit: ['button[data-action="startWindowsTime"]'], without: ['section[data-section="cleanup"]', 'section[data-section="thisPc"]'] })] },
  { name: 'servers', width: 430, frames: [side(WEB, { head: `${SSH_SETTING}<div style="height:18px"></div>${sideHead()}`, lit: ['button[data-machine="ssh:web"]'] }, undefined, 'ssh:web')] },
];
