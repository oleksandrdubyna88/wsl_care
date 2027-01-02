import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import type { ReadOutcome, VerbOutcome } from '../../client/outcome';
import type { HistoryRead } from '../../client/verbs';
import { WslCareClient } from '../../client/WslCareClient';
import { LogsController } from '../../logsPage/logsController';
import type { LogsView } from '../../logsPage/logsView';
import { RecordedHistory } from '../../logsPage/recordedHistory';
import { windowsHistoryOf } from '../../logsPage/windowsSide';
import type { ProcessRequest, ProcessResult } from '../../process/runner';
import { MachineChoice } from '../../servers/machineChoice';
import { THIS_WSL, WSL_NAME } from '../../servers/machines';
import { parseSwitchMessage, switchView, type SwitchView } from '../../servers/switchView';
import { DEFAULT_TARGET } from '../../wsl/distroTarget';
import type { Body } from '../support/body';
import { fakeWorld, TEST_ENV, UBUNTU_RUNNING } from '../support/fakeWorld';
import { MapStore } from '../support/memento';
import { answered, headBody } from '../support/outcomes';
import { Element, runPageScript } from '../support/pageHarness';
import { EXTENSION_ROOT, goldenFile } from '../support/paths';
import { critical } from '../support/suites';
import { EXTENSION, exited, windowsClient } from '../support/windowsTasks';

/** The side of Windows on the Logs page: the real Windows client over a runner that starts nothing, and the page's own host behind the switch. */

const BUNDLED_EXE = `${EXTENSION.fsPath}\\bin\\wsl-care.exe`;
const MISSING: ProcessResult = { kind: 'failedToStart', reason: 'spawn wsl-care.exe ENOENT' };
const NOW = Date.parse('2026-10-05T09:00:00Z');
const WSL_RUN = '20261005T080000Z-4242';
const WINDOWS_RUN = '20261005T070000Z-77';

const SHOWN = goldenFile('runs-show-temp.json');
const LINE: Body = { ...(SHOWN.run as Body), runId: WINDOWS_RUN };
/** The daemon lists its figures also when no run has one. */
const NO_FIGURES = (goldenFile('logs-local-day.json').metrics as readonly Body[]).map(({ name, unit }) => ({ name, unit, samples: 0 }));

function windowsLogs(runs: number, over: Body = {}): Body {
  const totals = { total: runs, withCleanup: runs, withoutCleanup: 0, dryRun: 0, wouldFreeBytes: 0, timer: 0, manual: 0, cli: runs, failed: 0, interrupted: 0 };
  const most = { runId: WINDOWS_RUN, startedAt: '2026-10-05T07:00:00+00:00', freedBytes: 4_000_000_000 };

  return { schemaVersion: 1, freedBytes: 4_000_000_000 * runs, objectsRemoved: runs, perAction: [], runs: totals, metrics: NO_FIGURES, ...(runs > 0 ? { mostFreed: most, leastFreed: most } : {}), unparseableLines: 0, detailsNotRead: 0, ...over };
}

function windowsRuns(runs: readonly Body[]): Body {
  return { schemaVersion: 1, count: runs.length, runs, unparseableLines: 0 };
}

function statusWith(runId: string, over: Body = {}): VerbOutcome {
  return answered('status', { ...headBody('status'), lastCleanup: { runId, startedAt: '2026-10-05T07:00:00+00:00', trigger: 'cli', freedBytes: 1, count: 1 }, ...over });
}

const wslBody = (read: HistoryRead['read']): Body => goldenFile({ logs: 'logs-local-day.json', runs: 'runs-local-day.json', runsShow: 'runs-show-done.json' }[read]);

class Page {
  /** What the Windows program answers, by its command. */
  readonly answers: Record<string, ProcessResult> = { logs: exited(0, windowsLogs(1)), runs: exited(0, windowsRuns([LINE])), 'runs show': exited(0, { ...SHOWN, runId: WINDOWS_RUN }) };
  readonly requests: ProcessRequest[] = [];
  readonly ofWsl: HistoryRead[] = [];
  readonly durable = new MapStore();
  wsl: (request: HistoryRead) => Promise<ReadOutcome> = (request) => Promise.resolve({ kind: 'read', read: request.read, distro: 'Ubuntu', body: wslBody(request.read) });
  wslStatus: VerbOutcome = statusWith(WSL_RUN);
  readonly choice = new MachineChoice({ durable: this.durable, servers: () => [], log: assert.fail });
  readonly history = new RecordedHistory({
    collected: () => ({ machines: [], database: undefined, failure: undefined }), store: { read: () => assert.fail('nothing is collected') }, choice: this.choice,
    readMachine: (request) => { this.ofWsl.push(request); return this.wsl(request); }, status: () => this.wslStatus, wallNow: () => NOW,
    windows: windowsHistoryOf(windowsClient((request) => {
      this.requests.push(request);

      return Promise.resolve(this.answers[request.args.slice(0, request.args[1] === 'show' ? 2 : 1).join(' ')] ?? assert.fail(request.args.join(' ')));
    }), () => statusWith(WINDOWS_RUN)),
  });
  readonly controller = this.open();

  /** A page with what was kept: as after a reload of the window. */
  open(history = this.history): LogsController {
    return new LogsController({
      durable: this.durable, read: (request) => history.read(request), round: (requests) => history.round(requests), recorded: () => history.state(), machine: () => history.key(), lasting: () => history.isListed(),
      status: () => history.status(), wallNow: () => NOW, post: () => undefined,
    });
  }

  get switch(): SwitchView {
    return this.history.machines(switchView([{ key: THIS_WSL, name: WSL_NAME, kind: 'this PC', level: 'none', line: 'WSL stopped' }], THIS_WSL, 'now'));
  }

  /** A press on a row of the list, as the page sends it. */
  async press(key: string): Promise<LogsView> {
    this.history.choose(parseSwitchMessage({ type: 'machine', key }) ?? assert.fail(key));
    await this.controller.changed();

    return this.controller.view();
  }
}

const totalOf = (view: LogsView): unknown => [view.blocks[0]?.state, view.blocks[0]?.lines[0]?.value];
const notesOf = (view: LogsView, id: string): string => (id === 'runList' ? view.runList.notes : view.blocks.find((block) => block.id === id)?.notes ?? []).join('\n');

critical('with WSL stopped the Logs page still opens Windows: its totals, its runs and the objects of one run, all from the bundled exe, and nothing starts a distribution', async () => {
  const world = fakeWorld({ ...UBUNTU_RUNNING, distros: [{ name: 'Ubuntu', running: false }] });
  try {
    const client = new WslCareClient({ runner: world.runner, platform: 'win32', env: TEST_ENV, distroSetting: () => '' });
    const page = new Page();
    page.wsl = (request) => client.read(request, DEFAULT_TARGET);
    await page.controller.receive({ type: 'historyReady' });
    assert.deepEqual([page.controller.view().blocks[0]?.state, page.switch.name, page.requests], ['failed', WSL_NAME, []]);
    const view = await page.press('windows');
    assert.deepEqual([totalOf(view), view.runList.rows.map(({ cells }) => cells[3])], [['answered', '4.0 GB'], ['A23 ran (1)']]);
    await page.controller.receive({ type: 'expand', index: 0 });
    assert.match(JSON.stringify(page.controller.view().runList.rows[0]?.detail), /coai-old/);
    assert.ok(world.calls().length > 0 && world.calls().every((call) => !/(^| )-d /.test(call)), world.calls().join('\n'));
    assert.deepEqual([...new Set(page.requests.map(({ file }) => file))], [BUNDLED_EXE]);
    assert.deepEqual(page.requests.map(({ args }) => args.filter((arg) => /^[a-z]+$/.test(arg)).join(' ')), ['logs', 'runs', 'runs show']);

    const { machines, name, kind, tab, tabs, line } = page.switch;
    assert.deepEqual([machines.map((one) => `${one.name} ${one.selected}`), name, kind, tab, tabs.map(({ id }) => id)], [[`${WSL_NAME} false`, 'Windows true'], 'Windows', 'this PC', 'history', ['history']]);
    assert.match(line, /has no view Now/);
  } finally {
    world.dispose();
  }
});

critical('a row of the list draws Windows by its key, and the page has no figures of this WSL then', () => {
  const page = new Page();
  const elements = Object.fromEntries(['machines', 'machine', 'tabs', 'panel', 'logs'].map((id) => [id, new Element('MAIN')]));
  const script = runPageScript(['dist/kit/kit.js', 'media/machines.js'].map((file) => fs.readFileSync(path.join(EXTENSION_ROOT, file), 'utf8')).join('\n'), elements);
  const all = (id: string): Element => elements[id] ?? assert.fail(id);
  script.message({ type: 'machines', view: structuredClone(page.switch) });
  assert.ok(all('tabs').descendants().includes(all('panel')));
  script.click(all('machines').one('button[data-machine="windows"]'));
  page.history.choose(parseSwitchMessage(script.posted.at(-1)) ?? assert.fail('the host knows the key'));
  script.message({ type: 'machines', view: structuredClone(page.switch) });
  assert.deepEqual([all('tabs').descendants().includes(all('panel')), all('machine').one('strong[data-machine-name]').textContent], [false, 'Windows']);
  assert.deepEqual(all('machines').all('button[data-machine]').map((row) => row.attributes['aria-pressed']), ['false', 'true']);
});

critical('an empty list of Windows says that this is normal, but not when the daemon could not read all of it, and never for this WSL', async () => {
  const page = new Page();
  Object.assign(page.answers, { runs: exited(0, windowsRuns([])), logs: exited(0, windowsLogs(0)) });
  const empty = await page.press('windows');
  assert.equal(empty.runList.state, 'answered');
  assert.match(notesOf(empty, 'runList'), /^0 runs in the period\nThat is normal for Windows: only a cleanup is recorded here\. .*the page Archive/);
  for (const logs of [exited(0, windowsLogs(0, { unparseableLines: 2 })), MISSING]) {
    page.answers.logs = logs;
    await page.controller.receive({ type: 'historyRefresh' });
    assert.doesNotMatch(notesOf(page.controller.view(), 'runList'), /normal/);
  }
  page.wsl = (request) => Promise.resolve({ kind: 'read', read: request.read, distro: 'Ubuntu', body: request.read === 'runs' ? windowsRuns([]) : windowsLogs(0) });
  const own = await page.press(THIS_WSL);
  assert.deepEqual([notesOf(own, 'runList').includes('normal'), notesOf(own, 'extremes'), /full run/.test(notesOf(own, 'trend'))], [false, '', true]);
});

critical('a run of Windows has no figures of memory and swap: the page says so, and keeps what the run freed', async () => {
  const page = new Page();
  const view = await page.press('windows');
  const extremes = view.blocks.find(({ id }) => id === 'extremes');
  assert.match(extremes?.lines[0]?.value ?? '', /^4\.0 GB/);
  for (const id of ['extremes', 'trend']) {
    assert.match(notesOf(view, id), /^Runs of Windows do not record these figures/, id);
  }
  page.answers.logs = exited(0, { ...windowsLogs(1), metrics: goldenFile('logs-local-day.json').metrics });
  await page.controller.receive({ type: 'historyRefresh' });
  assert.equal(notesOf(page.controller.view(), 'extremes'), '', 'a daemon that records them is believed');
});

critical('a side that fails hides nothing of the other one', async () => {
  const page = new Page();
  Object.assign(page.answers, { runs: MISSING, logs: MISSING });
  const failed = await page.press('windows');
  assert.deepEqual([failed.blocks[0]?.state, failed.runList.state, page.ofWsl], ['failed', 'failed', []]);
  assert.match(notesOf(failed, 'totals'), /"Windows" was not read: it could not start: spawn wsl-care\.exe ENOENT\./);
  assert.deepEqual(totalOf(await page.press(THIS_WSL)), ['answered', '0.3 GB']);
});

critical('a run belongs to its side: This run of Windows is asked of Windows and not kept over a reload, and the last cleanup of this WSL opens on this WSL', async () => {
  const page = new Page();
  await page.controller.receive({ type: 'yesterday' });
  await page.press('windows');
  await page.controller.receive({ type: 'thisRun' });
  assert.deepEqual([page.controller.period(), page.requests.at(-1)?.args], [{ kind: 'thisRun', runId: WINDOWS_RUN }, ['runs', 'show', WINDOWS_RUN, '--json']]);
  assert.deepEqual(page.open().period(), { kind: 'yesterday' });

  const asked = page.requests.length;
  page.history.showListed();
  await page.controller.open({ kind: 'thisRun', runId: WSL_RUN });
  assert.deepEqual([page.switch.name, page.ofWsl.at(-1), page.requests.length], [WSL_NAME, { read: 'runsShow', runId: WSL_RUN }, asked]);
  assert.deepEqual(page.open().period(), { kind: 'thisRun', runId: WSL_RUN });
});

critical('a period that the new machine can not answer leaves no figures of the former one under its name: the page reads its own period', async () => {
  const page = new Page();
  assert.deepEqual(totalOf(await page.press('windows')), ['answered', '4.0 GB']);
  page.wslStatus = statusWith(WSL_RUN, { capabilities: (headBody('status').capabilities as readonly string[]).filter((one) => one !== 'runs.show') });
  page.history.showListed();
  await page.controller.open({ kind: 'thisRun', runId: WSL_RUN });
  const view = page.controller.view();
  assert.match(view.notice, /does not advertise runs\.show/);
  assert.deepEqual([page.switch.name, totalOf(view), view.runList.rows.length], [WSL_NAME, ['answered', '0.3 GB'], 3]);
});
