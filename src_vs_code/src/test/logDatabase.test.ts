import assert from 'node:assert/strict';

import type { JsonObject } from '../client/outcome';
import { WindowsCareClient } from '../client/WindowsCareClient';
import { WslCareClient } from '../client/WslCareClient';
import { Collector } from '../logDatabase/collector';
import { exportFrom } from '../logDatabase/logHost';
import { knownSources, rolesOf, type LogKey, type LogMachine } from '../logDatabase/logMachines';
import { StoreClient } from '../logDatabase/storeClient';
import type { ProcessResult, Runner } from '../process/runner';
import { SshCareClient } from '../servers/SshCareClient';
import { ManualClock } from './support/manualClock';
import { daemonArgv, exited, exitedUtf16, LIST_QUIET, LIST_RUNNING, LIST_VERBOSE, recordingRunner, refused, verboseTable } from './support/recordingRunner';
import { additional, critical } from './support/suites';

/** The collector of the log database (#285): which machines, when, and what goes to each program. */

const MINUTE = 60_000;
const START = Date.parse('2027-01-01T12:00:00Z');
const EXE = 'C:\\ext\\bin\\wsl-care.exe';
const ONE = '00000000-0000-4000-8000-000000000001';
const TWO = '00000000-0000-4000-8000-000000000002';

function machine(key: LogKey, source: JsonObject | undefined, more: Partial<LogMachine> = {}): LogMachine {
  return { key, name: key.replace('ssh:', ''), status: { schemaVersion: 1, ...(source === undefined ? {} : { source }) }, failure: undefined, ...more };
}

const page = (id: string, text = ''): string => JSON.stringify({ schemaVersion: 1, source: { id }, text });

interface World {
  readonly machines: readonly LogMachine[];
  readonly collector: Collector;
  readonly clock: ManualClock;
  /** What was asked of the store and of the machines, in order. */
  readonly asked: string[];
  readonly told: string[];
  readonly collected: Map<string, number>;
  /** An answer of the store instead of the good one. */
  readonly answers: Map<string, ProcessResult>;
  readonly pages: Map<string, string[]>;
  focused: boolean;
}

/** A store that keeps when each machine was collected, and machines that answer the pages of the test. */
function world(machines: readonly LogMachine[]): World {
  const clock = new ManualClock();
  const asked: string[] = [];
  const told: string[] = [];
  const collected = new Map<string, number>();
  const answers = new Map<string, ProcessResult>();
  const pages = new Map<string, string[]>();
  const wallNow = (): number => START + clock.now;
  const status = (): JsonObject => ({ schemaVersion: 1, sources: [...collected].map(([id, at]) => ({ id, name: '', collected: new Date(at).toISOString() })) });
  const runner: Runner = ({ args, stdin }) => {
    const verb = args.slice(0, 2).join(' ');
    asked.push(verb === 'store status' ? 'status' : `${args[1] ?? ''} ${args.at(-1) ?? ''}${stdin === undefined ? '' : ` < ${stdin.toString()}`}`);
    const given = answers.get(args[1] ?? '');
    if (given !== undefined) {
      return Promise.resolve(given);
    }
    if (args[1] === 'add') {
      const body = JSON.parse(stdin?.toString() ?? '') as { source: { id: string }; text: string };
      const more = body.text === 'more';
      if (!more) {
        collected.set(body.source.id, wallNow());
      }
      return Promise.resolve(exited(0, JSON.stringify({ schemaVersion: 1, ...(more ? { next: { schemaVersion: 1, after: 'page 1' } } : {}) })));
    }
    return Promise.resolve(exited(0, JSON.stringify(args[1] === 'status' ? status() : { schemaVersion: 1, held: [] })));
  };
  const made: World = {
    machines, clock, asked, told, collected, answers, pages, focused: true,
    collector: new Collector({
      machines: () => made.machines, store: new StoreClient({ runner, exe: () => EXE, timeoutMs: () => 1, wholeMs: () => 1 }), focused: () => made.focused, now: clock.nowMs, wallNow, collectMs: () => 30 * MINUTE,
      exportRuns: (key, request) => {
        asked.push(`${key} ? ${request.toString()}`);
        const text = pages.get(key)?.shift();
        return Promise.resolve(text === undefined ? { reason: 'the server can not be reached' } : { page: Buffer.from(text) });
      },
      every: (ms, run) => clock.every(ms, run), log: (line) => { told.push(line); },
    }),
  };

  return made;
}

critical('a page goes from the machine into the database, and the next one is asked for until the machine has no more', async () => {
  const w = world([machine('ssh:web', { id: ONE, bootId: 'a' })]);
  w.pages.set('ssh:web', [page(ONE, 'more'), page(ONE)]);
  await w.collector.look();
  assert.deepEqual(w.asked, [
    'status', `request ${ONE}`, 'ssh:web ? {"schemaVersion":1,"held":[]}', `add web < ${page(ONE, 'more')}`, 'ssh:web ? {"schemaVersion":1,"after":"page 1"}', `add web < ${page(ONE)}`, 'status',
  ]);
});

critical('runs are never mixed: a copied server is not collected, one machine with two names is collected once, and a page of another machine is not stored', async () => {
  const first = machine('ssh:a', { id: ONE, bootId: 'x' });
  const roles = (machines: readonly LogMachine[], known: JsonObject = {}): readonly unknown[] => [...rolesOf(machines, knownSources(known)).values()].map((role) => ('of' in role ? `copy of ${role.of}` : 'as' in role ? `same as ${role.as}` : role.kind));
  assert.deepEqual(
    roles([first, machine('ssh:b', { id: ONE, bootId: 'x' }), machine('ssh:c', { id: ONE, bootId: 'y' }), machine('ssh:old', undefined), machine('ssh:new', { bootId: 'z' }), machine('ssh:d', { id: TWO, bootId: 'x' })]),
    ['collect', 'same as a', 'copy of a', 'tooOld', 'empty', 'collect'],
  );
  assert.deepEqual(roles([{ ...first, failure: 'off' }, machine('ssh:b', { id: ONE, bootId: 'x' }), machine('ssh:c', { id: ONE, bootId: 'y' })]), ['silent', 'collect', 'copy of a'], 'the other name of the machine still works');
  const known = { sources: [{ id: ONE, name: 'a', bootId: 'x' }] };
  assert.deepEqual(roles([{ ...first, status: undefined }, machine('ssh:c', { id: ONE, bootId: 'y' })], known), ['silent', 'copy of a'], 'the original did not answer yet, and the database knows it');

  assert.deepEqual(roles([machine('ssh:c', { id: ONE, bootId: 'y' }), { ...first, failure: 'off' }], known), ['copy of a', 'silent'], 'the copy stands before the original');
  assert.deepEqual(roles([machine('ssh:c', { id: ONE, bootId: 'y' }), machine('ssh:a', { id: ONE, bootId: 'z' })], known), ['copy of a', 'collect'], 'also when the original was started again');
  assert.deepEqual(roles([machine('ssh:c', { id: ONE, bootId: 'x' }), machine('ssh:a', { id: ONE, bootId: 'z' })], known), ['copy of a', 'collect'], 'what the original tells now counts, not what the database knows');
  const wsl = { sources: [{ id: ONE, name: 'This WSL (Ubuntu)', bootId: 'x' }] };
  assert.deepEqual(roles([{ ...machine('wsl', undefined, { name: 'This WSL' }), status: undefined }, machine('ssh:c', { id: ONE, bootId: 'y' })], wsl), ['silent', 'copy of This WSL']);

  const w = world([first]);
  w.pages.set('ssh:a', [page(TWO)]);
  await w.collector.look();
  assert.ok(w.asked.every((line) => !line.startsWith('add')));
  assert.match(w.collector.view().machines[0]?.failure ?? '', /its id changed/);
});

critical('a machine is collected again when the DATABASE says that its last collection is old, and only in the window with the focus', async () => {
  const w = world([machine('ssh:web', { id: ONE })]);
  w.collected.set(ONE, START - 20 * MINUTE);
  await w.collector.look();
  assert.deepEqual(w.asked, ['status'], 'another window collected it 20 minutes ago');
  w.clock.advance(9 * MINUTE);
  await w.collector.look();
  assert.equal(w.asked.length, 1);
  w.clock.advance(MINUTE);
  w.focused = false;
  await w.collector.look();
  assert.equal(w.asked.length, 1);
  w.focused = true;
  w.pages.set('ssh:web', [page(ONE)]);
  await Promise.all([w.collector.look(), w.collector.look()]);
  assert.equal(w.asked.filter((line) => line.startsWith('add')).length, 1, 'one round at a time');
});

critical('the database is read once when no machine can be collected, so the page has something to show', async () => {
  const w = world([machine('ssh:off', undefined, { status: undefined })]);
  w.collected.set(ONE, START);
  await w.collector.look();
  await w.collector.look();
  assert.deepEqual(w.asked, ['status']);
  assert.ok(w.collector.view().database !== undefined);
});

critical('a machine that fails does not stop the others and is told once; a busy database is no failure, and a broken one ends the round', async () => {
  const w = world([machine('ssh:off', { id: ONE }), machine('ssh:web', { id: TWO })]);
  w.pages.set('ssh:web', [page(TWO)]);
  await w.collector.look();
  w.clock.advance(5 * MINUTE);
  await w.collector.look();
  assert.equal(w.asked.filter((line) => line.startsWith('ssh:off')).length, 2);
  assert.deepEqual(w.told, ['log database: off: the server can not be reached']);
  assert.ok(w.collected.has(TWO));

  const two = world([machine('ssh:a', { id: ONE }), machine('ssh:b', { id: TWO })]);
  two.answers.set('request', refused(75, 'another window writes'));
  await two.collector.look();
  assert.deepEqual([two.asked.length, two.told, two.collector.view().failure], [2, [], undefined]);
  two.answers.set('request', refused(4, 'the database is damaged'));
  await two.collector.look();
  await two.collector.look();
  assert.deepEqual([two.asked.length, two.told, two.collector.view().failure], [4, ['log database: the log database: the database is damaged'], 'the database is damaged']);
});

critical('the request goes on stdin to each machine, with fixed words alone in the command line, and a stopped distribution is not started', async () => {
  const utf16 = exitedUtf16(0, 'Ubuntu\r\n');
  const script: Record<string, ProcessResult> = { [LIST_QUIET]: utf16, [LIST_VERBOSE]: exitedUtf16(0, verboseTable([{ name: 'Ubuntu', running: true }], 'Ubuntu')), [LIST_RUNNING]: utf16, [daemonArgv('Ubuntu', ['runs', 'export', '-'])]: exited(0, 'wsl page'), 'runs export -': exited(0, 'windows page') };
  const recorded = recordingRunner(script);
  const ends: Runner = (request) => (request.file.endsWith('ssh.exe') ? Promise.resolve(exited(request.args.join(' ').endsWith(' -- web /opt/wsl-care/bin/wsl-care runs export -') ? 0 : 1, 'server page')) : recorded.runner(request));
  const requests: string[] = [];
  const runner: Runner = (request) => { requests.push(request.stdin?.toString() ?? ''); return ends(request); };
  const env = { SystemRoot: 'C:\\Windows' };
  const from = exportFrom({
    wsl: new WslCareClient({ runner, platform: 'win32', env, distroSetting: () => '' }),
    windows: new WindowsCareClient({ runner, platform: 'win32', extension: { scheme: 'file', fsPath: 'C:\\ext' }, timeoutMs: () => 1, statusTimeoutMs: () => 1 }),
    ssh: new SshCareClient({ runner, platform: 'win32', env, timeoutMs: () => 1, slowTimeoutMs: () => 1 }), timeoutMs: () => 1,
  });
  const keys: readonly LogKey[] = ['wsl', 'windows', 'ssh:web'];
  const pages = [];
  for (const key of keys) {
    const exported = await from(key, Buffer.from(key));
    pages.push('page' in exported ? exported.page.toString() : exported.reason);
  }
  assert.deepEqual(pages, ['wsl page', 'windows page', 'server page']);
  assert.deepEqual(requests.filter((text) => text !== ''), keys);
  script[LIST_RUNNING] = exitedUtf16(0, '');
  assert.ok('reason' in await from('wsl', Buffer.from('x')));
});

additional('a machine that always has more is left after 200 pages', async () => {
  const w = world([machine('ssh:web', { id: ONE })]);
  w.pages.set('ssh:web', Array.from({ length: 300 }, () => page(ONE, 'more')));
  await w.collector.look();
  assert.equal(w.asked.filter((line) => line.startsWith('add')).length, 200);
  assert.match(w.collector.view().machines[0]?.failure ?? '', /200 pages/);
});
