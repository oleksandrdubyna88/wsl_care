import assert from 'node:assert/strict';

import type { VerbOutcome } from '../client/outcome';
import { buildPanelView } from '../panel/viewModel';
import type { PanelView, ViewRow } from '../panel/view';
import { machinesOf } from '../servers/machines';
import { figuresOf, figuresOfThisPc } from '../side/figures';
import { LastAnswers } from '../side/lastAnswers';
import { OutcomeStore, type Snapshot } from '../state/outcomeStore';
import { barOf, type BarView } from '../statusBar/statusBarModel';
import { answered, commitRead, failed, headBody, volumesRead as read, windowsBody, type Body, type Entry } from './support/outcomes';
import { critical } from './support/suites';

/** #239: WSL reads the Windows volumes at each full check, the Windows program every few minutes. Every view shows the newer reading. */

const HOUR = 3600;
const NO_MARK = { text: '', level: 'none', lines: [] } as const;
const TOTALS = { day: undefined, week: undefined, month: undefined, lastCheck: undefined, wouldFreeBytes: undefined };
const STOPPED = failed('status', { kind: 'stopped', distro: 'Ubuntu' });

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
function shown(snapshot: Snapshot): { bar: string; level: string; row: string; line: string | undefined; side: string | undefined; machine: string | undefined } {
  const bar = barOf(snapshot, NO_MARK, NO_MARK);
  const rows = buildPanelView(snapshot).sections.flatMap((section) => section.rows);
  const [row, all] = ['disk.volumes', 'health.verdicts'].map((id) => rows.find((r) => r.id === id) ?? assert.fail(id));
  const answers = new LastAnswers(snapshot, 0);
  const [newest, { last, failure }] = [answers.newestReadings(snapshot), answers.reading()];
  const figures = figuresOfThisPc({ server: false, status: last?.answer, preview: undefined, totals: TOTALS, newest, failed: failure !== '' });

  return {
    bar: bar.text.split(' · ').filter((part) => part.endsWith('low space')).join(), level: bar.level, row: row?.value ?? '',
    line: all?.items.find(([id]) => id === 'disk.volumeFree')?.join(' | '), side: figures.find((f) => f.id === 'volumes')?.value,
    machine: machinesOf(answers.reading(), newest, [], 0)[0]?.level,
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

  const calm = (age: number): VerbOutcome => { const body = headBody('status'); (body.verdicts as Entry[]).forEach((v) => { v.level = 'ok'; }); return read(body, age); };
  assert.deepEqual([calm(4 * HOUR), calm(60)].map((status) => shown(snapshotOf(status, read(windowsBody(), 120))).machine), ['critical', 'ok'], 'the list of the machines agrees');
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
  assert.deepEqual([view.bar, view.level, view.side, view.machine], ['D: low space', 'critical', 'D: 5.0 GiB free (2.6 %) — critical; E: free not read — unknown', 'none']);
  assert.match(view.row, /^D: 5\.0 GiB free/);
});

// ---- The commit charge of Windows (#358) ----

const TIMED_OUT = failed('status', { kind: 'timedOut', timeoutMs: 1 });
const MINUTE = 60_000;

/** An answer where every other check is ok, so a level of a view is the one of the commit charge. */
function calm(body: Body): Body {
  (body.verdicts as Entry[]).forEach((v) => { v.level = 'ok'; });
  ((body.disk as Entry).lettered as Entry[]).forEach((v) => { v.level = 'ok'; });

  return body;
}

const ofWsl = (age: number, level: 'ok' | 'critical'): VerbOutcome => commitRead(calm(headBody('status')), age, level);
const ofWindows = (level: 'ok' | 'warn' | 'critical' | 'unknown'): VerbOutcome => commitRead(calm(windowsBody()), 0, level);

/** One store and the minutes of its clock: what each side answers at each poll. */
class Polls {
  private now = 0;
  readonly store = new OutcomeStore(() => this.now);

  poll(afterMinutes: number, status: VerbOutcome, windows: VerbOutcome): this {
    this.now += afterMinutes * MINUTE;
    this.store.set('status', status);
    this.store.setWindowsStatus(windows);

    return this;
  }
}

interface CommitViews {
  readonly row: ViewRow;
  readonly line: string | undefined;
  readonly bar: BarView;
  readonly others: string | undefined;
  readonly machine: string | undefined;
}

function rowsOf(view: PanelView): readonly ViewRow[] {
  return view.sections.flatMap((section) => section.rows);
}

/** The commit charge in every place that shows it. */
function commitIn(snapshot: Snapshot): CommitViews {
  const rows = rowsOf(buildPanelView(snapshot));
  const answers = new LastAnswers(snapshot, 0);
  const [newest, { last, failure }] = [answers.newestReadings(snapshot), answers.reading()];
  const figures = figuresOf({ server: false, status: last?.answer, preview: undefined, totals: TOTALS, newest, failed: failure !== '' });

  return {
    row: rows.find(({ id }) => id === 'memory.windows') ?? assert.fail(), line: rows.find(({ id }) => id === 'health.verdicts')?.items.find(([id]) => id === 'host.commit')?.join(' | '),
    bar: barOf(snapshot, NO_MARK, NO_MARK), others: figures.find(({ id }) => id === 'others')?.value, machine: machinesOf(answers.reading(), newest, [], 0)[0]?.level,
  };
}

critical('a commit charge that becomes critical between two full checks is in every view at the next poll, one time', () => {
  const polls = new Polls().poll(0, ofWsl(2 * HOUR, 'ok'), ofWindows('ok'));
  const before = commitIn(polls.store.snapshot());
  assert.deepEqual([before.row.level, before.bar.level, before.others, before.machine], ['ok', 'none', 'none', 'ok']);

  const { row, line, bar, others, machine } = commitIn(polls.poll(2, ofWsl(2 * HOUR + 120, 'ok'), ofWindows('critical')).store.snapshot());
  assert.deepEqual([row.level, bar.level, others, machine], ['critical', 'critical', '1: host.commit', 'critical']);
  assert.match(row.value, /^76\.0 of 80\.0 GiB = 95\.0 % — measured by this sample/);
  assert.match(line ?? '', /^host\.commit \| critical \| 76\.0 of 80\.0 GiB = 95\.0 % .* this sample$/);
  assert.equal(bar.tooltip.split('\n').filter((text) => text.includes('host.commit')).join(), 'host.commit: critical — 76.0 of 80.0 GiB = 95.0 %');

  const over = commitIn(polls.poll(2, ofWsl(2 * HOUR + 240, 'critical'), ofWindows('ok')).store.snapshot());
  assert.deepEqual([over.row.level, over.bar.level, over.others, over.machine], ['ok', 'none', 'none', 'ok'], 'an old critical of the full check is over when Windows says so');
});

critical('a newer full check counts, and of two equally old readings the one of Windows', () => {
  const full = new Polls().poll(0, STOPPED, ofWindows('ok')).poll(5, ofWsl(60, 'critical'), TIMED_OUT);
  assert.match(commitIn(full.store.snapshot()).row.value, /^76\.0 .* the full run, 1 min ago/);
  assert.equal(commitIn(new Polls().poll(0, ofWsl(0, 'critical'), ofWindows('ok')).store.snapshot()).row.level, 'ok');
});

critical('with WSL stopped the commit charge of Windows still shows, and a good one does not speak for the checks that nobody read', () => {
  const bad = commitIn(new Polls().poll(0, STOPPED, ofWindows('critical')).store.snapshot());
  assert.match(bad.row.value, /^76\.0 of 80\.0 GiB = 95\.0 %/);
  assert.deepEqual([bad.bar.text, bad.bar.level, bad.others], ['WSL stopped · Windows: low memory', 'critical', '1: host.commit']);
  assert.equal(bad.bar.tooltip.split('\n')[0], 'host.commit: critical — 76.0 of 80.0 GiB = 95.0 %, read under a minute ago by the latest sample');
  assert.equal(commitIn(new Polls().poll(0, STOPPED, ofWindows('warn')).store.snapshot()).bar.level, 'warn');

  const good = commitIn(new Polls().poll(0, STOPPED, ofWindows('ok')).store.snapshot());
  assert.match(good.row.value, /^50\.0 of 80\.0 GiB = 62\.5 %/);
  assert.deepEqual([good.bar.text, good.bar.level, good.others], ['WSL stopped', 'none', 'not read']);
});

critical('reads of Windows that fail do not bring the older figure of the full check back, and the kept figure says its age', () => {
  for (const [name, failure] of Object.entries({ 'no answer': TIMED_OUT, 'an answer without the figure': ofWindows('unknown') })) {
    const polls = new Polls().poll(0, ofWsl(4 * HOUR, 'critical'), ofWindows('ok'));
    for (const minutes of [2, 4, 6]) {
      const { row, line, bar, others, machine } = commitIn(polls.poll(2, ofWsl(4 * HOUR + minutes * 60, 'critical'), failure).store.snapshot());
      assert.deepEqual([row.level, bar.level, others, machine], ['ok', 'none', 'none', 'ok'], name);
      assert.match(row.value, new RegExp(`^50\\.0 .* a sample, ${minutes} min ago`), name);
      assert.match(line ?? '', new RegExp(`a sample, ${minutes} min ago$`), name);
    }
    polls.store.clear();
    assert.equal(commitIn(polls.store.snapshot()).row.level, 'ok', 'another distribution is on the same Windows');
  }
  const never = commitIn(new Polls().poll(0, ofWsl(4 * HOUR, 'critical'), TIMED_OUT).store.snapshot());
  assert.match(never.row.value, /^76\.0 .* the full run, 4\.0 h ago/, 'without any figure of Windows the one of the full check stays, with its age');
});

critical('a daemon that is too old for verdicts says so, and the commit charge of Windows is a mark', () => {
  const old = headBody('status');
  delete old.verdicts;
  const { bar } = commitIn(new Polls().poll(0, answered('status', old), ofWindows('critical')).store.snapshot());
  assert.match(bar.text, / · Windows: low memory/);
  assert.match(bar.tooltip, /^host\.commit: critical[^]*This daemon reports no verdicts/);
});
