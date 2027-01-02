import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import type { ReadOutcome, VerbOutcome } from '../client/outcome';
import type { HistoryRead } from '../client/verbs';
import { LogsController } from '../logsPage/logsController';
import { parseLogsMessage, type LogsMessage } from '../logsPage/logsMessages';
import { JoinedPosts } from '../panel/joinedPosts';
import { parsePageMessage } from '../panel/messages';
import { panelShell } from '../panel/panelHtml';
import type { PanelActions } from '../panel/panelPart';
import type { CleanupControls, GpuView } from '../panel/view';
import { NO_CLEANUP, NO_GPU } from '../panel/viewModel';
import { MachineChoice } from '../servers/machineChoice';
import { recordKeyOf } from '../servers/machines';
import type { ServerSession } from '../servers/serverSession';
import type { ServerState } from '../servers/serversHost';
import { sshHostsOf } from '../servers/sshHosts';
import { serverReadOf } from '../servers/sshStatus';
import { parseSwitchMessage, withRecorded } from '../servers/switchView';
import { Pages } from '../side/pages';
import { OutcomeStore } from '../state/outcomeStore';
import { MapStore } from './support/memento';
import { answered, failed, goldenOutcomes, headBody, volumesRead, windowsBody, type Entry } from './support/outcomes';
import { Element, runPageScript, type Page } from './support/pageHarness';
import { EXTENSION_ROOT, goldenFile } from './support/paths';
import { exited } from './support/recordingRunner';
import { additional, critical } from './support/suites';

/** The side panel and the switch: they show ONE machine, never the figures of another one, and never act on another one. */

const settle = async (): Promise<void> => { for (let i = 0; i < 5; i += 1) { await new Promise((resolve) => { setImmediate(resolve); }); } };

const ROWS: CleanupControls = {
  ...NO_CLEANUP, enabled: true, fullCheck: true, reason: '',
  rows: [['A4', true], ['A5', true], ['A6', false], ['A7', true]].map(([rowId, enabled]) => ({ rowId: String(rowId), label: `Clean ${String(rowId)}…`, enabled: enabled === true, note: '' })),
};

function server(alias: string, body = headBody('status')): ServerState {
  const read = serverReadOf(exited(0, JSON.stringify({ ...body, productVersion: '0.7.0' })));
  assert.equal(read.kind, 'answered');

  return { alias: sshHostsOf([alias])[0] ?? assert.fail(), reading: false, good: read.kind === 'answered' ? { read, at: 0 } : undefined, failure: undefined, failures: 0, startedAt: 0 };
}

class World {
  readonly store = new OutcomeStore();
  /** What the session of each server read. */
  private readonly serverStores = new Map<string, OutcomeStore>();
  readonly durable = new MapStore();
  readonly done: string[] = [];
  readonly asked: string[] = [];
  controls = ROWS;
  gpu: GpuView = NO_GPU;
  now = 0;
  servers: readonly ServerState[] = [server('web-1')];
  serversChanged: () => void = () => undefined;
  readonly choice = new MachineChoice({ durable: this.durable, servers: () => this.servers, log: assert.fail });
  /** Every action records its name; the parts that the panel reads are "not read yet". */
  readonly actions = new Proxy({}, { get: (_all, name) => {
    const reads: Readonly<Record<string, () => unknown>> = { cleanup: () => this.controls, gpu: () => this.gpu, reminders: () => [] };
    const key = String(name);

    return key.startsWith('on') ? () => () => undefined : reads[key] ?? (() => { this.done.push(key); return Promise.resolve(); });
  } }) as PanelActions;
  answer: (machine: string, request: HistoryRead) => Promise<ReadOutcome> = (machine, request) => Promise.resolve(history(machine, request));
  readonly pages = new Pages({
    store: this.store, actions: this.actions, choice: this.choice, servers: { view: () => this.servers, refresh: () => { this.done.push('servers'); }, nextTryMs: () => 300_000, onChange: (listener) => { const before = this.serversChanged; this.serversChanged = () => { before(); listener(); }; return () => undefined; } },
    sessions: { of: (alias) => this.session(alias), onChange: () => () => undefined },
    readWsl: (request) => this.read('wsl', request), readServer: (alias, request) => this.read(alias, request),
    visible: () => true, now: () => this.now, every: () => () => undefined, wallNow: () => Date.parse('2026-10-05T09:00:00Z'), log: assert.fail,
  });

  constructor(outcomes: Partial<Record<'status' | 'preview', VerbOutcome>> = goldenOutcomes()) {
    (['status', 'preview'] as const).forEach((verb) => { const outcome = outcomes[verb]; if (outcome !== undefined) { this.store.set(verb, outcome); } });
  }

  serverStore(alias: string): OutcomeStore {
    const store = this.serverStores.get(alias) ?? new OutcomeStore();
    this.serverStores.set(alias, store);

    return store;
  }

  /** A server's session that records what it is asked. */
  private session(alias: string): ServerSession {
    const did = (what: string) => (...given: unknown[]) => { this.done.push([alias, what, ...given].join(' ')); return Promise.resolve(undefined); };

    return { controls: () => ({ ...ROWS, rows: ROWS.rows.slice(1) }), snapshot: () => this.serverStore(alias).snapshot(), refreshPreview: did('preview'), runFullCheck: did('check'), clean: did('clean'), stop: did('stop') } as unknown as ServerSession;
  }

  private read(machine: string, request: HistoryRead): Promise<ReadOutcome> {
    this.asked.push(`${machine} ${request.read}`);

    return this.answer(machine, request);
  }

  figure(id: string): string | undefined {
    const { figures, ofThisPc, cleanup } = this.pages.sideView();

    return [...figures, ...ofThisPc, ...cleanup.past].find((f) => f.id === id)?.value;
  }
}

function history(machine: string, request: HistoryRead): ReadOutcome {
  const body = goldenFile(request.read === 'logs' ? 'logs-local-day.json' : 'runs-local-day.json');

  return { kind: 'read', read: request.read, distro: machine, body: { ...body, ...(request.read === 'logs' ? { freedBytes: machine === 'wsl' ? 308_003_000 : 7_000 } : {}) } };
}

/** The scripts of a page in one document, as its shell loads them. */
function script(files: readonly string[], ids: readonly string[]): { page: Page; elements: Record<string, Element> } {
  const elements = Object.fromEntries(ids.map((id) => [id, new Element('MAIN')]));

  return { page: runPageScript(files.map((file) => fs.readFileSync(path.join(EXTENSION_ROOT, file), 'utf8')).join('\n'), elements), elements };
}

const SIDE = [['media/side.js'], ['alerts', 'side']] as const;
const MACHINES = [['media/machines.js'], ['machines', 'machine', 'tabs', 'panel', 'logs']] as const;

critical('the side panel stays short: ten figures at most, three periods, and Clean takes only what the timer may clean too', async () => {
  const w = new World();
  w.pages.refresh();
  await settle();
  const view = w.pages.sideView();
  assert.deepEqual([view.figures.length, view.ofThisPc.map(({ id }) => id)], [8, ['volumes', 'vhdx']]);
  const findings = (goldenFile('status.json').verdicts as { id: string; level: string }[]).filter(({ id }) => id === 'gpu.adapters').map(({ level }) => level);
  assert.deepEqual([findings, w.figure('others')?.includes('gpu.')], [['critical'], false], 'the graphics card has its own alert, and that one is newer');
  assert.deepEqual(view.cleanup.totals[0], { period: '24 hours', runs: '3', cleanups: '2', freed: '308.0 MB' });
  const { page, elements } = script(...SIDE);
  page.message({ type: 'side', view: structuredClone(view) });
  assert.deepEqual(page.posted.at(-1), { type: 'rendered', rows: 10 }, 'all of them have an answer');
  const side = elements.side ?? assert.fail();
  assert.equal(side.all('tr[data-row]').length, 12, 'the figures, the last check and the last cleanup');
  page.click(side.one('button[data-clean]'));
  assert.deepEqual(page.posted.at(-1), { type: 'cleanSelected', rowIds: ['A4', 'A7'] }, 'A5 has something to clean, but the timer never cleans it');
});

critical('a failed read is "not read", never a zero, for the totals and for the figures', async () => {
  const w = new World();
  w.answer = (_machine, request) => Promise.resolve(request.read === 'logs' ? { kind: 'timedOut', timeoutMs: 1, read: request.read } : { kind: 'read', read: request.read, distro: 'x', body: { problem: 'no access', runs: [] } });
  w.pages.refresh();
  await settle();
  assert.deepEqual([w.pages.sideView().cleanup.totals.map((t) => t.freed), w.figure('lastCheck')], [['not read', 'not read', 'not read'], 'not read']);
  w.answer = (_machine, request) => Promise.resolve({ kind: 'read', read: request.read, distro: 'x', body: { runs: [] } });
  const rows = [{ id: 'A4', auto: true, reclaimableBytes: 5 }, { id: 'A7', auto: true }];
  w.store.set('preview', answered('preview', { ...headBody('preview'), rows }));
  w.pages.refresh();
  await settle();
  assert.deepEqual([w.figure('canFree'), w.figure('lastCheck')], ['not read', 'none in the last 7 days'], 'a part is not the sum');
  const silent = new World({ status: failed('status', { kind: 'stopped', distro: 'Ubuntu' }) });
  const view = silent.pages.sideView();
  assert.deepEqual([[...new Set(view.figures.map((f) => f.value))], view.cleanup.totals[0]?.freed, view.actions[0]?.id], [['not read'], 'not read', 'startWsl']);
});

critical('a server whose first read failed says "not read", and one that has the name of the distribution still gets its own totals', async () => {
  const w = new World();
  w.servers = [{ ...server('Ubuntu'), good: undefined }];
  w.pages.refresh();
  await settle();
  w.choice.choose('ssh:Ubuntu');
  assert.equal(w.figure('lastCheck'), '…');
  w.servers = [{ ...server('Ubuntu'), good: undefined, failure: 'the server can not be reached' }];
  w.serversChanged();
  const { cleanup, problem } = w.pages.sideView();
  assert.deepEqual([w.figure('lastCheck'), cleanup.totals.map((t) => t.runs), w.figure('memory')], ['not read', ['not read', 'not read', 'not read'], 'not read']);
  assert.deepEqual(problem, { title: 'Ubuntu does not answer', text: 'The server can not be reached.', level: 'warn', next: 'The next try is in 5 minutes.' });
  w.choice.choose('wsl');
  await settle();
  w.servers = [server('Ubuntu')];
  w.choice.choose('ssh:Ubuntu');
  await settle();
  assert.equal(w.pages.sideView().cleanup.totals[0]?.freed, '7.0 kB');
});

critical('a chosen server: its history over its own road, none of the figures of this WSL, and its buttons act on that server alone', async () => {
  const w = new World();
  w.serverStore('web-1').set('preview', goldenOutcomes().preview);
  w.pages.refresh();
  await settle();
  w.asked.length = 0;
  w.done.length = 0;
  w.choice.choose('ssh:web-1');
  assert.equal(w.pages.sideView().cleanup.totals[0]?.freed, '…', 'the totals of the former machine are gone at once');
  await settle();
  assert.deepEqual([...new Set(w.asked)].sort(), ['web-1 logs', 'web-1 runs']);
  const { figures, ofThisPc, cleanup } = w.pages.sideView();
  assert.equal(cleanup.totals[0]?.freed, '7.0 kB');
  assert.deepEqual([figures.length, ofThisPc, cleanup.check, cleanup.cleanRows], [8, [], true, ['A7']]);
  for (const type of ['clean', 'cleanSelected'] as const) {
    w.pages.page({ type, rowIds: ['A4'] });
  }
  for (const type of ['runFullCheck', 'startWindowsTime', 'stopRelays', 'archiveNow', 'removeWindowsTasks'] as const) {
    w.pages.page({ type });
  }
  w.pages.page({ type: 'stop', index: 0 });
  w.pages.page({ type: 'enableGpu', index: 0, readAt: 0 });
  w.pages.page({ type: 'refresh' });
  assert.deepEqual(w.done, ['servers', 'web-1 preview', 'web-1 clean A4', 'web-1 clean A4', 'web-1 check', 'web-1 stop 0', 'enableGpu', 'servers', 'web-1 preview'], 'everything goes to the server; of this PC only the graphics card, which has its alert above every machine');
  assert.ok(w.pages.nowView().sections.every((s) => s.id.startsWith('server-')), 'the page hangs its buttons on the section ids of this WSL');
});

critical('the Now page of a server shows what a cleanup of THAT server would free, and why when it is not known', () => {
  const w = new World();
  w.servers = [server('web-1'), server('web-2'), { ...server('web-3'), good: undefined, failure: 'the server can not be reached' }];
  const rows = (bytes: number) => answered('preview', { ...headBody('preview'), rows: [{ id: 'A6', label: 'Images', reclaimableBytes: bytes, auto: true }] });
  const cleanup = () => w.pages.nowView().sections.flatMap((s) => s.rows).find((row) => row.id === 'cleanup.rows');
  w.choice.choose('ssh:web-1');
  assert.equal(cleanup()?.value, 'checking…', 'not the rows of this WSL');
  w.serverStore('web-1').set('preview', rows(7e9));
  assert.match(cleanup()?.value ?? '', /^1 row, 7\.0 GB reclaimable/);
  const { sections, cleanup: controls } = w.pages.nowView();
  assert.deepEqual([sections.every((s) => s.id.startsWith('server-')), controls.rows], [true, []], 'the page has no button that acts');

  w.choice.choose('ssh:web-2');
  assert.equal(cleanup()?.value, 'checking…', 'not the rows of the other server');
  w.serverStore('web-2').set('preview', rows(2e9));
  assert.match(cleanup()?.value ?? '', /^1 row, 2\.0 GB reclaimable/);
  w.serverStore('web-2').set('preview', { kind: 'serverFailed', verb: 'preview', server: 'web-2', reason: 'it took too long' });
  assert.equal(cleanup()?.state, 'blocked');
  assert.doesNotMatch(cleanup()?.value ?? '', /2\.0 GB/, 'the last good read is not the state now');
  assert.match(w.pages.nowView().notice, /^Docker and the cleanups were not read\. .*it took too long/);

  w.serverStore('web-3').set('preview', rows(1e9));
  w.choice.choose('ssh:web-3');
  assert.deepEqual([w.pages.nowView().notice, w.pages.nowView().sections], ['the server can not be reached', []]);
});

critical('an answer of the former machine that comes late is dropped, in the totals and in the history', async () => {
  const w = new World();
  const waiting: (() => void)[] = [];
  w.answer = (machine, request) => (machine === 'wsl' ? new Promise((resolve) => { waiting.push(() => { resolve(history(machine, request)); }); }) : Promise.resolve(history(machine, request)));
  const posted: string[] = [];
  const logs: LogsController = new LogsController({ durable: w.durable, read: (request) => w.pages.read(request), machine: () => w.choice.key(), status: () => w.pages.status(), post: (view) => { posted.push(`${w.choice.key()} ${view.blocks[0]?.state ?? ''}`); }, wallNow: () => Date.parse('2026-10-05T09:00:00Z') });
  w.pages.refresh();
  const first = logs.receive({ type: 'today' });
  await settle();
  waiting.splice(0, 4).forEach((answer) => { answer(); });
  await settle();
  posted.length = 0;
  w.choice.choose('ssh:web-1');
  await logs.changed();
  assert.ok(posted[0] !== undefined && posted[0] !== 'ssh:web-1 answered', 'the history of the former machine is not posted under the name of the new one');
  waiting.forEach((answer) => { answer(); });
  await first;
  await settle();
  assert.equal(w.pages.sideView().cleanup.totals[0]?.freed, '7.0 kB');
  assert.match(logs.view().blocks[0]?.lines[0]?.value ?? '', /^7\.0 kB|0\.0 GB$/);
});

critical('the choice outlives a reload, and a server taken out of the setting gives this WSL again', async () => {
  const w = new World();
  w.choice.choose('ssh:web-1');
  await settle();
  const again = new MachineChoice({ durable: w.durable, servers: () => w.servers, log: assert.fail });
  assert.equal(again.key(), 'ssh:web-1');
  w.servers = [];
  assert.deepEqual([again.key(), w.pages.sideView().ofThisPc.length], ['wsl', 2]);
  w.serversChanged();
  w.servers = [server('web-1')];
  assert.equal(w.choice.key(), 'wsl', 'a server that comes back does not take the pages back');
});

critical('the list of machines: each row says what it is and how it is, a choice changes no word and moves no row, and only a key, a tab or the open request comes back', () => {
  const w = new World();
  const body = headBody('status');
  w.servers = [server('web-1', { ...body, verdicts: [{ id: 'disk.root', level: 'critical', value: '97 %' }] }), { ...server('build'), good: undefined }];
  const { page, elements } = script(...MACHINES);
  const [nav, head] = [elements.machines ?? assert.fail(), elements.machine ?? assert.fail()];
  page.message({ type: 'machines', view: structuredClone(w.pages.machines()) });
  const rows = nav.all('button[data-machine]');
  const words = (): string[] => rows.map((row) => row.textContent);
  const before = words();
  assert.deepEqual(before.slice(1), ['web-1server✕critical', 'buildserver•not read']);
  const web = nav.one('button[data-machine="ssh:web-1"]');
  page.focus(web);
  page.click(web);
  w.choice.choose('ssh:web-1');
  page.message({ type: 'machines', view: structuredClone(w.pages.machines()) });
  const [first] = web.children;
  page.message({ type: 'machines', view: structuredClone(w.pages.machines()) });
  assert.equal(web.children[0], first, 'an equal view is not drawn again');
  assert.deepEqual([words(), nav.all('button[data-machine]'), page.activeElement], [before, rows, web], 'the same rows at the same places, and the focus stays');
  assert.deepEqual([rows.map((row) => row.attributes['aria-pressed']), head.one('strong[data-machine-name]').textContent, head.one('p[data-machine-line]').textContent], [['false', 'true', 'false'], 'web-1', 'Read just now']);
  w.servers = [...w.servers, server('office')];
  page.message({ type: 'machines', view: structuredClone(w.pages.machines()) });
  assert.equal(page.focusScrolls, 0);
  assert.equal(page.activeElement, web, 'also when a machine comes');
  page.click(head.one('button[data-open-logs]'));
  assert.deepEqual(page.posted.map(parseSwitchMessage), [{ type: 'machine', key: 'ssh:web-1' }, { type: 'openLogs' }]);
  for (const bad of [{ type: 'machine', key: 'ssh:-oProxyCommand=x' }, { type: 'machine', key: 'ssh:web-1', more: 1 }, { type: 'tab', tab: 'x' }, { type: 'openLogs', key: 'wsl' }, { type: 'constructor' }, null]) {
    assert.equal(parseSwitchMessage(bad), undefined, JSON.stringify(bad));
  }
});

critical('the tabs of the Logs page: a click shows at once, an older word of the host does not take it back, and a machine without Now has no Now', () => {
  const w = new World();
  const { page, elements } = script(['dist/kit/kit.js', 'media/machines.js'], MACHINES[1]);
  const [tabs, panel, logs] = [elements.tabs ?? assert.fail(), elements.panel ?? assert.fail(), elements.logs ?? assert.fail()];
  const shown = (): boolean[] => [panel, logs].map((half) => half.parent?.hidden === false);
  const now = structuredClone(w.pages.machines('now'));
  page.message({ type: 'machines', view: now });
  assert.deepEqual(shown(), [true, false]);
  page.click(tabs.one('button[data-kit-tab="history"]'));
  page.message({ type: 'machines', view: now });
  assert.deepEqual([shown(), page.posted], [[false, true], [{ type: 'tab', tab: 'history' }]]);
  page.message({ type: 'machines', view: structuredClone(w.pages.machines('history')) });
  page.message({ type: 'machines', view: now });
  assert.deepEqual(shown(), [true, false], 'a newer word of the host counts');
  page.message({ type: 'machines', view: withRecorded(w.pages.machines('now'), [], { key: recordKeyOf('log:00000000-0000-4000-8000-000000000009') ?? assert.fail(), name: 'gone', line: 'collected 15 min ago' }) });
  assert.deepEqual([tabs.all('button[data-kit-tab]').length, tabs.descendants().includes(panel), shown()[1]], [1, false, true], 'the figures of another machine are not there');
});

critical('a choice reaches the page as one message with the newest views', async () => {
  const sent: unknown[] = [];
  const posts = new JoinedPosts((message) => { sent.push(message); });
  let machine = 'wsl';
  posts.put('machines', () => machine);
  posts.put('side', () => `figures of ${machine}`);
  posts.put('machines', () => machine);
  machine = 'web';
  await settle();
  assert.deepEqual(sent, [{ type: 'together', posts: [{ type: 'machines', view: 'web' }, { type: 'side', view: 'figures of web' }] }]);
  posts.put('side', () => '');
  posts.dispose();
  await settle();
  assert.equal(sent.length, 1);
  const { page, elements } = script(['media/machines.js', 'media/side.js'], ['alerts', 'machines', 'machine', 'side']);
  const w = new World();
  page.message({ type: 'together', posts: [{ type: 'machines', view: structuredClone(w.pages.machines()) }, { type: 'side', view: structuredClone(w.pages.sideView()) }] });
  assert.deepEqual([elements.machine?.one('strong[data-machine-name]').textContent, elements.side?.all('button[data-full-check]').length], ['This WSL', 1]);
});

critical('a machine keeps its own last totals: they are there at once when it is chosen again, and while it does not answer', async () => {
  const w = new World();
  w.pages.refresh();
  await settle();
  w.choice.choose('ssh:web-1');
  await settle();
  const freed = (): string | undefined => w.pages.sideView().cleanup.totals[0]?.freed;
  w.answer = () => new Promise(() => undefined);
  w.asked.length = 0;
  w.choice.choose('wsl');
  assert.deepEqual([freed(), w.asked], ['308.0 MB', []], 'no new run and read just now: nothing is asked again');
  w.choice.choose('ssh:web-1');
  const good = w.servers;
  w.servers = [{ ...server('web-1'), failure: 'the server can not be reached' }];
  w.serversChanged();
  assert.equal(freed(), '7.0 kB');
  w.servers = [];
  w.serversChanged();
  w.servers = good;
  w.serversChanged();
  w.choice.choose('ssh:web-1');
  assert.equal(freed(), '…', 'an alias that comes back can be another server');
});

critical('this WSL does not answer: its last figures stay, paler and with their age, until another distribution is asked', async () => {
  const w = new World();
  w.pages.refresh();
  await settle();
  const memory = w.figure('memory');
  w.now = 7 * 60_000;
  w.store.set('status', failed('status', { kind: 'stopped', distro: 'Ubuntu' }));
  const { old, problem, cleanup } = w.pages.sideView();
  assert.deepEqual([w.figure('memory'), old, w.pages.machines().line, cleanup.totals[0]?.freed], [memory, 'failed', 'WSL stopped. Figures from 7 min ago', '308.0 MB']);
  assert.deepEqual([problem.title, cleanup.line, cleanup.cleanRows], ['WSL stopped', 'Cleaning needs an answer from the daemon', []]);
  w.store.set('status', failed('status', { kind: 'stopped', distro: 'Other' }));
  assert.equal(w.figure('canFree'), 'not read');
  w.store.set('status', answered('status', headBody('status'), 'Other'));
  w.store.set('status', failed('status', { kind: 'stopped', distro: 'Other' }));
  assert.equal(w.figure('canFree'), 'not read', 'the preview is still the one of the former distribution');
  w.store.clear();
  w.store.set('status', failed('status', { kind: 'stopped', distro: 'Other' }));
  assert.deepEqual([w.figure('memory'), w.pages.machines().line, w.pages.sideView().cleanup.totals[0]?.freed], ['not read', 'WSL stopped. No figures yet', 'not read']);
});

critical('the Windows disks and the state of this WSL take the newer reading of Windows; without an answer of WSL the figure is there and nothing else moves', () => {
  const calm = headBody('status');
  (calm.verdicts as Entry[]).forEach((v) => { v.level = 'ok'; });
  const w = new World({});
  const rows = (): (string | undefined)[][] => { const { figures, ofThisPc } = w.pages.sideView(); return [figures, ofThisPc].map((list) => list.map((f) => f.id)); };
  const before = rows();
  const level = (): string | undefined => w.pages.machines().machines[0]?.mark?.word;
  assert.deepEqual([w.figure('volumes'), level()], ['…', 'not read']);
  w.store.setWindowsStatus(volumesRead(windowsBody(), 120));
  assert.match(w.figure('volumes') ?? '', /^D: 5\.0 GiB free .* critical/, 'before the first answer of WSL');
  assert.deepEqual([w.figure('memory'), w.figure('vhdx'), level(), rows()], ['…', '…', 'not read', before]);
  w.store.set('status', volumesRead(calm, 4 * 3600, 'ok'));
  assert.deepEqual([w.figure('volumes')?.slice(0, 2), level()], ['D:', 'critical'], 'WSL read the volumes 4 hours ago');

  const { page, elements } = script(...SIDE);
  const post = (): void => { page.message({ type: 'side', view: structuredClone(w.pages.sideView()) }); };
  post();
  const drawn = elements.side?.one('button[data-full-check]');
  w.store.setWindowsStatus(volumesRead(windowsBody(), 30));
  post();
  assert.equal(elements.side?.one('button[data-full-check]'), drawn, 'a new sample with the same words draws nothing again');

  w.store.set('status', failed('status', { kind: 'stopped', distro: 'Ubuntu' }));
  assert.match(w.figure('volumes') ?? '', /^D: 5\.0 GiB free .* critical/);
  assert.deepEqual([level(), rows()], ['not read', before], 'the list says that this WSL is not read');
  w.store.setWindowsStatus(failed('status', { kind: 'timedOut', timeoutMs: 1 }));
  assert.match(w.figure('volumes') ?? '', /^D: 5\.0 GiB free .* critical/, 'one read that failed does not bring the reading of 4 hours ago back');
});

critical('the alert of this PC stays above a chosen server, opens its whole text in place, and its button sends the newest check', () => {
  const w = new World();
  const alert = { level: 'critical', line: 'GPU Example Graphics 700 is not working', fix: 'Enable it.', consequence: '', button: { index: 0, label: 'Enable Example Graphics 700', enabled: true, readAt: 1 } } as const;
  w.gpu = { alerts: [alert], line: '' };
  const { page, elements } = script(...SIDE);
  const alerts = elements.alerts ?? assert.fail();
  const post = (): void => { page.message({ type: 'side', view: structuredClone(w.pages.sideView()) }); };
  post();
  const [line, details] = [alerts.one('button[data-alert-line]'), alerts.one('div[data-details]')];
  assert.deepEqual([line.textContent, details.hidden], ['✕ This PC: graphics card off', true]);
  page.click(line);
  w.choice.choose('ssh:web-1');
  post();
  const check = elements.side?.one('button[data-full-check]');
  w.gpu = { alerts: [{ ...alert, button: { ...alert.button, readAt: 2 } }], line: '' };
  post();
  assert.deepEqual([alerts.one('button[data-alert-line]'), details.hidden, line.attributes['aria-expanded']], [line, false, 'true']);
  assert.equal(elements.side?.one('button[data-full-check]'), check, 'a new check with the same words draws nothing again');
  page.click(alerts.one('button[data-gpu-action]'));
  assert.deepEqual(page.posted.at(-1), { type: 'enableGpu', index: 0, readAt: 2 });
});

critical('the buttons stay two at their places, with one line below: Stop takes the place of Clean… for a run that hangs, and its reason is a note', () => {
  const w = new World();
  const { page, elements } = script(...SIDE);
  const root = elements.side ?? assert.fail();
  const drawn = (): string[] => {
    page.message({ type: 'side', view: structuredClone(w.pages.sideView()) });
    return [...root.one('div[data-part="actions"]').children.map((b) => `${b.textContent}${b.disabled ? ' off' : ''}`), root.one('p[data-cleanup-line]').textContent, ...root.all('p[data-note]').map((p) => p.textContent)];
  };
  assert.deepEqual(drawn(), ['Check now', 'Clean…', 'Ready to clean']);
  const busy = { ...ROWS, enabled: false, fullCheck: false };
  w.store.set('status', answered('status', { ...headBody('status'), running: { state: 'live', startedAt: '2026-10-05T08:58:00Z' } }));
  w.controls = { ...busy, state: 'Cleaning… A7', reason: 'a run is in flight' };
  assert.deepEqual(drawn(), ['Check now off', 'Clean… off', 'Cleaning… A7, started 2 min ago']);
  w.controls = { ...busy, state: 'Wedged: run 1', stateLevel: 'critical', reason: 'a run is wedged', stop: { index: 0, label: 'Stop run 1' } };
  assert.deepEqual(drawn(), ['Check now off', 'Stop', 'A run is wedged', 'Wedged: run 1']);
  page.click(root.one('button[data-stop]'));
  assert.deepEqual(page.posted.at(-1), { type: 'stop', index: 0 });
});

critical('a redraw gives the focus back to Check now without a scroll, and an equal view is not drawn again', () => {
  const w = new World();
  const { page, elements } = script(...SIDE);
  const root = elements.side ?? assert.fail();
  const view = structuredClone(w.pages.sideView());
  const drawn = { ...view, cleanup: { ...view.cleanup, check: true, cleanRows: ['A5'] } };
  page.message({ type: 'side', view: drawn });
  const check = root.one('button[data-full-check]');
  page.focus(check);
  page.message({ type: 'side', view: structuredClone(drawn) });
  assert.equal(root.one('button[data-full-check]'), check, 'an equal view keeps the page as it is');
  page.message({ type: 'side', view: { ...drawn, cleanup: { ...drawn.cleanup, line: 'Checking… the full check' } } });
  assert.notEqual(root.one('button[data-full-check]'), check);
  assert.equal(page.activeElement, root.one('button[data-full-check]'), 'the focus stays on Check now');
  assert.equal(page.focusScrolls, 0);
});

critical('after a redraw the focus never comes to another action, and a page that the person has left does not take it', () => {
  const w = new World();
  const { page, elements } = script(...SIDE);
  const root = elements.side ?? assert.fail();
  const view = { ...structuredClone(w.pages.sideView()), actions: [{ id: 'updateDaemon', label: 'Update' }, { id: 'startWindowsTime', label: 'Start Windows Time' }] };
  page.message({ type: 'side', view });
  page.focus(root.one('button[data-action="startWindowsTime"]'));
  page.message({ type: 'side', view: { ...view, actions: view.actions.slice(1) } });
  assert.equal(page.activeElement, root.one('button[data-action="startWindowsTime"]'), 'the same action, at another place');
  page.message({ type: 'side', view: { ...view, actions: view.actions.slice(0, 1) } });
  assert.notEqual(page.activeElement, root.one('button[data-action="updateDaemon"]'));
  const cleaning = (cleanRows: string[]): unknown => ({ ...view, cleanup: { ...view.cleanup, check: true, cleanRows } });
  page.message({ type: 'side', view: cleaning(['A5']) });
  page.focus(root.one('button[data-clean]'));
  page.message({ type: 'side', view: cleaning(['A10']) });
  assert.notEqual(page.activeElement, root.one('button[data-clean]'), 'Clean… now cleans something else');
  page.focus(root.one('button[data-full-check]'));
  page.leave();
  page.message({ type: 'side', view });
  assert.notEqual(page.activeElement, root.one('button[data-full-check]'));
});

/** One message of each type the Logs page's own script sends. */
const LOGS_MESSAGES: { readonly [K in LogsMessage['type']]: Extract<LogsMessage, { readonly type: K }> } = {
  historyReady: { type: 'historyReady' },
  historyRefresh: { type: 'historyRefresh' },
  openLogDatabase: { type: 'openLogDatabase' },
  today: { type: 'today' },
  yesterday: { type: 'yesterday' },
  thisRun: { type: 'thisRun' },
  day: { type: 'day', day: '2026-10-05' },
  range: { type: 'range', from: '2026-10-05', to: '2026-10-06' },
  expand: { type: 'expand', index: 0 },
  collapse: { type: 'collapse', index: 0 },
  historyRendered: { type: 'historyRendered', blocks: 1 },
};

additional('the side panel and the Logs page load the switch first, then their own scripts, all by the nonce; the two halves of Logs share no message', () => {
  const scripts = (page: 'side' | 'logs'): (string | undefined)[] => {
    const html = panelShell({ nonce: '0123456789abcdef0123456789abcdef', media: (file) => `https://x/media/${file}`, kit: (file) => `https://x/kit/${file}`, page });
    assert.ok(html.indexOf('https://x/kit/kit.css') < html.indexOf('https://x/media/panel.css'), 'the page may change the looks of the kit');
    return [...html.matchAll(/<script nonce="0123456789abcdef0123456789abcdef" src="https:\/\/x\/((?:media|kit)\/[a-z]+\.js)">/g)].map((m) => m[1]);
  };
  assert.deepEqual([scripts('side'), scripts('logs')], [['media/machines.js', 'media/side.js'], ['kit/kit.js', 'media/machines.js', 'media/panel.js', 'media/logs.js']]);
  for (const message of Object.values(LOGS_MESSAGES)) {
    assert.deepEqual(parseLogsMessage(message), message);
    assert.equal(parsePageMessage(message), undefined, message.type);
  }
});
