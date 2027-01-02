import { buildLogsView } from '../../logsPage/logsViewModel';
import type { ReadState } from '../../logsPage/logsView';
import { retainedDays, windowOf, type DayPeriod } from '../../logsPage/period';
import { machinePost, windowsPost } from './sideScenes';
import { pageFrame, tabHead, type Frame, type Scene } from './stage';
import { NOW } from './world';

/** The page Logs, view History: invented runs of a week, laid out by the page's own view model. */

interface Cleanup {
  readonly at: string;
  readonly trigger: 'timer' | 'manual' | 'cli';
  readonly actions: readonly (readonly [id: string, count: number, gigabytes: number])[];
}

const CLEANUPS: readonly Cleanup[] = [
  { at: '2027-01-15T07:00', trigger: 'manual', actions: [['A4', 2, 3.4]] },
  { at: '2027-01-15T05:00', trigger: 'timer', actions: [['A7', 9, 0.5]] },
  { at: '2027-01-14T05:00', trigger: 'timer', actions: [['A7', 40, 6.2]] },
  { at: '2027-01-13T09:00', trigger: 'timer', actions: [['A6', 11, 1.5], ['A7', 22, 3.6]] },
  { at: '2027-01-12T15:20', trigger: 'manual', actions: [['A5', 3, 0.6]] },
  { at: '2027-01-12T01:00', trigger: 'timer', actions: [['A10', 5, 1.0]] },
  { at: '2027-01-11T05:00', trigger: 'timer', actions: [['A7', 31, 2.7]] },
  { at: '2027-01-10T13:00', trigger: 'timer', actions: [['A4', 4, 1.1]] },
  { at: '2027-01-09T21:00', trigger: 'timer', actions: [['A6', 6, 1.0]] },
];

const HOUR = 3_600_000;
const NEWEST_RUN = Date.parse('2027-01-15T09:00:00Z');

/** Every 4 hours the timer, and between them the cleanups of a person. */
const RUNS: readonly Cleanup[] = [
  ...Array.from({ length: 42 }, (_, i) => new Date(NEWEST_RUN - i * 4 * HOUR).toISOString().slice(0, 16)).map((at) => CLEANUPS.find((c) => c.at === at) ?? { at, trigger: 'timer' as const, actions: [] }),
  ...CLEANUPS.filter(({ trigger }) => trigger === 'manual'),
].sort((a, b) => b.at.localeCompare(a.at));

const sum = (all: readonly number[]): number => all.reduce((a, b) => a + b, 0);
const bytes = (gigabytes: number): number => Math.round(gigabytes * 1e9);

function logsBody(runs: readonly Cleanup[]): ReadState {
  const all = runs.flatMap((run) => run.actions);
  const withCleanup = runs.filter((run) => run.actions.length > 0).length;
  const [timer, manual, cli] = (['timer', 'manual', 'cli'] as const).map((trigger) => runs.filter((run) => run.trigger === trigger).length);
  const perAction = [...new Set(all.map(([id]) => id))].sort().map((id) => {
    const own = all.filter(([other]) => other === id);
    return { id, runs: own.length, count: sum(own.map(([, count]) => count)), freedBytes: bytes(sum(own.map(([, , size]) => size))), dryRuns: 0, wouldFreeBytes: 0, failed: 0 };
  });

  return {
    kind: 'answered', body: {
      freedBytes: bytes(sum(all.map(([, , size]) => size))), objectsRemoved: sum(all.map(([, count]) => count)), perAction, unparseableLines: 0, detailsNotRead: withCleanup, metrics: [],
      runs: { total: runs.length, withCleanup, withoutCleanup: runs.length - withCleanup, dryRun: 0, timer, manual, cli, failed: 0, interrupted: 0, wouldFreeBytes: 0 },
    },
  };
}

function runsBody(runs: readonly Cleanup[]): ReadState {
  const line = ({ at, trigger, actions }: Cleanup): unknown => ({
    startedAt: `${at}:00Z`, trigger, dryRun: false, outcome: 'completed', freedBytes: bytes(sum(actions.map(([, , size]) => size))), actions: actions.map(([id, count]) => ({ id, status: 'ran', count })),
  });

  return { kind: 'answered', body: { count: runs.length, runs: runs.map(line) } as never };
}

const VOLUMES: readonly (readonly [string, number])[] = [['3f'.repeat(32), 2.1], ['a8'.repeat(32), 1.3]];

/** What the daemon recorded for the run that a person started. */
const SHOWN: ReadState = {
  kind: 'answered', body: {
    runId: '20270115T070000Z-2911', state: 'completed', detailState: 'present', detail: {
      notes: [], actions: [{
        id: 'A4', status: 'ran', reason: 'ran', run: {
          removed: VOLUMES.map(([name, size]) => ({ kind: 'volume', name, bytes: bytes(size), note: '' })), notRemoved: [],
          commands: [{ display: `docker volume rm ${VOLUMES.map(([name]) => name).join(' ')}`, outcome: 'completed', exit: 0, detail: '' }],
        },
      }],
    },
  } as never,
};

/** A long page is cut in the picture: these blocks are left out, and the run list ends after its first rows. */
const CUT = ['section[data-block="extremes"]', 'section[data-block="trend"]', 'table[data-table="runList"] > tbody > tr:nth-child(n+8)'];

function frame(period: DayPeriod, { open, without, ms }: { readonly open?: number; readonly without?: readonly string[]; readonly ms: number }): Frame {
  const window = windowOf(period, NOW);
  const runs = RUNS.filter(({ at }) => `${at}:00Z` >= window.from && `${at}:00Z` < window.to);
  const view = buildLogsView({
    period, window, retained: retainedDays(NOW), retentionDays: 90, logs: logsBody(runs), runs: runsBody(runs), show: { kind: 'idle' }, details: new Map(open === undefined ? [] : [[open, SHOWN]]),
    thisRunReason: '', origin: 'From the machine itself.', windows: false, notice: '', noticeLevel: 'none',
  });

  return pageFrame('logs', [machinePost('wsl', 'history'), { type: 'history', view }], { head: tabHead('AI OS Care — Logs'), without: [...CUT, ...(without ?? [])] }, ms);
}

const WEEK: DayPeriod = { kind: 'range', from: '2027-01-09', to: '2027-01-15' };
const ONLY_LIST = ['section[data-block="totals"]', 'section[data-block="runs"]'];

// ---- Windows ----

const CLEANED: readonly Cleanup[] = [{ at: '2027-01-14T16:20', trigger: 'cli', actions: [['A23', 3, 4.1]] }];
const FOLDERS: readonly (readonly [string, number])[] = [['stage-shop-4410', 2.6], ['mindex-shop', 1.2], ['git-commit-20270102', 0.3]];

/** What the daemon recorded for the cleanup of TEMP that a person started. */
const TEMP_RUN: ReadState = {
  kind: 'answered', body: {
    runId: '20270114T162000Z-5120', state: 'completed', detailState: 'present', detail: {
      notes: [], actions: [{
        id: 'A23', status: 'ran', reason: 'ran', run: {
          removed: FOLDERS.map(([name, size]) => ({ kind: 'folder', name: `C:\\Users\\user\\AppData\\Local\\Temp\\${name}`, bytes: bytes(size), note: '' })), notRemoved: [], commands: [],
        },
      }],
    },
  } as never,
};

function windowsFrame(): Frame {
  const view = buildLogsView({
    period: WEEK, window: windowOf(WEEK, NOW), retained: retainedDays(NOW), retentionDays: 90, logs: logsBody(CLEANED), runs: runsBody(CLEANED), show: { kind: 'idle' }, details: new Map([[0, TEMP_RUN]]),
    thisRunReason: '', origin: 'From the machine itself.', windows: true, notice: '', noticeLevel: 'none',
  });

  return pageFrame('logs', [windowsPost(), { type: 'history', view }], { head: tabHead('AI OS Care — Logs'), lit: ['button[data-machine="windows"]'], without: ['section[data-block="runs"]', 'section[data-block="extremes"]', 'section[data-block="trend"]'] });
}

export const HISTORY_SCENES: readonly Scene[] = [
  { name: 'logs-windows', width: 900, frames: [windowsFrame()] },
  { name: 'logs-history', width: 900, frames: [frame({ kind: 'today' }, { ms: 3000 }), frame(WEEK, { ms: 3000 }), frame(WEEK, { ms: 4600, open: RUNS.findIndex(({ trigger }) => trigger === 'manual'), without: ONLY_LIST })] },
];
