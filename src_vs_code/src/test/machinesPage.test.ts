import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import * as fs from 'node:fs';
import * as path from 'node:path';

import type { VerbOutcome } from '../client/outcome';
import { WslCareClient } from '../client/WslCareClient';
import { INSTALL_DAEMON_SHA256 } from '../client/handshake';
import { INSTALL_VERSION, SERVER_COMMAND, WSL_COMMAND } from '../install/installCommand';
import type { InstallPrompt, TerminalSpec } from '../install/installFlow';
import { MachinesController } from '../machinesPage/machinesController';
import { MachinesHost } from '../machinesPage/machinesHost';
import type { MachineRow, MachinesView } from '../machinesPage/machinesView';
import { SshCareClient } from '../servers/SshCareClient';
import type { ServerState } from '../servers/serversHost';
import { configuredHosts } from '../servers/sshConfig';
import { sshHostsOf, type SshAlias } from '../servers/sshHosts';
import { serverReadOf } from '../servers/sshStatus';
import { headBody } from './support/outcomes';
import { Element, runPageScript } from './support/pageHarness';
import { EXTENSION_ROOT } from './support/paths';
import { exited, exitedUtf16 } from './support/recordingRunner';
import { additional, critical } from './support/suites';

/** The Machines page: who is contacted, what is started after which question, and when it says "installed". The programs are a table of answers. */

const CONFIG = 'Host *\n  User me\nHost web-1\n  HostName 192.0.2.1\nHost build build-alt\nHost gh\n  HostName github.com\nHost bad*\nMatch host x\n  HostName y\nHost = "quoted"\n';

function statusBody(version: string, extra: object = {}): string {
  return JSON.stringify({ ...headBody('status'), productVersion: `${version}+abc`, verdicts: [], capabilities: [], ...extra });
}

const HEALTHY = JSON.stringify({ schemaVersion: 1, healthy: true, checks: [{ id: 'lastRun', state: 'ok', detail: 'id-1: completed, 0.4 h ago' }] });
const SICK = JSON.stringify({ schemaVersion: 1, healthy: false, checks: [{ id: 'unit.wsl-care.timer', state: 'problem', detail: 'its timer is off' }] });

class World {
  readonly versions = new Map([['wsl', INSTALL_VERSION], ['web-1', INSTALL_VERSION]]);
  readonly asked: string[] = [];
  /** The names whose way was asked of `ssh -G`. */
  readonly resolved: string[] = [];
  readonly prompts: InstallPrompt[] = [];
  readonly terminals: TerminalSpec[] = [];
  readonly views: MachinesView[] = [];
  hosts: readonly unknown[] = ['web-1'];
  distro = 'Ubuntu';
  config = CONFIG;
  /** What `ssh -G` prints for a name; without an entry the name is its own address. */
  routes: Readonly<Record<string, string>> = {};
  extra: object = {};
  doctor = HEALTHY;
  yes = true;
  typed: string | undefined;
  /** What the terminal of a machine does, and the code it ends with. */
  terminal: (machine: string) => number | undefined | Promise<number | undefined> = (machine) => { this.versions.set(machine, INSTALL_VERSION); return 0; };
  status: VerbOutcome | undefined;

  private readonly env = { SystemRoot: 'C:\\Windows' };
  private readonly runner = (request: { readonly args: readonly string[] }): Promise<ReturnType<typeof exited>> => Promise.resolve(this.answer(request.args));
  private readonly client = new WslCareClient({ runner: this.runner, platform: 'win32', env: this.env, distroSetting: () => '' });
  private readonly ssh = new SshCareClient({ runner: this.runner, platform: 'win32', env: this.env, timeoutMs: () => 1000, slowTimeoutMs: () => 1000 });
  readonly host = new MachinesHost({
    client: this.client, ssh: this.ssh, servers: { view: () => sshHostsOf(this.hosts).map((alias) => this.stateOf(alias)), seen: () => undefined },
    wslStatus: () => this.status, readWsl: async () => { this.status = await this.client.run('status', { kind: 'default' }); return this.status; }, sshConfig: () => Promise.resolve(this.config),
    savedHosts: () => this.hosts,
    saveHosts: async (hosts) => { await new Promise((resolve) => { setImmediate(resolve); }); this.hosts = hosts; },
    ui: {
      confirm: (prompt) => { this.prompts.push(prompt); return Promise.resolve(this.yes); },
      run: (spec) => { this.terminals.push(spec); return Promise.resolve(this.terminal(spec.shellPath.endsWith('wsl.exe') ? 'wsl' : (spec.shellArgs.at(-2) ?? ''))); },
      askServer: (problem) => Promise.resolve(this.typed !== undefined && problem(this.typed) === undefined ? this.typed : undefined),
    },
  });
  readonly controller = new MachinesController({ ...this.host, post: (view) => { this.views.push(view); } });

  private answer(args: readonly string[]): ReturnType<typeof exited> {
    if (args[0] === '-G') {
      this.resolved.push(args[4] ?? '');

      return exited(0, this.routes[args[4] ?? ''] ?? `hostname ${args[4] ?? ''}\r\nport 22\r\n`);
    }
    if (args[0] !== '-T') {
      return args[0]?.startsWith('-l') === true || args[0] === '--list' ? exitedUtf16(0, args.includes('--quiet') ? `${this.distro}\r\n` : `  NAME      STATE           VERSION\r\n* ${this.distro}    Running         2\r\n`) : this.daemon('wsl', args);
    }

    return this.daemon(args[args.indexOf('--') + 1] ?? '', args);
  }

  private daemon(machine: string, args: readonly string[]): ReturnType<typeof exited> {
    this.asked.push(machine);
    const version = this.versions.get(machine);
    if (version === undefined) {
      return exited(127, '', 'not found');
    }

    return exited(0, args.includes('doctor') ? this.doctor : args.includes('--version') ? `${version}+abc` : statusBody(version, this.extra));
  }

  private stateOf(alias: SshAlias): ServerState {
    const version = this.versions.get(alias);
    const read = serverReadOf(version === undefined ? exited(127) : exited(0, statusBody(version, this.extra)));

    return { alias, reading: false, failures: 0, startedAt: 0, ...(read.kind === 'answered' ? { good: { read, at: 0 }, failure: undefined } : { good: undefined, failure: read.reason }) };
  }

  static async open(change: (w: World) => void = () => undefined): Promise<World> {
    const w = new World();
    change(w);
    w.status = await w.client.run('status', { kind: 'default' });
    w.asked.length = 0;
    await w.controller.receive({ type: 'ready' });

    return w;
  }

  row(key: string): MachineRow {
    return this.controller.view().rows.find((row) => row.key === key) ?? assert.fail(key);
  }

  press(type: string, key?: string): Promise<void> {
    return this.controller.receive(key === undefined ? { type } : { type, key });
  }
}

critical('opening the page checks this WSL and the servers of the setting; a name of the SSH configuration is offered and not contacted', async () => {
  const w = await World.open();
  assert.deepEqual([...new Set(w.asked)].sort(), ['web-1', 'wsl']);
  assert.deepEqual(w.controller.view().rows.map((row) => [row.name, row.works, row.install]), [
    ['This WSL (Ubuntu)', 'yes, last run completed, 0.4 h ago', ''], ['web-1', 'yes, last run completed, 0.4 h ago', ''],
    ['build', 'not contacted', 'Install'], ['build-alt', 'not contacted', 'Install'], ['quoted', 'not contacted', 'Install'],
  ]);
  await w.press('check', 'ssh:build');
  assert.equal(w.asked.includes('build'), false);
  w.doctor = SICK;
  await w.press('check', 'wsl');
  assert.deepEqual([w.row('wsl').works, w.row('wsl').level], ['no: its timer is off', 'warn']);
});

critical('nothing starts without a yes, or for a machine that the page does not offer', async () => {
  const w = await World.open((world) => { world.versions.set('wsl', '0.7.0'); world.yes = false; });
  assert.equal(w.row('wsl').install, 'Update');
  const asked = w.asked.length;
  await w.press('install', 'wsl');
  assert.equal(w.prompts.length, 1);
  assert.equal(w.asked.length, asked, 'after a no, nobody is contacted');
  w.yes = true;
  for (const raw of [{ type: 'install', key: 'ssh:web-1' }, { type: 'install', key: 'ssh:unknown' }, { type: 'install', key: 'ssh:-oProxyCommand=x' }, { type: 'install' }, { type: 'install', key: 'wsl', script: 'x' }, 'install', null]) {
    await w.controller.receive(raw);
  }
  assert.deepEqual([w.prompts.length, w.terminals.length], [1, 0]);
});

critical('one question for the chosen machines, a terminal for each, and a new server is in the setting afterwards', async () => {
  const w = await World.open((world) => { world.versions.set('wsl', '0.7.0'); });
  await w.press('choose', 'wsl');
  await w.press('choose', 'ssh:build');
  await w.press('choose', 'ssh:quoted');
  await w.press('installChosen');
  assert.equal(w.prompts.length, 1);
  assert.match(w.prompts[0]?.detail ?? '', /0\.7\.0 becomes .*without a password[^]*build: its version is not known yet.*added to your servers/);
  // They are opened at the same time, in no fixed order.
  w.terminals.sort((a, b) => b.shellPath.localeCompare(a.shellPath) || a.name.localeCompare(b.name));
  assert.equal(w.terminals.length, 3);
  assert.deepEqual(w.terminals.slice(0, 2).map((t) => [t.shellPath, t.env]), [['C:\\Windows\\System32\\wsl.exe', { WSLENV: null }], ['C:\\Windows\\System32\\OpenSSH\\ssh.exe', { WSLENV: null }]]);
  assert.deepEqual(w.terminals[0]?.shellArgs, ['-d', 'Ubuntu', '-u', 'root', '--cd', '/', '--exec', ...WSL_COMMAND]);
  assert.deepEqual(w.terminals[1]?.shellArgs.slice(-3), ['--', 'build', SERVER_COMMAND.map((word) => `'${word}'`).join(' ')]);
  assert.deepEqual([...w.hosts].sort(), ['build', 'quoted', 'web-1'], 'two that end together are both kept');
  assert.deepEqual([...w.controller.view().notice].sort(), [`This WSL (Ubuntu): ${INSTALL_VERSION} is installed`, `build: ${INSTALL_VERSION} is installed, added to your servers`, `quoted: ${INSTALL_VERSION} is installed, added to your servers`]);
  assert.equal(w.controller.view().noticeLevel, 'ok');
});

critical('"installed" needs a terminal that ended with 0 AND a daemon that answers with the new version', async () => {
  const w = await World.open((world) => { world.versions.set('wsl', '0.7.0'); });
  const endings: readonly (readonly [() => number | undefined, RegExp])[] = [
    [() => 1, /not installed, the terminal ended with code 1/], [() => undefined, /closed before the end/], [() => 0, /still 0\.7\.0/],
    [() => { w.versions.delete('wsl'); return 0; }, /can not be read from here/],
  ];
  for (const [ending, words] of endings) {
    w.terminal = ending;
    await w.press('install', 'wsl');
    assert.match(w.controller.view().notice.join(), words);
    assert.equal(w.controller.view().noticeLevel, 'warn');
  }
  for (const [code, words] of [[255, /ssh could not connect/], [0, /can not be read from here/]] as const) {
    w.terminal = () => code;
    await w.press('install', 'ssh:build');
    assert.match(w.controller.view().notice.join(), words);
    assert.deepEqual(w.hosts, ['web-1'], 'a server whose daemon did not answer is not added');
  }
});

critical('the terminal opens only in the distribution that the question named', async () => {
  const w = await World.open((world) => { world.versions.set('wsl', '0.7.0'); });
  w.distro = 'Debian';
  await w.press('install', 'wsl');
  assert.equal(w.terminals.length, 0);
  assert.match(w.controller.view().notice.join(), /Debian/);
});

critical('while a terminal is open its machine starts no second one, and the end of another machine is told at once', async () => {
  let end: (code: number) => void = () => undefined;
  const w = await World.open((world) => {
    world.versions.set('wsl', '0.7.0');
    world.terminal = (machine) => (machine === 'wsl' ? new Promise((resolve) => { end = resolve; }) : Promise.reject(new Error('no window')));
  });
  await w.press('choose', 'wsl');
  await w.press('choose', 'ssh:build');
  const first = w.press('installChosen');
  while (w.controller.view().notice.length === 0) {
    await new Promise((resolve) => { setImmediate(resolve); });
  }
  assert.match(w.controller.view().notice.join(), /^build: .*no window$/);
  await w.press('install', 'wsl');
  assert.deepEqual([w.prompts.length, w.terminals.length, w.row('wsl').install], [1, 2, '']);
  end(1);
  await first;
  assert.equal(w.row('wsl').install, 'Update');
});

critical('a machine that updates itself says so, is offered the newest release that is known, and names an update that did not work', async () => {
  const update = { automatic: true, minAgeHours: 24, last: { to: '9.1.0', outcome: 'rolledBack', reason: 'doctor: not healthy' } };
  const w = await World.open((world) => { world.extra = { capabilities: ['update.self'], update, verdicts: [{ id: 'daemon.update', level: 'warn', value: '0.8.0 → 9.1.0' }] }; });
  assert.deepEqual([w.controller.view().newest, w.row('wsl').install, w.row('wsl').updates], ['9.1.0', 'Update', 'yes, but 9.1.0 did not work: doctor: not healthy']);
  w.extra = { capabilities: ['update.self'], update: { automatic: false, minAgeHours: 24 } };
  assert.equal(w.row('ssh:web-1').updates, 'no, turned off there');
  w.extra = {};
  assert.equal(w.row('ssh:web-1').updates, 'not yet: this version can not');
});

const UNIT = '/etc/systemd/system/wsl-care-update.service';
const DAEMON = '/opt/wsl-care/bin/wsl-care';
const RELEASED = 'echo "ran [$*]"; exit 3';

/** The real command under a real `sh` and the real `sha256sum`: only the network, the account, the pinned hash and the machine's files are stand-ins. */
function runCommand(command: readonly string[], machine: { readonly served?: string; readonly daemon?: string; readonly updates?: boolean; readonly curl?: number }): { readonly code: number | null; readonly out: string } {
  const folder = fs.mkdtempSync(path.join(process.env.TMPDIR ?? '/tmp', 'install-command-'));
  const own = (name: string, text: string): string => { const file = path.join(folder, name); fs.writeFileSync(file, text, { mode: 0o755 }); return file; };
  own('served', machine.served ?? RELEASED);
  own('curl', `#!/bin/sh\n[ ${machine.curl ?? 0} = 0 ] || exit ${machine.curl ?? 0}\ncp ${folder}/served "$3"\n`);
  own('id', '#!/bin/sh\necho 1000\n');
  own('sudo', '#!/bin/sh\necho "as root"\nexec "$@"\n');
  if (machine.daemon !== undefined) {
    own('daemon', `#!/bin/sh\n[ "$1" = --version ] && { echo ${machine.daemon}+abc; exit 0; }\necho "daemon [$*]"\n`);
  }
  if (machine.updates === true) {
    own('unit', '');
  }
  const words = command.map((word) => word.replaceAll(UNIT, path.join(folder, 'unit')).replaceAll(DAEMON, path.join(folder, 'daemon')).replaceAll(INSTALL_DAEMON_SHA256, createHash('sha256').update(RELEASED).digest('hex')));
  try {
    const ran = spawnSync(words[0] ?? '', words.slice(1), { encoding: 'utf8', input: '\n', env: { PATH: `${folder}:/usr/bin:/bin`, TMPDIR: folder, WSL_DISTRO_NAME: 'My Distro' }, timeout: 10_000 });
    assert.deepEqual(fs.readdirSync(folder).filter((name) => name.startsWith('tmp')), [], 'the downloaded file is gone');

    return { code: ran.status, out: `${ran.stdout}${ran.stderr}` };
  } finally {
    fs.rmSync(folder, { recursive: true, force: true });
  }
}

const NOT_LINUX = { skip: process.platform === 'linux' ? false : 'the command runs on Linux only' };

critical('the terminal runs the installer as root, only when its hash is right, and ends with its code', NOT_LINUX, () => {
  const wsl = runCommand(WSL_COMMAND, { daemon: '0.0.1' });
  assert.equal(wsl.code, 3);
  assert.match(wsl.out, new RegExp(`^as root[^]*ran \\[--version ${INSTALL_VERSION} --distro-name My Distro\\][^]*did not work`));
  const wrong = runCommand(SERVER_COMMAND, { served: `${RELEASED} ` });
  assert.ok(wrong.code !== 0 && !wrong.out.includes('ran ['), wrong.out);
  assert.equal(runCommand(SERVER_COMMAND, { curl: 22 }).code, 22);
});

critical('a daemon that can update itself does so, and a newer one is never replaced by the pinned release', NOT_LINUX, () => {
  assert.deepEqual(runCommand(SERVER_COMMAND, { daemon: '99.0.0', updates: true }), { code: 0, out: 'as root\ndaemon [update run]\n' });
  const newer = runCommand(SERVER_COMMAND, { daemon: '99.0.0' });
  assert.ok(newer.code === 1 && newer.out.includes('Nothing was changed') && !newer.out.includes('ran ['), newer.out);
  assert.match(runCommand(SERVER_COMMAND, { updates: true }).out, /ran \[/);
});

critical('the command holds nothing that would end it early in the shell of a server', () => {
  const text = [...SERVER_COMMAND, ...WSL_COMMAND].join(' ');
  assert.equal(/['\n\r]/.test(text), false);
  assert.equal(/skip-attestation|\/main\//.test(text), false);
});

/** What `ssh -G` prints, in part. */
function route(user: string, more = 'port 22'): string {
  return `user ${user}\r\nhostname 192.0.2.7\r\n${more}\r\n`;
}

critical('a machine has one daemon: the other accounts on it are managed by root\'s name, and "all" installs once for each machine', async () => {
  const w = await World.open((world) => {
    world.config = 'Host box-dev2 box-root box-dev3 other behind unresolved\n';
    world.routes = { 'box-dev2': route('dev2'), 'box-root': route('root'), 'box-dev3': route('dev3'), other: route('me', 'port 2222'), behind: route('me', 'port 22\r\nproxyjump gate'), unresolved: '' };
    world.hosts = [];
    world.versions.set('wsl', '0.7.0');
  });
  assert.deepEqual(w.controller.view().rows.slice(1).map((row) => [row.name, row.works, row.install]), [
    ['box-dev2', 'managed by box-root', ''], ['box-root', 'not contacted', 'Install'], ['box-dev3', 'managed by box-root', ''],
    ['other', 'not contacted', 'Install'], ['behind', 'not contacted', 'Install'], ['unresolved', 'not contacted', 'Install'],
  ]);
  await w.press('installAll');
  assert.equal(w.prompts.length, 1);
  assert.deepEqual(w.terminals.map(({ name }) => name).sort(), ['AI OS Care: This WSL (Ubuntu)', 'AI OS Care: behind', 'AI OS Care: box-root', 'AI OS Care: other', 'AI OS Care: unresolved']);
  assert.deepEqual([w.controller.view().installAll, w.row('ssh:box-dev2').version], [false, INSTALL_VERSION], 'the account shows the daemon of its machine');
  await w.press('installAll');
  assert.equal(w.prompts.length, 1, 'with nothing to install nobody is asked');
});

critical('without root\'s name one account stands for the machine, and what it learned of the daemon holds for the other names', async () => {
  const routes = { 'box-a': route('a'), 'box-b': route('b') };
  const fresh = await World.open((world) => { world.config = 'Host box-a box-b\n'; world.routes = routes; world.hosts = []; });
  let end: (code: number) => void = () => undefined;
  const opened = new Promise<void>((started) => { fresh.terminal = () => new Promise((resolve) => { end = resolve; started(); }); });
  const all = fresh.press('installAll');
  await Promise.race([opened, all]);
  assert.deepEqual([fresh.row('ssh:box-b').install, fresh.controller.view().installAll], ['', false], 'the machine is busy under its other name too');
  await fresh.press('install', 'ssh:box-b');
  assert.deepEqual(fresh.terminals.map(({ name }) => name), ['AI OS Care: box-a'], 'one installation at a time on one machine');
  end(1);
  await all;
  assert.deepEqual([fresh.row('ssh:box-a').install, fresh.row('ssh:box-b').install], ['Install', 'Install'], 'after a failure both may be tried');

  const known = await World.open((world) => { world.config = 'Host box-root box-a box-b\n'; world.routes = { ...routes, 'box-root': route('root') }; world.hosts = ['box-b']; world.versions.set('box-b', INSTALL_VERSION); });
  assert.deepEqual(['box-root', 'box-a', 'box-b'].map((name) => known.row(`ssh:${name}`)).map((row) => [row.note, row.version, row.install]), [
    ['from your SSH configuration', INSTALL_VERSION, ''], ['from your SSH configuration', INSTALL_VERSION, ''], ['managed by box-root', INSTALL_VERSION, ''],
  ]);

  const old = await World.open((world) => { world.config = 'Host box-root\n'; world.routes = { ...routes, 'box-root': route('root') }; world.hosts = ['box-b']; world.versions.set('box-b', '0.7.0'); });
  assert.equal(old.row('ssh:box-root').install, 'Update', 'root has the old daemon of its machine in its care');
  old.asked.length = 0;
  await old.press('install', 'ssh:box-root');
  assert.ok(old.asked.includes('box-b'), 'the account is read again after the update');
});

critical('a configuration whose reading starts a command is resolved only for the servers of the setting', async () => {
  const w = await World.open((world) => { world.config = 'Host box\nMatch host x exec "probe %h"\n  User root\n'; });
  assert.deepEqual([w.resolved, w.row('ssh:box').install], [['web-1'], 'Install']);
  w.routes = { box: route('root'), 'web-1': route('me') };
  await w.controller.checkAll();
  await w.press('install', 'ssh:box');
  assert.equal(w.row('ssh:web-1').note, 'managed by box', 'after its installation the way to it is known');
});

additional('a server is added by its name, and never beyond what the setting holds', async () => {
  const w = await World.open((world) => { world.typed = 'user@host'; });
  await w.press('add');
  assert.deepEqual(w.hosts, ['web-1']);
  w.typed = 'new-one';
  await w.press('add');
  assert.deepEqual(w.hosts, ['web-1', 'new-one']);
  w.hosts = Array.from({ length: 10 }, (_, i) => `h${i}`);
  await w.press('add');
  assert.equal(w.hosts.length, 10);
  assert.match(w.controller.view().notice.join(), /holds 10 servers/);
  assert.deepEqual(configuredHosts(''), []);
});

additional('the page sends keys only, and the focus stays on the button through a redraw', async () => {
  const w = await World.open((world) => { world.versions.set('wsl', '0.7.0'); });
  const root = new Element('MAIN');
  const page = runPageScript(fs.readFileSync(path.join(EXTENSION_ROOT, 'media', 'machinesPage.js'), 'utf8'), { 'machines-page': root });
  const show = (): void => { page.message({ type: 'machines', view: structuredClone(w.controller.view()) }); };
  show();
  page.focus(root.one('button[data-act="install wsl"]'));
  page.click(root.one('button[data-act="choose ssh:build"]'));
  page.click(root.one('button[data-act="install wsl"]'));
  assert.deepEqual(page.posted, [{ type: 'ready' }, { type: 'choose', key: 'ssh:build' }, { type: 'install', key: 'wsl' }]);
  show();
  assert.equal(page.activeElement?.dataset.act, 'install wsl');
  assert.equal(root.one('button[data-act="installChosen"]').disabled, true);
});
