import assert from 'node:assert/strict';
import { EventEmitter } from 'node:events';

import { spawnRunner, type ProcessResult } from '../process/runner';
import { endTree, treeKillRequest, type Killer, type TreeKillDeps, type TreeKillRequest } from '../process/treeKill';
import { additional, critical } from './support/suites';

/**
 * The runner's tree kill, asked for with `killTree`: only this host's own child, judged by pid AND creation time,
 * never by image name. The real tree runs on the Windows leg.
 */

const ENV = { SystemRoot: 'C:\\Windows' } as const;
const POWERSHELL = 'C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe';

function request(): TreeKillRequest {
  const made = treeKillRequest(ENV, 4321, 100, 1_760_000_000_000);
  assert.ok(made !== undefined, 'a request is made');

  return made;
}

critical('the script verifies before it ends anything: the root is a child of THIS host that started after it, each descendant no older than its parent, ended by id — and read back', () => {
  const script = request().args[3] ?? '';
  const at = (text: string): number => script.indexOf(text);
  const order = ['ParentProcessId -ne $hostId', 'CreationDate.ToUniversalTime() -lt $notBefore', '$_.CreationDate -ge $parent.CreationDate', 'Stop-Process -Id $p.ProcessId', 'survivors'].map(at);
  assert.ok(order.every((i) => i >= 0), `every step present: ${JSON.stringify(order)}`);
  assert.deepEqual([...order].sort((a, b) => a - b), order, 'the root is judged, then the walk, then the stop, then the read-back');
  assert.doesNotMatch(script, /taskkill|\/IM\b|-Name\b|Get-Process|Stop-Process -Name/i, 'never by image name');
  assert.match(script, /Stop-Process -Id \$p\.ProcessId -Force/);
  assert.match(script, /exit 0\s*$/);
});

class FakeKiller extends EventEmitter implements Killer {
  kill(): boolean {
    return true;
  }
}

function deps(killer: FakeKiller, requests: TreeKillRequest[]): TreeKillDeps {
  return { env: ENV, hostPid: 100, hostStartedAtMs: 1_760_000_000_000, boundMs: 5_000, spawnKiller: (r) => { requests.push(r); return killer; } };
}

critical('the Opus own review B1: a root that has already EXITED (or was signalled, or has no pid) is never tree-killed — its pid may be another process\'s by now — and no request is made', async () => {
  for (const root of [{ pid: 4321, exitCode: 0, signalCode: null }, { pid: 4321, exitCode: null, signalCode: 'SIGTERM' as const }, { pid: undefined, exitCode: null, signalCode: null }]) {
    const requests: TreeKillRequest[] = [];
    assert.equal(await endTree(root, deps(new FakeKiller(), requests)), false, JSON.stringify(root));
    assert.deepEqual(requests, []);
  }
});

const WINDOWS_ONLY = { skip: process.platform !== 'win32' ? 'a Windows PowerShell, CIM and the tree it ends exist on the Windows leg only' : false } as const;

/**
 * A Windows PowerShell that starts a `ping.exe` grandchild (45 pings, about 44 s: it ends by itself), prints its pid and waits. Not
 * a node child: every node process puts the children it starts into a kill-on-close job (libuv), so a node grandchild dies WITH its
 * parent whatever the runner does, and could not tell a tree kill from a plain one.
 */
const HELPER = "$p = Start-Process -FilePath ping.exe -ArgumentList '-n','45','127.0.0.1' -PassThru -WindowStyle Hidden; 'grandchild=' + $p.Id; Start-Sleep -Seconds 45";

function alive(pid: number): boolean {
  try {
    process.kill(pid, 0);
    return true;
  } catch (e) {
    return (e as NodeJS.ErrnoException).code === 'EPERM';
  }
}

async function goneWithin(pid: number, ms: number): Promise<boolean> {
  const until = Date.now() + ms;
  while (alive(pid) && Date.now() < until) {
    await new Promise((resolve) => { setTimeout(resolve, 100); });
  }

  return !alive(pid);
}

async function ranOut(): Promise<{ readonly grandchild: number; readonly result: ProcessResult }> {
  const result = await spawnRunner({ file: POWERSHELL, args: ['-NoProfile', '-NonInteractive', '-Command', HELPER], timeoutMs: 15_000, killTree: true });
  assert.equal(result.kind, 'timedOut', JSON.stringify(result));
  const printed = result.kind === 'timedOut' ? result.stdout.toString('utf8') : '';
  const grandchild = Number(/grandchild=(\d+)/.exec(printed)?.[1]);
  assert.ok(Number.isInteger(grandchild) && grandchild > 0, 'the helper printed its grandchild\'s pid');

  return { grandchild, result };
}

additional('a run that hit its ceiling with killTree leaves no grandchild behind — and its result says the tree was VERIFIED ended', WINDOWS_ONLY, async () => {
  const { grandchild, result } = await ranOut();
  assert.equal(await goneWithin(grandchild, 8_000), true, `the grandchild ${grandchild} outlived the run it belonged to`);
  assert.equal(result.kind === 'timedOut' && result.treeEnded, true);
});
