import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { newCleanRecorder, recordingCleanUi } from '../cleanup/cleanRecorder';
import type { RowId } from '../cleanup/rowIds';
import type { ProcessRequest, ProcessResult, Runner } from '../process/runner';
import { rootRequest, type RootOp, type RootTarget } from '../root/rootCall';
import { ServerSessions } from '../servers/serverSessions';
import type { ServerSession } from '../servers/serverSession';
import { ServersHost } from '../servers/serversHost';
import { SshCareClient } from '../servers/SshCareClient';
import { sshHostsOf } from '../servers/sshHosts';
import { DEFAULT_NUMBERS } from '../settings/numbers';
import { ManualTimers, MapStore } from './support/memento';
import { headBody, setAt, type Body } from './support/outcomes';
import { GOLDEN_ROOT } from './support/paths';
import { exited } from './support/recordingRunner';
import { critical } from './support/suites';

/** Check, clean and stop on a server: what reaches `ssh.exe`, and that a run of one machine never becomes another's. */

const RUN_ID = '20261005T100000Z-7';
const SERVER_NOW = '2026-10-05T10:00:00.000Z';
const PREVIEW = 'act A7 --preview --json';
const CONFIRM = 'act A7 --confirm --manual --detach --json';
const CHECK = 'collect --detach --json';
const ALL_ROWS: readonly RowId[] = ['A4', 'A5', 'A6', 'A7'];

const settle = async (): Promise<void> => { for (let i = 0; i < 20; i += 1) { await new Promise((resolve) => { setImmediate(resolve); }); } };
const golden = (name: string): Body => JSON.parse(fs.readFileSync(path.join(GOLDEN_ROOT, 'head', name), 'utf8')) as Body;
const json = (body: Body): ProcessResult => exited(0, JSON.stringify(body));
const accepted = (runId = RUN_ID): ProcessResult => json({ ...golden('act-detach-accepted.json'), runId });

function statusBody(running?: Body): Body {
  const body = { ...headBody('status'), productVersion: '0.8.0', sampledAt: SERVER_NOW };

  return running === undefined ? body : setAt(body, 'running', running);
}

function previewOf(id: string): Body {
  const body = golden('act-a4-preview.json');
  const [first] = body.actions as Body[];

  return { ...body, actions: [{ ...first, id }] };
}

const running = (state: string, more: Body = {}): Body => ({ ...(golden('status-running-live.json').running as Body), state, runId: RUN_ID, actions: ['A7'], trigger: 'manual', ...more });

type Reply = ProcessResult | (() => ProcessResult);

/** Servers behind one fake `ssh.exe`: it answers by the alias and the words after the daemon's path. */
class World {
  readonly names: string[];
  readonly calls: { readonly alias: string; readonly tail: string; readonly request: ProcessRequest }[] = [];
  readonly replies = new Map<string, Reply>();
  readonly recorder = newCleanRecorder();
  readonly timers = new ManualTimers();
  now = 0;
  /** While set, what a preview of all rows waits for. */
  slow: Promise<ProcessResult> | undefined;
  onQuestion: () => void = () => undefined;
  readonly servers: ServersHost;
  sessions: ServerSessions;
  private readonly make: () => ServerSessions;

  constructor(names: readonly string[] = ['web-1'], private readonly durable = new MapStore(), wallNow = Date.parse(SERVER_NOW)) {
    this.names = [...names];
    this.recorder.answer = true;
    const runner: Runner = (request) => { const now = this.reply(request); return this.slow !== undefined && request.args.includes('--all') ? this.slow : Promise.resolve(now); };
    const ssh = new SshCareClient({ runner, platform: 'win32', env: { SystemRoot: 'C:\\Windows' }, timeoutMs: () => 20_000, slowTimeoutMs: () => 60_000 });
    this.servers = new ServersHost({ hosts: () => sshHostsOf(this.names), read: (alias) => ssh.status(alias), focused: () => true, now: () => this.now, refreshMs: () => 300_000, every: () => () => undefined, log: assert.fail });
    const ui = recordingCleanUi(this.recorder);
    this.make = () => new ServerSessions(this.servers, {
      ssh, runner, durable: this.durable, ui: { ...ui, confirm: (modal) => { this.onQuestion(); return ui.confirm(modal); } }, timers: this.timers,
      sleep: (ms) => { this.now += ms; return Promise.resolve(); }, focused: () => true, now: () => this.now, wallNow: () => wallNow + this.now, numbers: () => DEFAULT_NUMBERS, log: assert.fail,
      seen: (alias, read) => { this.servers.seen(alias, read); },
    });
    this.sessions = this.make();
    for (const [tail, reply] of [['status --json', json(statusBody())], ['preview --all --json', json(headBody('preview'))], [PREVIEW, json(previewOf('A7'))], [CONFIRM, accepted()], [CHECK, accepted()]] as const) {
      this.replies.set(tail, reply);
    }
  }

  private reply(request: ProcessRequest): ProcessResult {
    const at = request.args.indexOf('--');
    const [alias = '', , ...words] = request.args.slice(at + 1);
    const tail = words.join(' ');
    this.calls.push({ alias, tail, request });
    const reply = this.replies.get(`${alias} ${tail}`) ?? this.replies.get(tail) ?? assert.fail(`not expected on a server: ${tail}`);

    return this.onTime(typeof reply === 'function' ? reply() : reply);
  }

  /** The server's own clock goes on too. */
  private onTime(result: ProcessResult): ProcessResult {
    return result.kind === 'exited' ? { ...result, stdout: Buffer.from(result.stdout.toString('utf8').replace(SERVER_NOW, new Date(Date.parse(SERVER_NOW) + this.now).toISOString())) } : result;
  }

  async ready(alias = 'web-1'): Promise<ServerSession> {
    this.servers.look();
    await settle();
    await this.of(alias).refreshPreview();

    return this.of(alias);
  }

  of(alias: string): ServerSession {
    return this.sessions.of(sshHostsOf([alias])[0] ?? assert.fail()) ?? assert.fail();
  }

  /** What acted, as `alias tail`; the reads are left out. */
  acts(): string[] {
    return this.calls.filter((c) => /^(act|collect) /.test(c.tail)).map((c) => `${c.alias} ${c.tail}`);
  }

  reload(): void {
    this.sessions.dispose();
    this.sessions = this.make();
  }

  sentences(): string {
    return this.recorder.notices.map((n) => n.sentence).join('\n');
  }
}

critical('of a selection with a volume row, a row the timer never cleans, an empty row and one good row, only the good one reaches the server', async () => {
  const w = new World();
  const session = await w.ready();
  assert.equal(session.controls().rows.some((row) => row.rowId === 'A4'), false);
  await session.clean(ALL_ROWS);
  assert.deepEqual(w.acts(), [`web-1 ${PREVIEW}`, `web-1 ${CONFIRM}`]);
  const { request } = w.calls.find((c) => c.tail === CONFIRM) ?? assert.fail();
  assert.equal(request.file, 'C:\\Windows\\System32\\OpenSSH\\ssh.exe');
  assert.deepEqual([request.args.includes('BatchMode=yes'), request.args.some((a) => /sudo|^-u$/.test(a)), request.stdin?.length], [true, false, 0]);
  assert.match(w.recorder.modals[0]?.message ?? '', /^web-1: /);
  w.calls.length = 0;
  await session.clean(['A4', 'A5', 'A6']);
  assert.deepEqual(w.acts(), [], 'no good row: nothing starts');
  assert.match(w.sentences(), /web-1: Clean is not available/);
});

critical('the acting module builds only check, preview, confirm and stop for a server, and never for a volume, an archive or a relay', () => {
  const target = { ssh: 'C:\\Windows\\System32\\OpenSSH\\ssh.exe', distro: sshHostsOf(['web-1'])[0] ?? assert.fail() };
  const tail = (op: unknown): string | undefined => rootRequest(target, op as RootOp)?.args.slice(-6).join(' ');
  assert.match(tail({ op: 'stop', runId: RUN_ID }) ?? '', new RegExp(`web-1 /opt/wsl-care/bin/wsl-care act --stop ${RUN_ID} --json$`));
  assert.match(tail({ op: 'fullCheck' }) ?? '', /web-1 \/opt\/wsl-care\/bin\/wsl-care collect --detach --json$/);
  const refused: readonly unknown[] = [
    { op: 'preview', ids: ['A4'] }, { op: 'preview', ids: ['A7', 'A4'] }, { op: 'confirm', ids: ['A4'], shown: ['a'.repeat(64)] }, { op: 'preview', ids: ['A13'] }, { op: 'preview', ids: ['A21'] }, { op: 'preview', ids: ['A7;id'] },
    { op: 'confirm', ids: ['A21'], shown: undefined, processes: ['1:1'] },
    { op: 'confirm', ids: ['A7'], shown: ['a'.repeat(64)] }, { op: 'confirm', ids: ['A7'], shown: undefined, processes: ['1:1'] }, { op: 'restorePreview', entries: ['0'.repeat(16)] }, { op: 'restoreConfirm', entries: ['0'.repeat(16)] }, { op: 'rootCheck' },
  ];
  assert.deepEqual(refused.map(tail), refused.map(() => undefined));
});

critical('old build folders are looked for and cleaned on a server alone, and with another action nowhere', () => {
  const server = { ssh: 'C:\\Windows\\System32\\OpenSSH\\ssh.exe', distro: sshHostsOf(['web-1'])[0] ?? assert.fail() };
  const tail = (target: RootTarget, op: unknown): string | undefined => rootRequest(target, op as RootOp)?.args.join(' ');
  assert.match(tail(server, { op: 'preview', ids: ['A24'] }) ?? '', /wsl-care act A24 --preview --json$/);
  assert.match(tail(server, { op: 'confirm', ids: ['A24'] }) ?? '', /wsl-care act A24 --confirm --manual --detach --json$/);
  for (const target of [server, { wsl: 'C:\\Windows\\System32\\wsl.exe', distro: 'Ubuntu' }]) {
    assert.deepEqual([{ op: 'preview', ids: ['A24', 'A7'] }, { op: 'confirm', ids: ['A7', 'A24'] }].map((op) => tail(target, op)), [undefined, undefined]);
  }
});

const A24_PREVIEW = 'act A24 --preview --json';
const AGE = json({ schemaVersion: 1, values: [{ key: 'buildOutput.olderThanDays', value: 30 }] });

function oldFolders(basis = ''): Body {
  const what = 'bin and obj folders of .NET projects under ~/git, unchanged for 30 days, where every file is one a build writes again';

  return { ...golden('act-a4-preview.json'), actions: [{ id: 'A24', summary: '', status: 'previewed', reason: '', preview: { what, available: true, count: 3, bytes: 2e9, basis, items: [] } }] };
}

critical('the old build folders of a server: the question names it, the run is its own, and a login that is not root gets the reason instead of the button', async () => {
  const w = new World(['web-1', 'web-2']);
  const session = await w.ready();
  w.replies.set('config get --json', AGE);
  w.replies.set(A24_PREVIEW, json(oldFolders()));
  w.replies.set('act A24 --confirm --manual --detach --json', accepted());
  await session.cleanBuildFolders(30, 'web-1');
  assert.equal(w.recorder.modals[0]?.message, 'web-1: Clean old build folders on this server?');
  assert.deepEqual(w.acts(), [`web-1 ${A24_PREVIEW}`, 'web-1 act A24 --confirm --manual --detach --json']);
  assert.match(session.buildFolders()?.lines.join() ?? '', /^Cleaning on this server since /);
  assert.match(w.of('web-2').buildFolders()?.button?.label ?? '', /^Look and clean now/);
  const other = w.of('web-2');
  w.replies.set(A24_PREVIEW, json(oldFolders('only a part was looked at before the limit buildOutput.scanMaxSeconds was reached')));
  await other.cleanBuildFolders(30, 'web-2');
  assert.match(other.buildFolders()?.lines.join() ?? '', /raise buildOutput\.scanMaxSeconds in \/etc\/wsl-care\/config\.json on web-2, as root\./, 'the page does not change the settings of a server');
  w.replies.set(A24_PREVIEW, exited(77, '', 'wsl-care: this needs root'));
  await other.cleanBuildFolders(30, 'web-2');
  const { title, lines, button } = other.buildFolders() ?? assert.fail();
  assert.deepEqual([title, button], ['Old build folders on the server web-2', undefined]);
  assert.match(lines.join(), /Not possible with this login: cleaning needs root/);
  other.forgetBuildFolders();
  assert.equal(other.buildFolders()?.button?.enabled, true);
});

critical('a server that leaves the setting while the question is open: nothing more is sent there', async () => {
  const w = new World();
  const session = await w.ready();
  w.onQuestion = () => {
    w.names.length = 0;
    w.servers.hostsChanged();
    w.calls.length = 0;
  };
  await session.clean(['A7']);
  assert.deepEqual(w.calls, [], 'the removed server is not contacted at all');
  assert.match(w.sentences(), /not in the setting wslCare\.sshHosts any more; nothing was started/);
});

critical('a server that leaves the setting right after a start that was cut is not contacted again', async () => {
  const w = new World();
  const session = await w.ready();
  w.replies.set(CONFIRM, () => {
    w.names.length = 0;
    w.servers.hostsChanged();
    w.calls.length = 0;
    return exited(255, '', 'Connection reset');
  });
  await session.clean(['A7']);
  while (w.timers.fire()) { await settle(); }
  assert.deepEqual(w.calls.map((c) => c.tail), []);
});

critical('a server that does not answer its status starts nothing, and an account that may not clean is named at every step', async () => {
  const w = new World();
  const session = await w.ready();
  w.replies.set('status --json', exited(255, '', 'Connection refused'));
  await session.clean(['A7']);
  assert.deepEqual(w.acts(), []);
  const { enabled, reason } = session.controls();
  assert.deepEqual([enabled, reason], [false, 'server not read'], 'the newest answer greys the buttons');
  w.replies.set('status --json', json(statusBody()));
  const refused = exited(77, '', 'wsl-care: this needs root');
  for (const [tail, act] of [[PREVIEW, () => session.clean(['A7'])], [CONFIRM, () => session.clean(['A7'])], [CHECK, () => session.runFullCheck()]] as const) {
    w.now += 60_000;
    w.servers.refresh();
    await settle();
    const good = w.replies.get(tail) ?? assert.fail();
    w.replies.set(tail, refused);
    w.recorder.notices.length = 0;
    await act();
    await settle();
    assert.match(w.sentences(), /The account of "web-1" may not clean on that server/, tail);
    w.replies.set(tail, good);
  }
  w.calls.length = 0;
  while (w.timers.fire()) { await settle(); }
  assert.deepEqual(w.calls, [], 'a refused call leaves nothing to follow');
});

critical('a connection that is cut during the start is followed, not repeated: only the own run is taken, also when it ended before the first look', async () => {
  const w = new World(['web-1'], new MapStore(), Date.parse(SERVER_NOW) + 3 * 3_600_000);
  const session = await w.ready();
  w.replies.set(CONFIRM, () => { w.replies.set('status --json', json(statusBody(running('live', { trigger: 'timer', runId: '20261005T100000Z-8' })))); return exited(255, '', 'Connection reset'); });
  await session.clean(['A7']);
  assert.equal(w.acts().filter((a) => a.endsWith(CONFIRM)).length, 1);
  assert.match(session.controls().state, /Cleaning|Waiting/);
  w.replies.set('status --json', json(statusBody()));
  const asked: string[] = [];
  const at = '2026-10-05T10:00:01.000Z';
  const line = { ...(golden('runs-local-day.json').runs as Body[])[1], runId: RUN_ID, startedAt: at, endedAt: at, actions: [{ id: 'A7', status: 'ran', count: 2, freedBytes: 5 }] };
  const history = w.replies;
  const get = history.get.bind(history);
  history.get = (key: string) => {
    const from = /^runs --from (\S+)/.exec(key)?.[1];
    if (from !== undefined) { asked.push(from); return json({ ...golden('runs-local-day.json'), runs: [line] }); }
    return key === `runs show ${RUN_ID} --json` ? json({ ...golden('runs-show-done.json'), runId: RUN_ID, run: line }) : get(key);
  };
  for (let i = 0; i < 20 && w.timers.pending() > 0; i += 1) {
    w.now += 30_000;
    w.timers.fire();
    await settle();
  }
  assert.ok(asked[0] !== undefined && asked[0] <= SERVER_NOW, `the history is asked by the clock of the server, not by this computer's: ${asked[0]}`);
  assert.equal(w.timers.pending(), 0, 'the run was found and has ended');
  assert.equal(session.controls().results.length, 1);
  assert.equal(w.acts().filter((a) => a.endsWith(CONFIRM)).length, 1);
});

critical('a run of one server is never followed, shown or stopped as another one\'s, also after a reload', async () => {
  const w = new World(['web-1', 'web-2']);
  const session = await w.ready();
  await session.runFullCheck();
  w.replies.set('web-1 status --json', json(statusBody(running('live', { actions: ['collect'] }))));
  w.reload();
  await settle();
  assert.match(w.of('web-1').controls().state, /full check/);
  assert.deepEqual([w.of('web-2').controls().state, w.of('web-2').controls().fullCheck], ['', true]);
  w.replies.set('web-1 status --json', json(statusBody(running('wedged'))));
  w.now += 60_000;
  w.servers.refresh();
  await settle();
  w.replies.set(`act --stop ${RUN_ID} --json`, json({ ...golden('act-detach-accepted.json'), result: 'stopping', runId: RUN_ID }));
  w.calls.length = 0;
  await w.of('web-2').stop(0);
  assert.deepEqual(w.acts(), []);
  await w.of('web-1').stop(0);
  assert.deepEqual(w.acts(), [`web-1 act --stop ${RUN_ID} --json`]);
});

critical('a server that stops answering while its run is followed is asked less and less often, not every ten seconds without end', async () => {
  const w = new World();
  const session = await w.ready();
  await session.runFullCheck();
  w.replies.set('status --json', exited(255, '', 'Permission denied (publickey)'));
  const first = w.timers.armed.length;
  for (let i = 0; i < 12; i += 1) {
    w.timers.fire();
    await settle();
  }
  const waits = w.timers.armed.slice(first).map((t) => t.ms / 1000);
  assert.deepEqual([waits.slice(-1), waits.every((ms, i) => ms >= (waits[i - 1] ?? 0))], [[300], true], waits.join(' '));
});

critical('a preview asked before a run ended is asked again after it, and nothing is offered meanwhile', async () => {
  const w = new World();
  const session = await w.ready();
  await session.clean(['A7']);
  const line = { ...(golden('runs-local-day.json').runs as Body[])[1], runId: RUN_ID, startedAt: SERVER_NOW, endedAt: SERVER_NOW, actions: [{ id: 'A7', status: 'ran', count: 2, freedBytes: 5 }] };
  w.replies.set(`runs show ${RUN_ID} --json`, json({ ...golden('runs-show-done.json'), runId: RUN_ID, run: line }));
  const previews = (): number => w.calls.filter((c) => c.tail === 'preview --all --json').length;
  const before = previews();
  let answer: (result: ProcessResult) => void = () => undefined;
  w.slow = new Promise((resolve) => { answer = resolve; });
  const early = session.refreshPreview();
  assert.equal(session.snapshot().checking, true);
  for (let i = 0; i < 5 && session.controls().results.length === 0; i += 1) {
    w.timers.fire();
    await settle();
  }
  assert.equal(session.controls().results.length, 1, 'the run ended while the preview was asked');
  w.slow = undefined;
  answer(json(headBody('preview')));
  await early;
  await settle();
  assert.deepEqual([previews(), session.snapshot().checking], [before + 2, false]);
});
