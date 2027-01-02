import assert from 'node:assert/strict';

import type { Runner } from '../process/runner';
import { ServersHost, waitMs } from '../servers/serversHost';
import { machinesOf, NOT_READ } from '../servers/machines';
import { ofServer, serverPage, serversMark } from '../servers/serversView';
import { SshCareClient } from '../servers/SshCareClient';
import { sshHostsOf } from '../servers/sshHosts';
import { serverReadOf, type ServerRead } from '../servers/sshStatus';
import { headBody } from './support/outcomes';
import { exited, recordingRunner } from './support/recordingRunner';
import { ManualClock } from './support/manualClock';
import { additional, critical } from './support/suites';

/** Servers over SSH: what reaches `ssh.exe`, and that one bad server neither hides a problem nor delays the others. */

const MINUTE = 60_000;
const settle = (): Promise<void> => new Promise((resolve) => { setImmediate(resolve); });

function answer(level = 'ok'): string {
  const body = headBody('status');
  const verdicts = (body.verdicts as { id: string; level: string }[]).map((v) => ({ ...v, level: v.id === 'memory.swap' ? level : 'ok' }));

  return JSON.stringify({ ...body, productVersion: '0.6.0+abc', verdicts });
}

function hostOf(names: readonly string[], read: (alias: string) => Promise<ServerRead>, focused = true): { host: ServersHost; clock: ManualClock } {
  const clock = new ManualClock();
  const host = new ServersHost({ hosts: () => sshHostsOf(names), read, focused: () => focused, now: clock.nowMs, refreshMs: () => 5 * MINUTE, every: (ms, run) => clock.every(ms, run), log: () => undefined });

  return { host, clock };
}

critical('a setting value that is an option, names an account or holds a command never reaches ssh', () => {
  const bad = ['-oProxyCommand=calc', 'root@web', 'web;id', 'a b', '', '../x', 7, null, '$(id)'];
  assert.deepEqual(sshHostsOf([...bad, 'web-1', 'web-1']), ['web-1']);
  assert.deepEqual(sshHostsOf('web-1'), []);
  assert.equal(sshHostsOf(Array.from({ length: 30 }, (_, i) => `h${i}`)).length, 10);
});

critical('one read is Windows OpenSSH by its absolute path, with no question, no unknown host key, no forwarding, and the one read-only command', async () => {
  const recorded = recordingRunner({});
  const client = new SshCareClient({ runner: recorded.runner, platform: 'win32', env: { SystemRoot: 'C:\\Windows' }, timeoutMs: () => 20_000, slowTimeoutMs: () => 60_000 });
  await client.status(sshHostsOf(['web-1'])[0] ?? assert.fail());
  assert.equal(recorded.requests[0]?.file, 'C:\\Windows\\System32\\OpenSSH\\ssh.exe');
  assert.equal(recorded.argvs()[0], '-T -o BatchMode=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=10 -o ServerAliveInterval=15 -o ServerAliveCountMax=2 -o ClearAllForwardings=yes -o ForwardAgent=no -o ForwardX11=no -o PermitLocalCommand=no -o RemoteCommand=none -o ControlMaster=no -o ControlPath=none -- web-1 /opt/wsl-care/bin/wsl-care status --json');
  const nowhere = new SshCareClient({ runner: recorded.runner, platform: 'win32', env: { SystemRoot: '\\\\share\\x' }, timeoutMs: () => 1, slowTimeoutMs: () => 1 });
  assert.equal((await nowhere.status(sshHostsOf(['web-1'])[0] ?? assert.fail())).kind, 'failed');
  assert.equal(recorded.requests.length, 1, 'nothing is started without a drive-absolute SystemRoot');
});

critical('a server shows that it needs a restart and that its clock is fought over, and nothing that only WSL has', () => {
  const ids = ['host.rebootRequired', 'clock.fight', 'memory.swap', 'host.commit', 'host.compression', 'clock.drift', 'wslconfig.memory', 'disk.vhdxGap', 'systemd.wslPro'];
  assert.deepEqual(ofServer(ids.map((id) => ({ id, level: 'warn' as const, value: '', limit: '', reason: '' }))).map((v) => v.id), ids.slice(0, 3));
});

critical('a server that hangs or fails does not delay the others, and a critical one shows in the panel and the status bar', async () => {
  const { host } = hostOf(['hangs', 'off', 'bad', 'good'], (alias) => {
    const reads: Readonly<Record<string, () => Promise<ServerRead>>> = {
      hangs: () => new Promise(() => undefined),
      off: () => Promise.reject(new Error('defect')),
      bad: () => Promise.resolve(serverReadOf(exited(0, answer('critical')))),
      good: () => Promise.resolve(serverReadOf(exited(0, answer()))),
    };
    return (reads[alias] ?? assert.fail)();
  });
  host.look();
  await settle();
  const machines = machinesOf(NOT_READ, undefined, host.view(), 0).slice(1);
  assert.deepEqual(machines.map((m) => [m.name, m.level]), [['hangs', 'none'], ['off', 'none'], ['bad', 'critical'], ['good', 'ok']]);
  assert.deepEqual(machines.slice(0, 3).map(({ line }) => line), ['First reading now. No figures yet', 'No answer. No figures yet', 'Read just now']);
  const { sections } = serverPage(host.view()[2] ?? assert.fail(), 0, undefined);
  assert.deepEqual(sections.flatMap(({ rows }) => rows).filter(({ id }) => ['memory.windows', 'disk.volumes', 'disk.wslcInside'].includes(id)), [], 'a server has no Windows');
  const findings = sections[0]?.rows[0];
  assert.deepEqual([findings?.items.length, findings?.items[0]?.[0]], [1, 'memory.swap']);
  assert.deepEqual(serversMark(host.view()), { text: ' · bad: critical', level: 'critical', lines: ['bad: critical'] });
});

critical('a failed read never shows an old "ok" as the state now: the figures keep their age and the row says why', async () => {
  const reads = [serverReadOf(exited(0, answer())), serverReadOf(exited(255, '', 'ssh: connect to host web port 22: Connection timed out'))];
  const { host, clock } = hostOf(['web'], () => Promise.resolve(reads.shift() ?? assert.fail()));
  host.look();
  await settle();
  clock.now += 6 * MINUTE;
  host.look();
  await settle();
  const machine = machinesOf(NOT_READ, undefined, host.view(), clock.now)[1];
  assert.deepEqual([machine?.level, machine?.line], ['none', 'No answer. Figures from 6 min ago']);
  assert.match(serverPage(host.view()[0] ?? assert.fail(), clock.now, undefined).notice, /^Not read now: .* These figures are from 6 min ago\.$/);
});

critical('a read that started before a newer one does not replace it with its late answer', async () => {
  let late: (read: ServerRead) => void = () => undefined;
  const { host } = hostOf(['web'], () => new Promise((resolve) => { late = resolve; }));
  host.look();
  host.seen(sshHostsOf(['web'])[0] ?? assert.fail(), serverReadOf(exited(255, '', 'Connection refused')));
  late(serverReadOf(exited(0, answer())));
  await settle();
  assert.deepEqual([host.view()[0]?.good, host.view()[0]?.failures], [undefined, 1]);
});

critical('a critical server leaves the status bar when its newest read failed: the last state is not the state now', async () => {
  const reads = [serverReadOf(exited(0, answer('critical'))), serverReadOf(exited(255, '', 'Connection refused'))];
  const { host, clock } = hostOf(['web'], () => Promise.resolve(reads.shift() ?? assert.fail()));
  host.look();
  await settle();
  assert.equal(serversMark(host.view()).level, 'critical');
  clock.now += 6 * MINUTE;
  host.look();
  await settle();
  assert.equal(serversMark(host.view()).text, '');
  const nothing = serverReadOf(exited(0, JSON.stringify({ ...headBody('status'), verdicts: [] })));
  const empty = hostOf(['web'], () => Promise.resolve(nothing));
  empty.host.look();
  await settle();
  assert.equal(machinesOf(NOT_READ, undefined, empty.host.view(), 0)[1]?.level, 'unknown', 'no verdict is not "ok"');
});

critical('three reads at once, one for each server; a server taken out of the setting is not contacted, and its late answer is not the answer of the one that took its name', async () => {
  const names = ['a', 'b', 'c', 'd', 'e'];
  const asked: string[] = [];
  const done = new Map<string, () => void>();
  const { host } = hostOf(names, (alias) => {
    asked.push(alias);
    return new Promise((resolve) => { done.set(alias, () => { resolve({ kind: 'failed', reason: `read ${asked.length}` }); }); });
  });
  host.look();
  assert.deepEqual(asked, ['a', 'b', 'c']);
  names.splice(names.indexOf('d'), 1);
  names.splice(names.indexOf('a'), 1);
  host.hostsChanged();
  names.push('a');
  host.hostsChanged();
  done.get('b')?.();
  await settle();
  assert.deepEqual(asked, ['a', 'b', 'c', 'e'], 'd is gone, and the read of a that still runs is not doubled');
  done.get('a')?.();
  await settle();
  assert.deepEqual([asked.at(-1), host.view().find((s) => s.alias === 'a')?.failure], ['a', undefined], 'a is asked again');
  names.splice(names.indexOf('c'), 1);
  host.hostsChanged();
  host.dispose();
  const before = asked.length;
  done.get('c')?.();
  await settle();
  assert.equal(asked.length, before, 'a host that was closed starts no read');
});

additional('the schedule: nothing without focus, not before the interval, less often after three failures, at most an hour', async () => {
  let reads = 0;
  const read = (): Promise<ServerRead> => { reads += 1; return Promise.resolve({ kind: 'failed', reason: 'x' }); };
  const away = hostOf(['web'], read, false);
  away.host.look();
  assert.equal(reads, 0);
  const { host, clock } = hostOf(['web'], read);
  host.look();
  host.look();
  await settle();
  clock.now += 4 * MINUTE;
  host.look();
  assert.equal(reads, 1);
  for (const minutes of [2, 5, 9]) {
    clock.now += minutes * MINUTE;
    host.look();
    await settle();
  }
  assert.equal(reads, 3, 'the third failure makes the wait ten minutes');
  assert.deepEqual([0, 2, 3, 4, 20].map((n) => waitMs(5 * MINUTE, n) / MINUTE), [5, 5, 10, 20, 60]);
});

critical('the run history of a server: the same ssh, only checked values, and a server that does not answer is never an empty history', async () => {
  const answers = [exited(0, JSON.stringify({ schemaVersion: 1, freedBytes: 5 })), exited(255, '', 'Connection refused'), exited(0, 'Welcome!')];
  const argvs: string[] = [];
  const runner: Runner = (request) => { argvs.push(request.args.join(' ')); return Promise.resolve(answers.shift() ?? assert.fail()); };
  const client = new SshCareClient({ runner, platform: 'win32', env: { SystemRoot: 'C:\\Windows' }, timeoutMs: () => 20_000, slowTimeoutMs: () => 60_000 });
  const web = sshHostsOf(['web-1'])[0] ?? assert.fail();
  const day = { read: 'logs', from: '2026-10-01T00:00:00Z', to: '2026-10-02T00:00:00Z' } as const;
  assert.deepEqual(await client.read(web, day), { kind: 'read', read: 'logs', distro: 'web-1', body: { schemaVersion: 1, freedBytes: 5 } });
  assert.match(argvs[0] ?? '', / -- web-1 \/opt\/wsl-care\/bin\/wsl-care logs --from 2026-10-01T00:00:00Z --to 2026-10-02T00:00:00Z --json$/);
  assert.deepEqual([(await client.read(web, day)).kind, (await client.read(web, day)).kind], ['serverFailed', 'serverFailed']);
  for (const bad of [{ ...day, to: '2026-10-02T00:00:00Z;id' }, { read: 'runsShow', runId: '$(id)' } as const]) {
    assert.equal((await client.read(web, bad)).kind, 'readRefused');
  }
  assert.equal(argvs.length, 3, 'a refused value starts nothing');
});

additional('each refusal of ssh has its own sentence', () => {
  const said = (code: number, stderr: string): string => { const read = serverReadOf(exited(code, '', stderr)); return read.kind === 'failed' ? read.reason : ''; };
  assert.match(said(255, 'git@x: Permission denied (publickey).'), /^authentication failed/);
  assert.match(said(255, 'No ED25519 host key is known for web and you have requested strict checking.\nHost key verification failed.'), /host key is not known/);
  assert.match(said(255, '@ WARNING: REMOTE HOST IDENTIFICATION HAS CHANGED! @\nHost key verification failed.'), /CHANGED/);
  assert.match(said(127, 'bash: line 1: /opt/wsl-care/bin/wsl-care: No such file or directory'), /not installed/);
});
