import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { ArchiveController } from '../../archivePage/archiveController';
import type { ArchivePageView } from '../../archivePage/archiveView';
import { archiveWindowsOf } from '../../archivePage/archiveWindows';
import type { ReadOutcome } from '../../client/outcome';
import type { RunRead } from '../../client/verbs';
import { WslCareClient } from '../../client/WslCareClient';
import type { ProcessRequest, ProcessResult } from '../../process/runner';
import { SchedulerHost } from '../../scheduler/schedulerHost';
import { TasksHost } from '../../windowsTasks/tasksHost';
import { DEFAULT_TARGET } from '../../wsl/distroTarget';
import { recordingRestore } from '../support/archiveRestore';
import type { Body } from '../support/body';
import { fakeWorld, TEST_ENV, UBUNTU_RUNNING } from '../support/fakeWorld';
import { answered, headBody } from '../support/outcomes';
import { Element, runPageScript } from '../support/pageHarness';
import { EXTENSION_ROOT, goldenFile } from '../support/paths';
import { quietTasks } from '../support/tasksDeps';
import { critical } from '../support/suites';
import { EXTENSION, exited, renderAnswer, STAGED_EXE, windowsClient } from '../support/windowsTasks';

/** The side of Windows on the Archive page: the real Windows client and the real host of the Windows tasks, over a runner that starts nothing. */

const BUNDLED_EXE = `${EXTENSION.fsPath}\\bin\\wsl-care.exe`;
const MISSING: ProcessResult = { kind: 'failedToStart', reason: 'spawn wsl-care.exe ENOENT' };
const DRY = renderAnswer('archive from the staged copy');

const entry = (id: string, over: Body = {}): Body => ({
  entryId: id, agent: 'claude-code', month: '2000/01', key: `projects/p/${id}.jsonl`, status: 'sourceRemoved', verified: true, files: 1, bytes: 100, archivedAtUtc: '2000-01-01T00:00:00+00:00', ...over,
});
const W1 = '00000000000000b1';
const L1 = '00000000000000a1';
const L2 = '00000000000000a2';

const windowsList = (entries: readonly Body[], over: Body = {}): Body => ({ ...goldenFile('archive-list.json'), side: 'windows', sideFolder: 'windows-pc', baseFolder: 'N:\\archive', entries, ...over });
const WINDOWS_STATUS: Body = { schemaVersion: 1, side: 'windows', sideFolder: 'windows-pc', baseFolder: 'N:\\archive', lock: { state: 'free' }, inflight: [], lastRun: null };
const wslList = (entries: readonly Body[]): ReadOutcome => ({ kind: 'read', read: 'archiveList', distro: 'Ubuntu', body: { ...goldenFile('archive-list.json'), entries } });

async function settle(): Promise<void> {
  for (let i = 0; i < 12; i += 1) {
    await new Promise<void>((resolve) => { setImmediate(resolve); });
  }
}

class Machine {
  /** What each command of the Windows program ends in, by its arguments. */
  readonly answers: Record<string, ProcessResult | Promise<ProcessResult>> = {
    'archive list --json': exited(0, windowsList([entry(W1)])),
    'archive status --json': exited(0, WINDOWS_STATUS),
    'tasks render watch --json': exited(0, renderAnswer('watch from the staged copy')),
    'tasks render archive --json': exited(0, DRY),
    'tasks render cleanup --json': exited(0, renderAnswer('cleanup from the staged copy')),
  };
  readonly requests: ProcessRequest[] = [];
  readonly views: ArchivePageView[] = [];
  readonly restore = recordingRestore();
  wsl: (request: RunRead) => Promise<ReadOutcome> = () => Promise.resolve(wslList([entry(L1), entry(L2)]));
  readonly controller: ArchiveController;

  constructor() {
    const client = windowsClient((request) => {
      this.requests.push(request);

      return Promise.resolve(this.answers[request.args.join(' ')] ?? assert.fail(request.args.join(' ')));
    });
    const scheduler = new SchedulerHost({ env: TEST_ENV, queryTimeoutMs: () => 1, script: '', query: () => assert.fail('the page asks Task Scheduler nothing') });
    const tasks = new TasksHost({ scheduler, client, pin: '0.4.0', formatInstant: (iso) => iso, ...quietTasks(() => 0).deps });
    this.controller = new ArchiveController({
      read: (request) => this.wsl(request), status: () => answered('status', headBody('status')), post: (view) => { this.views.push(view); }, restore: this.restore, windows: archiveWindowsOf(client, tasks, assert.fail),
    });
    tasks.onChange(() => { this.controller.windowsChanged(); });
  }

  get shown(): ArchivePageView {
    return this.views.at(-1) ?? assert.fail('a view was posted');
  }

  get said(): string {
    return this.shown.notes.join('\n');
  }

  async send(...messages: readonly unknown[]): Promise<void> {
    for (const message of messages) {
      await this.controller.receive(message);
    }
    await settle();
  }

  /** The Windows side after these answers, read from nothing. */
  static async windows(answers: Machine['answers']): Promise<Machine> {
    const m = new Machine();
    Object.assign(m.answers, answers);
    await m.send({ type: 'side', side: 'windows' });

    return m;
  }
}

critical('with WSL stopped the page starts nothing in it, says so, and still opens Windows: the list and the state come from the bundled exe, only the dry run from the staged copy', async () => {
  const world = fakeWorld({ ...UBUNTU_RUNNING, distros: [{ name: 'Ubuntu', running: false }] });
  try {
    const client = new WslCareClient({ runner: world.runner, platform: 'win32', env: TEST_ENV, distroSetting: () => '' });
    const m = new Machine();
    m.wsl = (request) => client.read(request, DEFAULT_TARGET);
    await m.send({ type: 'ready' });
    assert.deepEqual([m.shown.state, m.shown.side.name, m.requests], ['failed', 'This WSL', []]);
    assert.match(m.said, /not running|stopped/i);
    await m.send({ type: 'side', side: 'windows' });
    assert.ok(world.calls().length > 0 && world.calls().every((call) => !/(^| )-d /.test(call)), world.calls().join('\n'));
    assert.deepEqual([m.shown.state, m.shown.side.name, m.shown.agents[0]?.agent, m.shown.lines.map((l) => l.id)], ['answered', 'Windows', 'claude-code', ['base', 'side']]);
    const asked = (of: string): string[] => m.requests.filter(({ file }) => file === of).map(({ args }) => args.join(' ')).sort();
    assert.deepEqual([asked(BUNDLED_EXE), asked(STAGED_EXE)], [['archive list --json', 'archive status --json'], ['tasks render archive --json', 'tasks render cleanup --json', 'tasks render watch --json']]);
    assert.match(m.said, /^Dry run: the Windows archive task only previews, and nothing was moved by it/);
  } finally {
    world.dispose();
  }
});

critical('neither side hides the other, and no answer of Windows hides another one of Windows', async () => {
  const m = new Machine();
  let answerList: (result: ProcessResult) => void = () => assert.fail('nothing was asked');
  m.answers['archive list --json'] = new Promise((resolve) => { answerList = resolve; });
  await m.send({ type: 'ready' });
  void m.controller.receive({ type: 'side', side: 'windows' });
  await settle();
  assert.deepEqual([m.shown.state, m.shown.refreshEnabled, m.shown.lines[0]?.value], ['reading', false, 'N:\\archive'], 'a slow share does not hold back the state');
  assert.match(m.said, /No archive run in progress\nThere is no record of an archive run on Windows yet/);
  answerList({ kind: 'timedOut', timeoutMs: 630_000, stdout: Buffer.alloc(0), stderr: Buffer.alloc(0), treeEnded: true });
  await settle();
  assert.deepEqual([m.shown.state, m.shown.refreshEnabled], ['failed', true]);
  assert.match(m.said, /unavailable — it did not answer within 630 s[^]*No archive run in progress/);
  m.wsl = () => assert.fail('the held list is drawn, not read again');
  await m.send({ type: 'side', side: 'wsl' });
  assert.deepEqual([m.shown.state, m.shown.agents.length, m.shown.side.name], ['answered', 1, 'This WSL']);
  const other = await Machine.windows({ 'archive status --json': { kind: 'signalled', signal: 'SIGKILL', stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) } });
  assert.equal(other.shown.agents.length, 1);
  assert.match(other.said, /The state of the Windows archive could not be read: it was stopped/);
});

critical('Windows has no restore: the page draws none, the host refuses one, and the selection of this distribution stays', async () => {
  const m = new Machine();
  await m.send({ type: 'ready' });
  const wsl = m.shown.generation;
  await m.send({ type: 'toggleEntry', index: 0, generation: wsl }, { type: 'side', side: 'windows' });
  const { generation } = m.shown;
  assert.notEqual(generation, wsl, 'an index of one side never fits the other');
  await m.send({ type: 'expandMonth', index: 0, generation: wsl });
  assert.match(m.shown.notice, /list changed since the page was drawn/);
  for (const message of [{ type: 'restore' }, { type: 'clearSelection' }, { type: 'toggleEntry', index: 0, generation }, { type: 'selectMonth', index: 0, generation }]) {
    await m.send(message);
    assert.match(m.shown.notice, /Sessions of Windows are not restored from this page/, message.type);
  }
  await m.send({ type: 'expandMonth', index: 0, generation });
  const [root, rows, head] = [new Element('MAIN'), new Element('NAV'), new Element('HEADER')];
  const page = runPageScript(fs.readFileSync(path.join(EXTENSION_ROOT, 'media', 'archive.js'), 'utf8'), { archive: root, machines: rows, machine: head });
  const draw = (): void => { page.message({ type: 'view', view: structuredClone(m.shown) }); };
  draw();
  const parts = (): number[] => ['tr[data-entry]', 'button[data-action="restore"]', 'button[data-select-month]', 'td[data-select]'].map((part) => root.all(part).length);
  assert.deepEqual([parts(), root.all('th[data-header]').length, head.one('strong[data-machine-name]').textContent], [[1, 0, 0, 0], 6, 'Windows']);
  const row = rows.one('button[data-machine="wsl"]');
  page.click(row);
  assert.deepEqual(page.posted.at(-1), { type: 'side', side: 'wsl' });
  await m.send(page.posted.at(-1));
  assert.deepEqual([m.shown.selection.count, m.shown.notice, m.restore.started], [1, '', []]);
  await m.send({ type: 'expandMonth', index: 0, generation: m.shown.generation });
  draw();
  assert.deepEqual([parts(), rows.one('button[data-machine="wsl"]') === row, row.attributes['aria-pressed'], head.one('strong[data-machine-name]').textContent], [[2, 1, 1, 2], true, 'true', 'This WSL']);
});

critical('a restore that ends while Windows is on the page reads the list of this distribution again and leaves the page alone', async () => {
  const m = new Machine();
  await m.send({ type: 'ready' }, { type: 'toggleEntry', index: 0, generation: 1 });
  m.restore.facts = () => ({ inFlight: true, state: 'Restoring…', blocker: '' });
  await m.controller.restoreChanged();
  await m.send({ type: 'side', side: 'windows' });
  const [drawn, asked] = [m.views.length, m.requests.length];
  m.wsl = () => Promise.resolve(wslList([entry(L1, { status: 'restored' })]));
  m.restore.facts = () => ({ inFlight: false, state: '', blocker: '' });
  await m.controller.restoreChanged();
  assert.deepEqual([m.views.length, m.requests.length], [drawn, asked]);
  await m.send({ type: 'side', side: 'wsl' });
  assert.deepEqual([m.shown.agents[0]?.summary, m.shown.selection.count], ['1 month · 1 listed · 100 B', 0]);

  let [reads, end] = [0, (): void => undefined];
  m.wsl = () => { reads += 1; return new Promise((resolve) => { end = () => { resolve(wslList([])); }; }); };
  void m.controller.receive({ type: 'refresh' });
  m.restore.facts = () => ({ inFlight: true, state: 'Restoring…', blocker: '' });
  void m.controller.restoreChanged();
  m.restore.facts = () => ({ inFlight: false, state: '', blocker: '' });
  void m.controller.restoreChanged();
  m.controller.pageClosed();
  end();
  await settle();
  assert.equal(reads, 1, 'a page closed during the read starts no other one');
});

critical('the page says what the Windows archive does now, and nothing archived is normal unless the daemon could not see all', async () => {
  const said = async (answers: Machine['answers']): Promise<string> => (await Machine.windows(answers)).said;
  const dry = { ...(DRY.dry as Body), dryRun: false };
  const list = (entries: readonly Body[], over?: Body): Machine['answers'] => ({ 'archive list --json': exited(0, windowsList(entries, over)) });
  const ARCHIVE = 'tasks render archive --json';
  assert.match(await said({}), /The sessions below were archived outside the dry run/);
  assert.doesNotMatch(await said(list([])), /outside the dry run/);
  assert.doesNotMatch(await said({ [ARCHIVE]: exited(0, { ...DRY, dry }) }), /previews/, 'the task moves sessions');
  assert.match(await said({ 'tasks render watch --json': MISSING }), /There is no staged copy of this version[^]*not known whether[^]*No archive run in progress/);
  assert.match(await said({ [ARCHIVE]: exited(78, '', 'a broken line') }), /in error, so the Windows archive task only previews and moves nothing: a broken line/);
  assert.match(await said({ [ARCHIVE]: MISSING }), /not known whether the Windows archive task only previews: it could not start/);
  assert.match(await said(list([])), /Nothing is archived here yet\. That is normal/);
  assert.match(await said(list([], { outcome: 'no-base', baseFolder: '' })), /No archive folder is set for Windows/);
  assert.doesNotMatch(await said(list([], { outcome: 'no-base', baseFolder: '' })), /could not list/);
  assert.doesNotMatch(await said(list([], { skippedLines: 2 })), /Nothing is archived/);
  const folder = async (answers: Machine['answers']): Promise<string | undefined> => (await Machine.windows(answers)).shown.lines[0]?.value;
  assert.equal(await folder(list([], { outcome: 'unreachable', baseFolder: '' })), 'N:\\archive', 'a share that does not answer does not take the folder away');
  const broken = { ...list([], { outcome: 'no-base', baseFolder: '' }), 'archive status --json': exited(0, { ...WINDOWS_STATUS, baseFolder: '' }), [ARCHIVE]: exited(78, '', 'a broken line') };
  assert.deepEqual([await folder(broken), /No archive folder is set/.test(await said(broken))], ['unknown', false], 'the daemon drops the settings of a broken file');
});
