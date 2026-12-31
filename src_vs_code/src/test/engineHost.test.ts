import assert from 'node:assert/strict';

import { EngineHost } from '../powershell/engineHost';
import type { ProcessRequest, ProcessResult } from '../process/runner';
import { additional } from './support/suites';

/**
 * The engine read: ONE unelevated, read-only probe of which PowerShell runs elevated, asked again right before every
 * launch.
 */

const ENV = { SystemRoot: 'C:\\Windows', ProgramFiles: 'C:\\Program Files' } as const;
const STORE = 'C:\\Program Files\\WindowsApps\\Microsoft.PowerShell_7.6.6.0_x64__8wekyb3d8bbwe\\pwsh.exe';
const NO_FILES = (): undefined => undefined;

function exited(stdout: string): ProcessResult {
  return { kind: 'exited', code: 0, stdout: Buffer.from(stdout), stderr: Buffer.alloc(0) };
}

const SIGNED_STORE = ['pwsh.programFiles=C:\\Program Files', 'pwsh.store=signed', `pwsh.path=${STORE}`, 'pwsh.msi=absent', 'pwsh.msiPath=C:\\Program Files\\PowerShell\\7\\pwsh.exe'].join('\r\n');

interface Gate {
  readonly host: EngineHost;
  readonly requests: ProcessRequest[];
  readonly release: (stdout: string) => void;
}

/** A host whose query answers only when the test releases it — one pending answer at a time, in order. */
function gated(): Gate {
  const requests: ProcessRequest[] = [];
  const pending: ((result: ProcessResult) => void)[] = [];
  const host = new EngineHost({ env: ENV, fileInfo: NO_FILES, timeoutMs: () => 20_000, query: (request) => { requests.push(request); return new Promise((resolve) => { pending.push(resolve); }); } });

  return { host, requests, release: (stdout) => { pending.shift()?.(exited(stdout)); } };
}

async function settle(): Promise<void> {
  await new Promise((resolve) => setImmediate(resolve));
}

additional('R6: reread() is never answered by a read already in flight — it waits for that one, then asks AGAIN', async () => {
  const g = gated();
  const panel = g.host.refresh();
  await settle();
  const beforeLaunch = g.host.reread();
  await settle();
  assert.equal(g.requests.length, 1, 'the second read starts only after the first answered');
  g.release('pwsh.programFiles=C:\\Program Files\npwsh.store=absent\npwsh.path=\npwsh.msi=absent\npwsh.msiPath=x');
  assert.equal((await panel).engine.kind, 'windows');
  await settle();
  assert.equal(g.requests.length, 2, 'the re-read asked Windows again');
  g.release(SIGNED_STORE);
  assert.equal((await beforeLaunch).engine.kind, 'store', 'the launch sees the NEW read');
});
