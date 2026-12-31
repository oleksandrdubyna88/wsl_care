import assert from 'node:assert/strict';

import { parseAnswer } from '../client/handshake';
import type { VerbOutcome } from '../client/outcome';
import { WindowsCareClient } from '../client/WindowsCareClient';
import { WINDOWS_SIDE } from '../client/windowsStatus';
import { type ProcessRequest, type ProcessResult } from '../process/runner';
import { headBody } from './support/outcomes';
import { critical } from './support/suites';

/**
 * The client of the bundled Windows daemon: it starts ONLY `<extension>/bin/wsl-care.exe`, by absolute path.
 */

const EXTENSION = { scheme: 'file', fsPath: 'C:\\Users\\u\\.vscode\\extensions\\pub.ai-os-care-0.5.0-win32-x64' };
const STATUS_MS = 12_000;
const EXE = 'C:\\Users\\u\\.vscode\\extensions\\pub.ai-os-care-0.5.0-win32-x64\\bin\\wsl-care.exe';

function recording(result: ProcessResult): { runner: (r: ProcessRequest) => Promise<ProcessResult>; requests: ProcessRequest[] } {
  const requests: ProcessRequest[] = [];
  return { requests, runner: (request) => { requests.push(request); return Promise.resolve(result); } };
}

function exited(stdout: string): ProcessResult {
  return { kind: 'exited', code: 0, stdout: Buffer.from(stdout), stderr: Buffer.alloc(0) };
}

function client(runner: (r: ProcessRequest) => Promise<ProcessResult>): WindowsCareClient {
  return new WindowsCareClient({ runner, platform: 'win32', extension: EXTENSION, timeoutMs: () => 20_000, statusTimeoutMs: () => STATUS_MS });
}

/** The Windows reading's body: the distro's golden with the side named — no Windows golden exists yet (the daemon's scenario harness writes the `wsl` side only). */
function windowsBody(): Record<string, unknown> {
  return { ...headBody('status'), side: 'windows' };
}

function answeredStatus(outcome: VerbOutcome): Extract<VerbOutcome, { kind: 'answered' }> {
  assert.equal(outcome.kind, 'answered', JSON.stringify(outcome));
  return outcome as Extract<VerbOutcome, { kind: 'answered' }>;
}

critical('the windows status is read through the bundled exe and parsed like the distro\'s', async () => {
  const text = JSON.stringify(windowsBody());
  const r = recording(exited(text));
  const outcome = answeredStatus(await client(r.runner).status());
  assert.deepEqual(r.requests, [{ file: EXE, args: ['status', '--json'], timeoutMs: STATUS_MS }], 'the bundled exe, by absolute path, with the one status tail and its own ceiling');
  assert.equal(outcome.verb, 'status');
  assert.equal(outcome.distro, WINDOWS_SIDE, 'the outcome says it is about the Windows side, not a distribution');
  assert.deepEqual(outcome.answer, parseAnswer('status', text), 'the same checkedBody / statusAnswer the distro\'s status goes through');
  assert.equal(outcome.answer.verb === 'status' && outcome.answer.body.side, 'windows', 'the raw body is kept');
});
