import assert from 'node:assert/strict';

import type { VerbOutcome } from '../client/outcome';
import { buildPanelView } from '../panel/viewModel';
import { machinesOf } from '../servers/machines';
import { figuresOf } from '../side/figures';
import { OutcomeStore, type Snapshot } from '../state/outcomeStore';
import { barOf } from '../statusBar/statusBarModel';
import { answered, failed, headBody, windowsBody, type Body } from './support/outcomes';
import { critical } from './support/suites';

/** #239: WSL reads the Windows volumes at each full check, the Windows program every few minutes. Every view shows the newer reading. */

const HOUR = 3600;
const NO_MARK = { text: '', level: 'none', lines: [] } as const;
const TOTALS = { day: undefined, week: undefined, month: undefined, lastCheck: undefined, wouldFreeBytes: undefined };
const STOPPED = failed('status', { kind: 'stopped', distro: 'Ubuntu' });

type Entry = Record<string, unknown>;

/** `body` with its volumes read `age` seconds before the answer. D: is set to `level`, or to "not read". */
function read(body: Body, age: number, level?: 'ok' | 'critical' | 'unread'): VerbOutcome {
  const verdict = (body.verdicts as Entry[]).find((v) => v.id === 'disk.volumeFree') ?? assert.fail();
  const d = ((body.disk as Entry).lettered as Entry[]).find((v) => v.letter === 'D') ?? assert.fail();
  verdict.basis = { ...(verdict.basis as Entry), ageSeconds: age };
  if (level === 'unread') {
    Object.assign(d, { level: 'unknown', judgedBy: 'not judged: its free space was not read', freeBytes: undefined, freePercent: undefined });
    Object.assign(verdict, { level: 'unknown', value: 'D: free not read — unknown; C: 400.0 GiB free (42.0 %) — ok' });
  } else if (level !== undefined) {
    d.level = level;
    Object.assign(verdict, { level, value: `D: 9.0 GiB free (5.0 %) — ${level}; C: 400.0 GiB free (42.0 %) — ok` });
  }

  return answered('status', body);
}

/** What the two sides answered, each at its own minute of the extension's clock. */
function snapshotOf(wsl: VerbOutcome, windows: VerbOutcome, at: { readonly wsl: number; readonly windows: number } = { wsl: 0, windows: 0 }): Snapshot {
  let now = 0;
  const store = new OutcomeStore(() => now);
  now = at.wsl * 60_000;
  store.set('status', wsl);
  now = at.windows * 60_000;
  store.setWindowsStatus(windows);

  return store.snapshot();
}

/** The volumes in every place that shows them. */
function shown(snapshot: Snapshot): { bar: string; level: string; row: string; line: string | undefined; side: string | undefined } {
  const bar = barOf(snapshot, NO_MARK, NO_MARK);
  const rows = buildPanelView(snapshot).sections.flatMap((section) => section.rows);
  const [row, all] = ['disk.volumes', 'health.verdicts'].map((id) => rows.find((r) => r.id === id) ?? assert.fail(id));
  const { status } = snapshot;
  const answer = status?.kind === 'answered' && status.answer.verb === 'status' ? status.answer : undefined;

  return {
    bar: bar.text.split(' · ').filter((part) => part.endsWith('low space')).join(), level: bar.level, row: row?.value ?? '',
    line: all?.items.find(([id]) => id === 'disk.volumeFree')?.join(' | '), side: figuresOf(answer, snapshot, TOTALS, false).find((f) => f.id === 'volumes')?.value,
  };
}

critical('the newer of the two readings is in every view, whichever side made it', () => {
  const windows = shown(snapshotOf(read(headBody('status'), 4 * HOUR, 'ok'), read(windowsBody(), 120)));
  assert.deepEqual([windows.bar, windows.level, windows.side], ['D: low space', 'critical', 'D: 5.0 GiB free (2.6 %) — critical; E: free not read — unknown']);
  assert.match(windows.row, /^D: 5\.0 GiB free .* measured by a sample, 2 min ago/);
  assert.match(windows.line ?? '', /^disk\.volumeFree \| critical \| D: 5\.0 GiB free .* \| a sample, 2 min ago$/);

  const wsl = shown(snapshotOf(read(headBody('status'), 60, 'ok'), read(windowsBody(), 120)));
  assert.deepEqual([wsl.bar, wsl.side], ['', 'D: 9.0 GiB free (5.0 %)'], 'the full check is newer, and D: has space again');
  assert.match(wsl.row, /measured by the full run, 1 min ago/);
  assert.match(wsl.line ?? '', /\| ok \|.*the full run, 1 min ago$/);

  const level = (snapshot: Snapshot): string | undefined => machinesOf(snapshot, [], 0)[0]?.level;
  const calm = (age: number): VerbOutcome => { const body = headBody('status'); (body.verdicts as Entry[]).forEach((v) => { v.level = 'ok'; }); return read(body, age); };
  assert.deepEqual([level(snapshotOf(calm(4 * HOUR), read(windowsBody(), 120))), level(snapshotOf(calm(60), read(windowsBody(), 120)))], ['critical', 'ok'], 'the switch between the machines agrees');
});

critical('an answer that waited in the extension is older than its age says', () => {
  const late = snapshotOf(read(headBody('status'), 600, 'ok'), read(windowsBody(), 120), { wsl: 60, windows: 0 });
  assert.equal(shown(late).bar, '', 'Windows read D: 62 minutes ago, WSL 10 minutes ago');
});

critical('a reading that failed takes no warning of the other side away', () => {
  const full = (): VerbOutcome => read(headBody('status'), 4 * HOUR, 'critical');
  const unreadTable = windowsBody();
  delete (unreadTable.disk as Entry).lettered;
  Object.assign((unreadTable.verdicts as Entry[]).find((v) => v.id === 'disk.volumeFree') ?? {}, { level: 'unknown', value: '' });
  const failures = { exe: failed('status', { kind: 'timedOut', timeoutMs: 1 }), table: answered('status', unreadTable), drive: read(windowsBody(), 120, 'unread') };
  for (const [name, windows] of Object.entries(failures)) {
    const view = shown(snapshotOf(full(), windows));
    assert.deepEqual([view.bar, view.level], ['D: low space', 'critical'], name);
    assert.match(view.row, /the full run, 4\.0 h ago/, `${name}: it says how old that reading is`);
  }
  assert.equal(shown(snapshotOf(read(headBody('status'), 0, 'unread'), read(windowsBody(), 120))).bar, 'D: low space', 'nor does WSL take away what Windows found');
  assert.equal(shown(snapshotOf(full(), read(windowsBody(), 120, 'ok'))).bar, '', 'a volume that was read and has space ends the warning');
});

critical('with WSL stopped the bar, the panel and the side panel still show the volume that Windows found full', () => {
  const view = shown(snapshotOf(STOPPED, read(windowsBody(), 120)));
  assert.deepEqual([view.bar, view.level, view.side], ['D: low space', 'critical', 'D: 5.0 GiB free (2.6 %) — critical; E: free not read — unknown']);
  assert.match(view.row, /^D: 5\.0 GiB free/);
  const snapshot = snapshotOf(STOPPED, read(windowsBody(), 120));
  assert.deepEqual([figuresOf(undefined, snapshot, TOTALS, false).map((f) => f.id), figuresOf(undefined, snapshot, TOTALS, true)], [['volumes'], []], 'the one figure that is known, and never on a server');
});
