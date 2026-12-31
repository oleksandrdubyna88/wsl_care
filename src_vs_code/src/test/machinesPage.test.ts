import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import * as fs from 'node:fs';
import * as path from 'node:path';

import type { VerbOutcome } from '../client/outcome';
import { WslCareClient } from '../client/WslCareClient';
import { INSTALL_VERSION, SERVER_SCRIPT, WSL_SCRIPT } from '../install/installCommand';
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

const LIST = '  NAME      STATE           VERSION\n* Ubuntu    Running         2\n';
const CONFIG = 'Host *\n  User me\nHost web-1\n  HostName 192.0.2.1\nHost build build-alt\nHost gh\n  HostName github.com\nHost bad*\nMatch host x\n  HostName y\nHost = "quoted"\n';

function statusBody(version: string, extra: object = {}): string {
  return JSON.stringify({ ...headBody('status'), productVersion: `${version}+abc`, verdicts: [], capabilities: [], ...extra });
}

const HEALTHY = JSON.stringify({ schemaVersion: 1, healthy: true, checks: [{ id: 'lastRun', state: 'ok', detail: 'id-1: completed, 0.4 h ago' }] });
const SICK = JSON.stringify({ schemaVersion: 1, healthy: false, checks: [{ id: 'unit.wsl-care.timer', state: 'problem', detail: 'its timer is off' }] });

class World {
  readonly versions = new Map([['wsl', '0.8.0'], ['web-1', '0.8.0']]);
  readonly asked: string[] = [];
  readonly prompts: InstallPrompt[] = [];
  readonly terminals: TerminalSpec[] = [];
  readonly views: MachinesView[] = [];
  hosts: readonly string[] = ['web-1'];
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
    wslStatus: () => this.status, refreshWsl: async () => { this.status = await this.client.run('status', { kind: 'default' }); }, sshConfig: () => Promise.resolve(CONFIG),
    saveHosts: (hosts) => { this.hosts = hosts; return Promise.resolve(); },
    ui: {
      confirm: (prompt) => { this.prompts.push(prompt); return Promise.resolve(this.yes); },
      run: (spec) => { this.terminals.push(spec); return Promise.resolve(this.terminal(spec.shellPath.endsWith('wsl.exe') ? 'wsl' : (spec.shellArgs.at(-2) ?? ''))); },
      askServer: (problem) => Promise.resolve(this.typed !== undefined && problem(this.typed) === undefined ? this.typed : undefined),
    },
  });
  readonly controller = new MachinesController({ ...this.host, post: (view) => { this.views.push(view); } });

  private answer(args: readonly string[]): ReturnType<typeof exited> {
    if (args[0] !== '-T') {
      return args[0]?.startsWith('-l') === true || args[0] === '--list' ? exitedUtf16(0, args.includes('--quiet') ? 'Ubuntu\r\n' : LIST) : this.daemon('wsl', args);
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
  await w.press('install', 'wsl');
  assert.equal(w.prompts.length, 1);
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
  await w.press('installChosen');
  assert.equal(w.prompts.length, 1);
  assert.match(w.prompts[0]?.detail ?? '', /0\.7\.0 becomes .*without a password[^]*build: its version is not known yet.*added to your servers/);
  // The two are opened at the same time, in no fixed order.
  w.terminals.sort((a, b) => b.shellPath.localeCompare(a.shellPath));
  assert.deepEqual(w.terminals.map((t) => [t.shellPath, t.env]), [['C:\\Windows\\System32\\wsl.exe', { WSLENV: null }], ['C:\\Windows\\System32\\OpenSSH\\ssh.exe', { WSLENV: null }]]);
  assert.deepEqual(w.terminals[0]?.shellArgs, ['-d', 'Ubuntu', '-u', 'root', '--cd', '/', '--exec', '/bin/sh', '-c', WSL_SCRIPT]);
  assert.deepEqual(w.terminals[1]?.shellArgs.slice(-3), ['--', 'build', `/bin/sh -c '${SERVER_SCRIPT}'`]);
  assert.deepEqual(w.hosts, ['web-1', 'build']);
  assert.deepEqual(w.controller.view().notice, [`This WSL (Ubuntu): ${INSTALL_VERSION} is installed`, `build: ${INSTALL_VERSION} is installed, added to your servers`]);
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
  w.terminal = () => 1;
  await w.press('install', 'ssh:build');
  assert.deepEqual(w.hosts, ['web-1'], 'a server where nothing was installed is not added');
});

critical('a second click while an installation runs starts no second one', async () => {
  let end: (code: number) => void = () => undefined;
  const w = await World.open((world) => { world.versions.set('wsl', '0.7.0'); world.terminal = () => new Promise((resolve) => { end = resolve; }); });
  const first = w.press('install', 'wsl');
  await new Promise((resolve) => { setImmediate(resolve); });
  await w.press('install', 'wsl');
  assert.deepEqual([w.prompts.length, w.terminals.length, w.row('wsl').install], [1, 1, '']);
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

/** The script itself, run by a real `sh` with stand-ins for the programs that it calls. */
function runScript(script: string, installer: string, curl = 0): { readonly code: number | null; readonly out: string } {
  const folder = fs.mkdtempSync(path.join(process.env.TMPDIR ?? '/tmp', 'install-script-'));
  const program = (name: string, body: string): void => { fs.writeFileSync(path.join(folder, name), `#!/bin/sh\n${body}\n`, { mode: 0o755 }); };
  program('curl', `[ ${curl} = 0 ] || exit ${curl}\nprintf '%s' '${installer}' > "$3"`);
  program('id', 'echo 0');
  program('sha256sum', 'read -r hash file; grep -q good "$file" && echo "$hash" | grep -Eq "^[0-9a-f]{64}$"');
  try {
    const ran = spawnSync('/bin/sh', ['-c', script], { encoding: 'utf8', input: '\n', env: { PATH: `${folder}:/usr/bin:/bin`, TMPDIR: folder, WSL_DISTRO_NAME: 'My Distro' }, timeout: 10_000 });
    assert.deepEqual(fs.readdirSync(folder).sort(), ['curl', 'id', 'sha256sum'], 'the downloaded file is gone');

    return { code: ran.status, out: `${ran.stdout}${ran.stderr}` };
  } finally {
    fs.rmSync(folder, { recursive: true, force: true });
  }
}

if (process.platform === 'linux' && !fs.existsSync('/etc/systemd/system/wsl-care-update.service')) {
  critical('the terminal runs the installer only when its hash is right, gives it the version, and ends with its code', () => {
    const wsl = runScript(WSL_SCRIPT, 'echo good "[$*]"; exit 3');
    assert.equal(wsl.code, 3);
    assert.match(wsl.out, new RegExp(`good \\[--version ${INSTALL_VERSION} --distro-name My Distro\\]`));
    assert.match(wsl.out, /did not work/);
    assert.deepEqual(runScript(SERVER_SCRIPT, 'echo good "[$*]"'), { code: 0, out: `good [--version ${INSTALL_VERSION}]\n` });
    const wrong = runScript(SERVER_SCRIPT, 'echo EVIL');
    assert.ok(wrong.code !== 0 && !wrong.out.includes('EVIL'), wrong.out);
    assert.equal(runScript(SERVER_SCRIPT, 'echo good', 22).code, 22);
  });
}

critical('the script holds nothing that would end it early in the shell of a server', () => {
  assert.equal(/['\n\r]/.test(SERVER_SCRIPT + WSL_SCRIPT), false);
  assert.equal(/skip-attestation|\/main\//.test(SERVER_SCRIPT + WSL_SCRIPT), false);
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
