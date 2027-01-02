import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import type { JsonObject } from '../client/outcome';
import { NEW_ID_COMMAND } from '../install/installCommand';
import type { InstallPrompt, TerminalSpec } from '../install/installFlow';
import type { CollectorView, MachineLog } from '../logDatabase/collector';
import { Copier } from '../logDatabase/copier';
import type { LogRole } from '../logDatabase/logMachines';
import { StoreClient } from '../logDatabase/storeClient';
import { storeStatusOf } from '../logDatabase/storeStatus';
import { LogPageController } from '../logPage/logPageController';
import { parseLogPageMessage } from '../logPage/logPageMessages';
import type { LogPageView } from '../logPage/logPageView';
import type { ProcessResult, Runner } from '../process/runner';
import { ManualClock } from './support/manualClock';
import { Element, runPageScript } from './support/pageHarness';
import { EXTENSION_ROOT } from './support/paths';
import { exited, refused } from './support/recordingRunner';
import { additional, critical } from './support/suites';

/** The page "Log database" and the scheduled copy (#285): what is asked, what is started, and what the page then says. */

const HOUR = 3_600_000;
const START = Date.parse('2027-01-02T12:00:00Z');
const ONE = '00000000-0000-4000-8000-000000000001';
const TWO = '00000000-0000-4000-8000-000000000002';
const HERE = 'C:\\Users\\me\\AppData\\Local\\wsl-care\\history\\history.db';
const NAS = 'N:\\logs';

function log(key: MachineLog['machine']['key'], role: LogRole, more: Partial<MachineLog> = {}): MachineLog {
  return { machine: { key, name: key.replace('ssh:', ''), status: undefined, failure: undefined }, role, collecting: false, failure: undefined, ...more };
}

/** The daemon's database as far as the page can tell, the person's answers, and everything that was started. */
class World {
  database: JsonObject | undefined = { schemaVersion: 1, file: HERE, exists: true, bytes: 14_000_000, old: [], sources: [{ id: ONE, name: 'web', runs: 42, collected: '2027-01-02T11:58:00Z', first: '2026-10-02T10:00:00Z' }], share: { pcs: [] } };
  machines: readonly MachineLog[] = [log('ssh:web', { kind: 'collect', id: ONE as never })];
  failure: string | undefined;
  readonly started: string[] = [];
  readonly prompts: InstallPrompt[] = [];
  readonly terminals: TerminalSpec[] = [];
  readonly told: string[] = [];
  readonly answers = new Map<string, ProcessResult | (() => Promise<ProcessResult>)>();
  readonly clock = new ManualClock();
  folder: string | undefined = NAS;
  /** The answers to the questions, in order; then always yes. */
  yes: boolean[] = [];
  hours = 24;
  focused = true;
  again: string[] = [];

  private readonly runner: Runner = ({ args }) => {
    this.started.push(args.slice(1).join(' '));
    const given = this.answers.get(args[1] ?? '');
    this.apply(args);

    return given === undefined ? Promise.resolve(exited(0, '{"schemaVersion":1}')) : typeof given === 'function' ? given() : Promise.resolve(given);
  };
  readonly store = new StoreClient({ runner: this.runner, exe: () => 'C:\\ext\\bin\\wsl-care.exe', timeoutMs: () => 1, wholeMs: () => 1 });
  private readonly collector = { view: (): CollectorView => ({ machines: this.machines, database: this.database, failure: this.failure }), refresh: () => Promise.resolve(), look: () => Promise.resolve() };
  readonly copier = new Copier({
    store: this.store, share: () => storeStatusOf(this.database).share, refresh: () => Promise.resolve(), focused: () => this.focused, now: this.clock.nowMs, wallNow: () => START + this.clock.now,
    copyMs: () => this.hours * HOUR, every: (ms, run) => this.clock.every(ms, run), log: (line) => { this.told.push(line); },
  });
  readonly page = new LogPageController({
    collector: this.collector, copier: this.copier, store: this.store, post: () => undefined, wallNow: () => START + this.clock.now, openMachines: () => { this.started.push('machines page'); }, showRuns: (id) => { this.started.push(`runs of ${id.slice(-1)}`); },
    copyHours: () => this.hours, saveCopyHours: (hours) => { this.hours = hours; return Promise.resolve(); },
    newIdTerminal: (key, name) => Promise.resolve({ name, shellPath: 'ssh.exe', shellArgs: [key, ...NEW_ID_COMMAND], env: {} }), readAgain: (key) => { this.again.push(key); return Promise.resolve(); },
    ui: {
      confirm: (prompt) => { this.prompts.push(prompt); return Promise.resolve(this.yes.shift() ?? true); },
      pickFolder: () => Promise.resolve(this.folder), pickDatabase: () => Promise.resolve(this.folder),
      reveal: (file) => { this.started.push(`show ${file}`); }, run: (spec) => { this.terminals.push(spec); return Promise.resolve(0); },
    },
  });

  put(change: JsonObject): void {
    this.database = { ...this.database, ...change };
  }

  press(type: string, more: object = {}): Promise<void> {
    return this.page.receive({ type, ...more });
  }

  private apply([, verb, , to]: readonly string[]): void {
    if (this.answers.has(verb ?? '')) {
      return;
    }
    if (verb === 'move') {
      this.put({ file: `${to ?? ''}\\history.db`, old: [HERE] });
    }
    if (verb === 'share') {
      this.put({ share: to === undefined ? { pcs: [] } : { folder: to, pcs: [] } });
    }
    if (verb === 'copy') {
      this.put({ share: { folder: storeStatusOf(this.database).share?.folder ?? '', copied: new Date(START + this.clock.now).toISOString(), pcs: [] } });
    }
  }
}

critical('the copy to the shared folder runs when the last one is old enough, rests after a failure, and never runs without a folder or a schedule', async () => {
  const w = new World();
  await w.copier.look();
  assert.deepEqual(w.started, [], 'no folder');
  w.put({ share: { folder: NAS, copied: new Date(START - 23 * HOUR).toISOString(), pcs: [] } });
  await w.copier.look();
  w.hours = 0;
  w.clock.advance(HOUR);
  await w.copier.look();
  assert.deepEqual(w.started, [], 'not old enough, then only by the button');
  w.hours = 24;
  w.focused = false;
  await w.copier.look();
  assert.deepEqual(w.started, [], 'another window has the focus');
  w.focused = true;
  w.answers.set('copy', refused(75, 'a copy to the shared folder is running'));
  await w.copier.look();
  assert.deepEqual([w.started, w.told, w.copier.view().failure], [['copy'], [], undefined], 'another window copies: no failure');
  w.answers.set('copy', refused(2, 'the folder does not answer'));
  await w.copier.look();
  await w.copier.look();
  assert.deepEqual([w.started.length, w.told.length, w.copier.view().failure], [2, 1, 'the folder does not answer'], 'it rests');
  w.answers.clear();
  await Promise.all([w.press('copy'), w.copier.copy()]);
  assert.deepEqual([w.started.length, w.copier.view().failure], [3, undefined], 'the button does not wait, and two at once are one');
  await w.copier.look();
  assert.equal(w.started.length, 3);
});

critical('a copy that could not replace the shared database is told as a failure, and tried again without waiting for the next day', async () => {
  const w = new World();
  w.put({ share: { folder: NAS, copied: new Date(START - 25 * HOUR).toISOString(), pcs: [] } });
  w.answers.set('copy', exited(0, '{"schemaVersion":1,"notReplaced":"denied"}'));
  await w.copier.look();
  w.put({ share: { folder: NAS, copied: new Date(START).toISOString(), pcs: [] } });
  assert.match(w.page.view().share.line, /^The last copy did not work: the shared database in the folder is still the one before: denied\. Nothing is lost/);

  w.answers.clear();
  w.clock.advance(HOUR);
  await w.copier.look();
  assert.deepEqual([w.started.length, w.copier.view().failure], [2, undefined]);
});

critical('a move asks first, and the old files go only after a second yes and only when they are the ones that the question named', async () => {
  const w = new World();
  w.yes = [true, false];
  await w.press('move');
  assert.deepEqual(w.started, [`move --to ${NAS}`]);
  assert.match(w.prompts[0]?.message ?? '', /^Move the database of 14\.0 MB to N:\\logs\?$/);
  assert.ok(w.prompts[1]?.detail.includes(HERE));
  assert.equal(w.page.view().pc.old, HERE);

  w.yes = [true];
  await w.press('discard');
  assert.deepEqual(w.started.slice(1), ['discard']);

  const two = new World();
  two.put({ old: [HERE] });
  const asking = two.press('discard');
  two.put({ old: [HERE, 'D:\\other\\history.db'] });
  await asking;
  assert.deepEqual(two.started, []);
  assert.match(two.page.view().notice, /changed meanwhile, so nothing was removed/);
});

critical('without a yes nothing starts, a refused folder is not copied to, one action runs at a time, and the buttons are free again after every end', async () => {
  const w = new World();
  w.put({ old: [HERE], share: { folder: NAS, pcs: [] } });
  for (const type of ['move', 'restore', 'discard', 'choose', 'stopSharing']) {
    w.yes = [false];
    await w.press(type);
  }
  w.folder = undefined;
  await w.press('move');
  assert.deepEqual([w.started, w.prompts.length, w.page.view().free], [[], 5, true]);

  w.folder = 'N:\\other';
  w.answers.set('share', refused(2, 'the folder can not be written'));
  await w.press('choose');
  assert.deepEqual([w.started, w.page.view().notice, w.page.view().free], [['share --to N:\\other'], 'The folder was not chosen: the folder can not be written', true]);
  w.answers.set('share', () => Promise.reject(new Error('defect')));
  await Promise.all([w.press('choose'), w.press('stopSharing')]);
  assert.deepEqual([w.started.length, w.page.view().free], [2, true]);

  w.answers.clear();
  let end: (result: ProcessResult) => void = () => undefined;
  w.answers.set('copy', () => new Promise((resolve) => { end = resolve; }));
  const copying = w.copier.copy();
  await w.press('stopSharing');
  assert.match(w.page.view().notice, /a copy to the folder is running/);
  end(exited(0, '{"schemaVersion":1}'));
  await copying;
  assert.ok(!w.started.includes('share --off'));

  const two = new World();
  two.put({ share: { folder: NAS, pcs: [] } });
  two.answers.set('share', () => two.copier.look().then(() => exited(0, '{"schemaVersion":1}')));
  await two.press('stopSharing');
  assert.deepEqual(two.started, ['share --off'], 'no copy starts by itself while the folder changes');
});

critical('a new id is started only for a machine that the page shows as a copy, with a fixed command, and the machine is read again', async () => {
  const w = new World();
  w.machines = [log('ssh:web', { kind: 'collect', id: ONE as never }), log('ssh:clone', { kind: 'copy', of: 'web' })];
  await w.press('renew', { key: 'ssh:web' });
  await w.press('renew', { key: 'ssh:gone' });
  assert.deepEqual([w.prompts, w.terminals], [[], []]);
  w.yes = [false];
  await w.press('renew', { key: 'ssh:clone' });
  assert.equal(w.terminals.length, 0);
  const asking = w.press('renew', { key: 'ssh:clone' });
  const copies = w.machines;
  w.machines = [log('ssh:clone', { kind: 'collect', id: TWO as never })];
  await asking;
  assert.equal(w.terminals.length, 0, 'another window gave it a new id while the question was open');
  w.machines = copies;
  await w.press('renew', { key: 'ssh:clone' });
  assert.deepEqual([w.terminals.map(({ shellArgs }) => shellArgs.at(-1)), w.again], [['/opt/wsl-care/bin/wsl-care source renew'], ['ssh:clone']]);
  assert.equal(w.page.view().noticeLevel, 'ok');
});

critical('the page says why each machine is not collected, and a damaged database can still be restored', async () => {
  const w = new World();
  w.machines = [
    log('ssh:web', { kind: 'collect', id: ONE as never }), log('ssh:off', { kind: 'silent' }, { machine: { key: 'ssh:off', name: 'off', status: undefined, failure: 'ssh could not connect' } }),
    log('ssh:old', { kind: 'tooOld' }), log('ssh:lan', { kind: 'same', as: 'web' }), log('ssh:clone', { kind: 'copy', of: 'web' }),
  ];
  w.put({ sources: [{ id: ONE, name: 'web', runs: 42, withoutDetail: 1, collected: '2027-01-02T11:58:00Z' }, { id: TWO, name: 'sold', runs: 3 }] });
  const rows = (): readonly (readonly string[])[] => w.page.view().rows.map(({ name, collected, runs, state, action }) => [name, collected, runs, state, action]);
  assert.deepEqual(rows(), [
    ['web', '2 min ago', '42', '1 run has no details', ''], ['off', 'never', '0', 'does not answer: ssh could not connect', ''], ['old', 'never', '0', 'its daemon is too old', 'update'],
    ['lan', 'never', '0', 'the same machine as web, collected once', ''], ['clone', 'never', '0', 'has the same id as web: it is a copy of it, and is not collected', 'renew'],
    ['sold', 'never', '3', 'no longer in the list; its runs are kept', ''],
  ]);
  w.failure = 'the database is damaged';
  const { pc, free } = w.page.view();
  assert.deepEqual([pc.line, pc.readable, free], ['the database is damaged', false, true]);
  await w.press('restore');
  assert.deepEqual(w.started, [`merge --from ${NAS}`]);
});

critical('*Show runs* is offered for a machine that the database has and for another PC, and opens nothing that the page does not show', async () => {
  const w = new World();
  w.machines = [...w.machines, log('ssh:new', { kind: 'empty' })];
  w.put({ share: { folder: NAS, pc: ONE, pcs: [{ id: TWO, name: 'office-pc', sources: [{ id: ONE, name: 'web' }, { id: TWO, name: 'server-c' }] }] } });
  const { rows, others } = w.page.view();
  assert.deepEqual([rows.map(({ source }) => source), others.map(({ source }) => source)], [[ONE, ''], [TWO]], 'of the other PC the machine that is not collected here');
  for (const id of [ONE, TWO, '00000000-0000-4000-8000-000000000003']) {
    await w.press('showRuns', { id });
  }
  assert.deepEqual(w.started, ['runs of 1', 'runs of 2']);
});

critical('while a copy works, the card says so and how many PCs share the folder', async () => {
  const w = new World();
  w.put({ share: { folder: NAS, pc: ONE, pcs: [] } });
  let end: (result: ProcessResult) => void = () => undefined;
  w.answers.set('copy', () => new Promise((resolve) => { end = resolve; }));
  const copying = w.press('copy');
  await Promise.resolve();
  assert.equal(w.page.view().share.line, 'Copying now… 1 PC in it.');
  end(exited(0, '{"schemaVersion":1}'));
  await copying;
});

critical('a message outside the closed set starts nothing', () => {
  for (const good of [{ type: 'move' }, { type: 'hours', hours: 6 }, { type: 'renew', key: 'ssh:web' }, { type: 'showRuns', id: ONE }]) {
    assert.deepEqual(parseLogPageMessage(good), good);
  }
  for (const bad of [null, 'move', { type: 'move', to: 'C:\\x' }, { type: 'hours', hours: 1 }, { type: 'hours' }, { type: 'renew', key: 'windows' }, { type: 'showRuns', id: '--shared' }, { type: 'renew', key: 'ssh:-oProxyCommand=x' }, { type: 'constructor' }]) {
    assert.equal(parseLogPageMessage(bad), undefined);
  }
});

additional('the page draws the view and sends which button was pressed', () => {
  const w = new World();
  w.machines = [log('ssh:clone', { kind: 'copy', of: 'web' })];
  w.put({ share: { folder: NAS, pc: ONE, pcs: [{ id: ONE, name: 'this-pc', sources: [] }, { id: TWO, name: 'office-pc', sources: [{ id: TWO, name: 'server-c', collected: '2027-01-02T10:00:00Z' }] }] } });
  const view: LogPageView = w.page.view();
  const root = new Element('MAIN');
  const page = runPageScript(fs.readFileSync(path.join(EXTENSION_ROOT, 'media', 'logPage.js'), 'utf8'), { 'log-database': root });
  page.message({ type: 'logDatabase', view });
  const text = root.textContent;
  for (const part of ['14.0 MB', HERE, 'Nothing was copied yet. 2 PCs in it.', 'office-pc', '1 machine: server-c. Collected 2.0 h ago.', 'it is a copy of it', 'Show runs of server-c']) {
    assert.ok(text.includes(part), part);
  }
  for (const selector of ['[data-act="hours 6"]', '[data-act="renew ssh:clone"]', '[data-act="stopSharing"]', `[data-act="runs ${TWO}"]`]) {
    page.click(root.one(selector));
  }
  assert.deepEqual(page.posted.slice(1), [{ type: 'hours', hours: 6 }, { type: 'renew', key: 'ssh:clone' }, { type: 'stopSharing' }, { type: 'showRuns', id: TWO }]);
});
