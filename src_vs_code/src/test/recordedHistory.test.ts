import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import type { JsonObject, ReadOutcome, VerbOutcome } from '../client/outcome';
import { sourceIdOf, type SourceId } from '../client/storeVerbs';
import type { HistoryRead } from '../client/verbs';
import type { CollectorView, MachineLog } from '../logDatabase/collector';
import { knownSources, rolesOf, type LogMachine, type LogRole } from '../logDatabase/logMachines';
import { StoreClient, type StoreAnswer } from '../logDatabase/storeClient';
import { LogsController } from '../logsPage/logsController';
import { RecordedHistory } from '../logsPage/recordedHistory';
import type { ProcessResult } from '../process/runner';
import { MachineChoice } from '../servers/machineChoice';
import { serverKey, type Machine } from '../servers/machines';
import type { ServerState } from '../servers/serversHost';
import { sshHostsOf } from '../servers/sshHosts';
import { parseSwitchMessage, switchView } from '../servers/switchView';
import { MapStore } from './support/memento';
import { answered, headBody } from './support/outcomes';
import { Element, runPageScript } from './support/pageHarness';
import { EXTENSION_ROOT, goldenFile } from './support/paths';
import { exited, refused } from './support/recordingRunner';
import { additional, critical } from './support/suites';

/** The history of the Logs page from the log database (#285): who is asked, whose runs they are, and what the page says of it. */

const NOW = Date.parse('2027-01-01T12:00:00Z');
const COLLECTED = '2027-01-01T11:45:00Z';
const id = (n: number): SourceId => sourceIdOf(`00000000-0000-4000-8000-00000000000${n}`) ?? assert.fail();
const source = (n: number, name: string, more: JsonObject = {}): JsonObject => ({ id: id(n), name, side: 'wsl', collected: COLLECTED, first: '2026-08-01T12:00:00Z', conflicts: 0, ...more });
const FRESH: HistoryRead = { read: 'runs', from: '2027-01-01T00:00:00Z', to: '2027-01-02T00:00:00Z' };
const PAST: HistoryRead = { read: 'runs', from: '2026-12-30T00:00:00Z', to: '2026-12-31T00:00:00Z' };
const RUN: HistoryRead = { read: 'runsShow', runId: '20270101T100000Z-1' };

const PC2 = { id: 'pc-2', name: 'office-pc', sources: [source(7, 'far', { first: undefined, since: '2026-11-03T12:00:00Z' }), source(8, 'both', { collected: '2026-12-01T00:00:00Z' }), source(2, 'web')] };
const PC3 = { id: 'pc-3', name: 'lab-pc', problem: 'its part is damaged', sources: [source(8, 'both'), source(7, 'far', { first: undefined, since: '2026-09-03T12:00:00Z' })] };
const DATABASE: JsonObject = {
  sources: [source(1, 'This WSL (Ubuntu)'), source(2, 'web', { conflicts: 2 }), source(3, 'Windows', { side: 'windows' }), source(4, 'gone')],
  share: { pc: 'pc-1', pcs: [{ id: 'pc-1', name: 'this', sources: [source(1, 'x')] }, PC3, PC2] },
};

/** The listed machines: this WSL (silent until now), `web` (id 2), `clone` (a copy of `web`), and `new`, which nobody collected. */
function machines(): readonly LogMachine[] {
  const server = (name: string, n: number, bootId: string): LogMachine => ({ key: `ssh:${name}`, name, status: { source: { id: id(n), bootId } }, failure: undefined });

  return [{ key: 'wsl', name: 'This WSL', status: undefined, failure: undefined }, { key: 'windows', name: 'Windows', status: { source: { id: id(3) } }, failure: undefined }, server('web', 2, 'x'), server('clone', 2, 'y'), server('new', 5, 'z')];
}

class World {
  readonly asked: string[] = [];
  /** What the page says of the last round. */
  line = '';
  database: JsonObject = DATABASE;
  /** One more listed machine, silent and with the name of this WSL. */
  twin = false;
  /** The id that Windows tells; `undefined` while it did not answer. */
  windowsId: SourceId | undefined = id(3);
  windowsDays = 90;
  store: (request: HistoryRead) => StoreAnswer = () => ({ body: { schemaVersion: 1, from: 'database', state: 'done', detailState: 'present', runs: [] } });
  machine: (request: HistoryRead) => ReadOutcome = (request) => ({ kind: 'read', read: request.read, distro: 'x', body: { from: 'machine', state: 'done', detailState: 'present', runs: [] } });
  readonly choice = new MachineChoice({ durable: new MapStore(), servers: () => sshHostsOf(['web', 'clone', 'new']).map((alias) => ({ alias }) as ServerState), log: assert.fail });
  readonly history = new RecordedHistory({
    collected: () => this.view(), choice: this.choice, status: (): VerbOutcome => answered('status', headBody('status')), wallNow: () => NOW,
    store: { read: (of, shared, request) => { this.asked.push(`database ${of.slice(-1)}${shared ? ' shared' : ''} ${request.read}`); return Promise.resolve(this.store(request)); } },
    readMachine: (request) => { this.asked.push(`machine ${request.read}`); return Promise.resolve(this.machine(request)); },
    windows: { status: () => answered('status', { ...headBody('status'), limits: { historyRetentionDays: this.windowsDays } }), read: (request) => { this.asked.push(`windows ${request.read}`); return Promise.resolve(this.machine(request)); } },
  });

  private view(): CollectorView {
    const told = machines().map((one) => (one.key === 'windows' ? { ...one, status: this.windowsId && { source: { id: this.windowsId } } } : one));
    const listed = [...told, ...(this.twin ? [{ key: serverKey('twin'), name: 'This WSL (Ubuntu)', status: undefined, failure: undefined }] : [])];
    const roles = rolesOf(listed, knownSources(this.database));

    return { machines: listed.map((machine): MachineLog => ({ machine, role: roles.get(machine.key) as LogRole, collecting: false, failure: undefined })), database: this.database, failure: undefined };
  }

  /** Who was asked for one round, in order, and where its answer is from. */
  async from(request: HistoryRead): Promise<readonly unknown[]> {
    this.asked.length = 0;
    const [outcome] = request.read === 'runsShow' ? [await this.history.read(request)] : await this.round([request]);

    return [...this.asked, outcome?.kind === 'read' ? outcome.body.from : 'failed'];
  }

  async round(requests: readonly HistoryRead[]): Promise<readonly ReadOutcome[]> {
    const { outcomes, origin } = await this.history.round(requests);
    this.line = origin();

    return outcomes;
  }

  buttons(): readonly string[] {
    const listed: readonly Machine[] = machines().filter(({ key }) => key !== 'windows').map(({ name }) => ({ key: name === 'This WSL' ? 'wsl' : serverKey(name as never), name, kind: 'server', level: 'ok', line: '' }));

    return this.history.machines(switchView(listed, this.choice.key(), 'now')).machines.map(({ name, selected }) => `${name}${selected ? ' *' : ''}`);
  }
}

const silent = (request: HistoryRead): ReadOutcome => ({ kind: 'serverFailed', server: 'web', reason: 'it can not be reached', read: request.read });
const BROKEN: StoreAnswer = { kind: 'unusable', reason: 'the database is damaged' };

critical('one place answers a period: the machine for what was not collected yet, the database for the rest, and the other one only when it can answer in full', async () => {
  const w = new World();
  w.choice.choose('ssh:web');
  assert.deepEqual(await w.from(FRESH), ['machine runs', 'machine']);
  assert.equal(w.line, 'From the machine itself.');
  assert.deepEqual(await w.from(PAST), ['database 2 runs', 'database']);
  assert.match(w.line, /^From the log database, collected 15 min ago\. Runs of this machine .* records: 2\./);
  const straddling: HistoryRead = { read: 'logs', from: '2026-08-01T00:00:00Z', to: '2027-01-02T00:00:00Z' };
  assert.deepEqual(await w.from(straddling), ['database 2 logs', 'database']);
  assert.match(w.line, /Later runs are not in it\./);

  w.store = () => BROKEN;
  assert.deepEqual(await w.from(PAST), ['database 2 runs', 'machine runs', 'machine']);
  assert.match(w.line, /^From the machine itself\. .*the database is damaged/);
  assert.deepEqual(await w.from(straddling), ['database 2 logs', 'failed'], 'the machine would answer with fewer runs and nobody would see it');

  const off = new World();
  off.choice.choose('ssh:web');
  off.machine = (request) => (request.read === 'runs' ? silent(request) : { kind: 'read', read: request.read, distro: 'x', body: { from: 'machine' } });
  const both = await off.round([{ ...FRESH, read: 'logs' }, FRESH]);
  assert.deepEqual(both.map((one) => (one.kind === 'read' ? one.body.from : 'failed')), ['database', 'database'], 'the sums and the list are of one place');
  assert.match(off.line, /Later runs are not in it\. .*it can not be reached/);
});

critical('one run: the database first, and the machine when the database fails, does not know it, or lost its details', async () => {
  const w = new World();
  w.choice.choose('ssh:web');
  assert.deepEqual(await w.from(RUN), ['database 2 runsShow', 'database']);
  for (const answer of [BROKEN, { body: { state: 'unknown', from: 'database' } }, { body: { state: 'done', detailState: 'lost', from: 'database' } }]) {
    w.store = () => answer;
    assert.deepEqual(await w.from(RUN), ['database 2 runsShow', 'machine runsShow', 'machine']);
  }
  w.machine = silent;
  assert.deepEqual(await w.from(RUN), ['database 2 runsShow', 'machine runsShow', 'database'], 'a run without its details is better than nothing');
  w.store = () => ({ body: { state: 'unknown' } });
  assert.deepEqual(await w.from(RUN), ['database 2 runsShow', 'machine runsShow', 'failed'], 'not "no such run": the machine was not reached');
});

critical('an answer that comes late: no other machine is asked instead, and the line of the shown period stays', async () => {
  const w = new World();
  w.choice.choose('ssh:web');
  w.store = () => BROKEN;
  for (const request of [RUN, PAST]) {
    w.asked.length = 0;
    const late = request === RUN ? w.history.read(request) : w.history.round([request]);
    w.choice.choose(w.choice.key() === 'ssh:web' ? 'ssh:new' : 'ssh:web');
    await late;
    w.choice.choose('ssh:web');
    assert.deepEqual(w.asked.filter((one) => one.startsWith('machine')), [], request.read);
  }

  const waiting: (() => void)[] = [];
  const logs = new LogsController({
    durable: new MapStore(), read: (request) => w.history.read(request), machine: () => w.history.key(), status: () => answered('status', headBody('status')), wallNow: () => NOW, post: () => undefined,
    round: (requests) => new Promise((resolve) => { const name = `round ${waiting.length}`; waiting.push(() => { resolve({ outcomes: requests.map(silent), origin: () => name }); }); }),
  });
  const first = logs.receive({ type: 'today' });
  await new Promise(setImmediate);
  const second = logs.receive({ type: 'yesterday' });
  await new Promise(setImmediate);
  assert.equal(logs.view().origin, '', 'nothing is read yet');
  waiting[1]?.();
  await second;
  waiting[0]?.();
  await first;
  assert.equal(logs.view().origin, 'round 1');
});

critical('nobody gets the runs of another machine: a copy and a machine that was never collected are asked themselves, and the same name alone is said', async () => {
  const w = new World();
  for (const key of ['ssh:clone', 'ssh:new'] as const) {
    w.choice.choose(key);
    assert.deepEqual([await w.from(PAST), w.history.state().known], [['machine runs', 'machine'], false], key);
  }
  w.choice.choose('wsl');
  assert.deepEqual(await w.from(PAST), ['database 1 runs', 'database']);
  assert.match(w.line, /collected under its name/);
  w.twin = true;
  assert.deepEqual([await w.from(PAST), w.buttons().includes('This WSL (Ubuntu)')], [['machine runs', 'machine'], true], 'two silent machines with that name: it is neither');
  w.twin = false;
  w.database = { sources: [source(6, 'This WSL (Ubuntu)', { side: 'windows' })] };
  assert.deepEqual(await w.from(PAST), ['machine runs', 'machine'], 'Windows is no distribution');
});

critical('machines that only the database has get a button each, with the history alone, until a listed machine is chosen', async () => {
  const w = new World();
  assert.deepEqual(w.buttons(), ['This WSL *', 'Windows', 'web', 'clone', 'new', 'gone', 'both (office-pc)', 'far (office-pc)']);
  w.history.choose({ type: 'recorded', key: `log:${id(9)}` });
  assert.equal(w.history.key(), 'wsl', 'the switch does not show it');
  w.history.choose({ type: 'recorded', key: `log:${id(4)}` });
  assert.ok(w.buttons().includes('gone *') && w.buttons().includes('This WSL'));
  const { tab, tabs, line } = w.history.machines(switchView([], 'wsl', 'now'));
  assert.deepEqual([tab, tabs.map((one) => one.id), line], ['history', ['history'], 'Collected 15 min ago']);
  w.store = () => BROKEN;
  assert.deepEqual([await w.from(FRESH), w.history.status()], [['database 4 runs', 'failed'], undefined], 'this WSL is not asked for the runs of another machine');

  assert.ok(w.history.chooseSource(id(7)));
  assert.deepEqual(await w.from(PAST), ['database 7 shared runs', 'failed']);
  assert.ok(w.history.chooseSource(id(2)));
  assert.equal(w.history.key(), 'ssh:web', 'it has a button of its own');
  assert.ok(!w.history.chooseSource(id(9)), 'nobody has it');
  assert.ok(w.history.chooseSource(id(4)));
  w.database = { sources: [] };
  assert.equal(w.history.key(), 'ssh:web', 'it is gone');
  w.database = DATABASE;
  assert.equal(w.history.key(), 'ssh:web', 'and does not take the page back');
  assert.ok(w.history.chooseSource(id(4)));
  w.choice.choose('ssh:web');
  assert.equal(w.history.key(), 'ssh:web', 'the side panel chose');
});

critical('Windows is one machine with its collected runs: it is asked itself or its part of the database, never this WSL, and a run of it opens there', async () => {
  const w = new World();
  w.history.choose({ type: 'windows' });
  assert.deepEqual([w.history.key(), w.history.key(), w.buttons().filter((name) => name.startsWith('Windows'))], ['windows', 'windows', ['Windows *']]);
  assert.deepEqual([await w.from(FRESH), await w.from(PAST)], [['windows runs', 'machine'], ['database 3 runs', 'database']]);
  w.store = () => BROKEN;
  assert.deepEqual([await w.from(PAST), await w.from(RUN)], [['database 3 runs', 'windows runs', 'machine'], ['database 3 runsShow', 'windows runsShow', 'machine']]);
  w.windowsDays = 7;
  const old: HistoryRead = { read: 'runs', from: '2026-12-20T00:00:00Z', to: '2026-12-21T00:00:00Z' };
  assert.deepEqual(await w.from(old), ['database 3 runs', 'failed'], 'Windows keeps 7 days, whatever this WSL keeps');
  w.choice.choose('wsl');
  assert.deepEqual([w.history.key(), w.buttons().includes('Windows *')], ['wsl', false], 'the side panel chose');

  assert.ok(w.history.chooseSource(id(3)));
  assert.equal(w.history.key(), 'windows', 'Show runs of Windows opens its own row');
  w.history.choose({ type: 'recorded', key: `log:${id(9)}` });
  assert.equal(w.history.key(), 'windows', 'a machine that is gone takes the page from nobody');
  assert.ok(w.history.chooseSource(id(4)));
  assert.equal(w.history.state().windows, false);
});

critical('Windows that does not tell its id gets the one Windows of the database, never one of two, and never a server with that name', async () => {
  const w = new World();
  w.windowsId = undefined;
  w.history.choose({ type: 'windows' });
  assert.deepEqual(await w.from(PAST), ['database 3 runs', 'database']);
  assert.match(w.line, /collected under its name/);
  w.database = { sources: [source(3, 'Windows', { side: 'windows' }), source(4, 'Windows', { side: 'windows' })] };
  assert.deepEqual([await w.from(PAST), w.buttons().filter((name) => name.startsWith('Windows')).length], [['windows runs', 'machine'], 3]);
  w.windowsId = id(4);
  assert.deepEqual([await w.from(PAST), w.buttons().filter((name) => name.startsWith('Windows')).length], [['database 4 runs', 'database'], 2], 'the former id stays as saved runs');
  assert.ok(w.history.chooseSource(id(3)) && w.history.state().windows);
  w.database = { sources: [source(6, 'Windows')] };
  w.windowsId = undefined;
  w.history.choose({ type: 'windows' });
  assert.deepEqual(await w.from(PAST), ['windows runs', 'machine'], 'that one is a server');
});

critical('the question to the database: fixed words, a checked id, and nothing at all for a value that no daemon writes', async () => {
  const asked: string[] = [];
  let answer: ProcessResult = exited(0, '{"schemaVersion":1}');
  const store = new StoreClient({ runner: ({ args }) => { asked.push(args.join(' ')); return Promise.resolve(answer); }, exe: () => 'x.exe', timeoutMs: () => 1, wholeMs: () => 1 });
  await store.read(id(1), false, RUN);
  await store.read(id(1), true, PAST);
  const bad = await store.read(id(1), false, { read: 'runsShow', runId: '--shared' });
  assert.deepEqual(asked, [`store read --source ${id(1)} runs show 20270101T100000Z-1 --json`, `store read --source ${id(1)} --shared runs --from 2026-12-30T00:00:00Z --to 2026-12-31T00:00:00Z --json`]);
  assert.ok('reason' in bad);
  answer = refused(2, 'no runs of the machine were collected');
  assert.deepEqual(await store.read(id(1), false, PAST), { kind: 'refused', reason: 'no runs of the machine were collected' });
  assert.deepEqual(parseSwitchMessage({ type: 'machine', key: `shared:${id(1)}` }), { type: 'recorded', key: `shared:${id(1)}` });
  assert.deepEqual([`log:--shared`, `logs:${id(1)}`, `log:${id(1)} `].map((key) => parseSwitchMessage({ type: 'machine', key })), [undefined, undefined, undefined]);
});

additional('the page: days back to the first collected run, the line of the source, lost details marked, and the way to the log database', async () => {
  const w = new World();
  const runs = goldenFile('runs-local-day.json') as { runs: JsonObject[] };
  w.store = (request) => ({ body: request.read === 'runs' ? { ...runs, runs: runs.runs.map((run, i) => (i === 0 ? { ...run, detailState: 'lost' } : run)) } : goldenFile('logs-local-day.json') });
  w.history.choose({ type: 'recorded', key: `log:${id(4)}` });
  let opened = 0;
  const logs = new LogsController({
    durable: new MapStore(), read: (request) => w.history.read(request), round: (requests) => w.history.round(requests), recorded: () => w.history.state(), openLogDatabase: () => { opened += 1; },
    machine: () => w.history.key(), status: () => w.history.status(), wallNow: () => NOW, post: () => undefined,
  });
  await logs.receive({ type: 'today' });
  await logs.receive({ type: 'openLogDatabase' });
  const view = logs.view();
  assert.equal(view.picker.min, '2026-08-01');
  assert.match(view.periods[0]?.reason ?? '', /does not say which cleanup/);
  const root = new Element('MAIN');
  const page = runPageScript(fs.readFileSync(path.join(EXTENSION_ROOT, 'media', 'logs.js'), 'utf8'), { logs: root });
  page.message({ type: 'history', view: structuredClone(view) });
  assert.match(root.one('p[data-origin]').textContent, /^From the log database, collected 15 min ago\. Later runs are not in it\.$/);
  assert.match(root.one('tr[data-run="0"]').textContent, /its details are lost/);
  page.click(root.one('button[data-action="log-database"]'));
  assert.deepEqual([page.posted.at(-1), opened], [{ type: 'openLogDatabase' }, 1]);

  w.history.choose({ type: 'recorded', key: `shared:${id(7)}` });
  assert.equal(logs.view().picker.min, '2026-09-03', 'of a machine of other PCs the start of its first collection is known');
});
