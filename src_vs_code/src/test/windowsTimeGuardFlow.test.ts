import assert from 'node:assert/strict';

import type { ProcessRequest, ProcessResult } from '../process/runner';
import { INSTALL_CONFIRM, runGuardOp, type GuardFlowDeps } from '../windowsTime/guardFlow';
import { PENDING_KEY, readPending } from '../windowsTime/guardPending';
import { installScript, OP_EXIT } from '../windowsTime/guardScripts';
import { guardScript, type GuardOptions } from '../windowsTime/guardTask';
import { EXIT } from '../windowsTime/windowsTimeFix';
import { fixedEngine, PS51_READ, STORE_READ } from './support/engines';
import { MapStore } from './support/memento';
import { additional, critical } from './support/suites';

/**
 * *Install / Remove the Windows Time guard*: the exact elevated script is shown BEFORE the modal, and only its confirm
 * runs it. Every surface is a recorder.
 */

const OPTIONS: GuardOptions = { setAutomaticStart: true, everyHours: 4, minMinutesBetweenStarts: 10, delaySeconds: 60, timeLimitMinutes: 5 };
const ENV = { SystemRoot: 'C:\\Windows' } as const;

function exited(code: number): ProcessResult {
  return { kind: 'exited', code, stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) };
}

interface Harness {
  readonly deps: GuardFlowDeps;
  readonly events: string[];
  readonly shown: string[];
  readonly prompts: string[];
  readonly requests: ProcessRequest[];
  readonly reports: { readonly message: string; readonly failed: boolean }[];
  readonly store: MapStore;
}

function harness(answer: boolean, result: ProcessResult, now = 1_000_000): Harness {
  const events: string[] = [];
  const shown: string[] = [];
  const prompts: string[] = [];
  const requests: ProcessRequest[] = [];
  const reports: { message: string; failed: boolean }[] = [];
  const store = new MapStore();
  return {
    events, shown, prompts, requests, reports, store,
    deps: {
      env: ENV,
      options: () => OPTIONS,
      timeoutMs: () => 180_000,
      show: (text) => { events.push('show'); shown.push(text); return Promise.resolve(); },
      confirm: (prompt) => { events.push('confirm'); prompts.push(`${prompt.message}\n${prompt.detail}\n${prompt.confirm}`); return Promise.resolve(answer); },
      run: (request) => { events.push(`run(pending=${readPending(store, now)?.op ?? 'none'})`); requests.push(request); return Promise.resolve(result); },
      report: (message, failed) => { events.push('report'); reports.push({ message, failed }); },
      durable: store,
      nowUtcMs: () => now,
      afterRun: () => { events.push('query'); },
      engine: fixedEngine(PS51_READ),
    },
  };
}

function decoded(request: ProcessRequest | undefined): string {
  const b64 = /-EncodedCommand ([A-Za-z0-9+/=]+)'/.exec(request?.args[3] ?? '')?.[1] ?? '';
  return Buffer.from(b64, 'base64').toString('utf16le');
}

critical('install: the elevated script is SHOWN, then the modal; only its confirm persists the pending run and runs it; then the status is read again', async () => {
  const h = harness(true, exited(0));
  assert.deepEqual(await runGuardOp('install', h.deps), { kind: 'done' });
  assert.deepEqual(h.events, ['show', 'confirm', 'run(pending=install)', 'query', 'report']);
  assert.equal(h.shown[0], installScript(OPTIONS));
  assert.equal(decoded(h.requests[0]), h.shown[0], 'what was shown is byte for byte what runs elevated (own review o7)');
  assert.match(h.prompts[0] ?? '', new RegExp(`${INSTALL_CONFIRM.replace(/[()]/g, '\\$&')}$`));
  assert.ok((h.prompts[0] ?? '').includes(guardScript(OPTIONS)), 'the modal names the action verbatim');
  assert.match(h.prompts[0] ?? '', /at startup, at logon, when the Windows Time service logs that it is stopping, when its start type is changed \(each 60 s after the event\), and every 4 h/, 'the modal names all five triggers — the start-type change too');
  assert.match(h.prompts[0] ?? '', /sets the service to start Automatic when it does not already/, 'the start-type line is conditional, and the modal says so');
  assert.equal(h.store.get(PENDING_KEY), undefined, 'an answered run clears the pending record');
  assert.equal(h.reports[0]?.failed, false);
});

critical('a declined modal runs nothing, persists nothing and says nothing', async () => {
  const h = harness(false, exited(0));
  assert.deepEqual(await runGuardOp('install', h.deps), { kind: 'declined' });
  assert.deepEqual(h.events, ['show', 'confirm']);
  assert.equal(h.store.writes, 0);
});

critical('every exit of the elevated run is one closed outcome with its own sentence', async () => {
  const cases: readonly (readonly [number, string, RegExp, boolean])[] = [
    [EXIT.declined, 'declined', /UAC prompt was declined/, false],
    [EXIT.launchFailed, 'failed', /elevated PowerShell could not be started/, true],
    [1, 'failed', /failed before its first step \(exit 1\)/, true],
    [OP_EXIT.registerFailed, 'failed', /did not register the task/, true],
    [OP_EXIT.unregisterFailed, 'failed', /did not delete the task/, true],
    [OP_EXIT.cleanupFailed, 'failed', /stamp under HKLM/, true],
    [4294967295, 'failed', /exited -1/, true],
  ];
  for (const [code, kind, sentence, failed] of cases) {
    const h = harness(true, exited(code));
    assert.equal((await runGuardOp('install', h.deps)).kind, kind, String(code));
    assert.match(h.reports[0]?.message ?? '', sentence, String(code));
    assert.equal(h.reports[0]?.failed, failed, String(code));
    assert.equal(h.store.get(PENDING_KEY), undefined, `${code}: an answer clears the pending run`);
  }
});

critical('codex c4: a TIMED-OUT run keeps holding the buttons until its deadline — the elevated child may still run', async () => {
  const h = harness(true, { kind: 'timedOut', timeoutMs: 180_000, treeEnded: false, stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) }, 1_000_000);
  assert.equal((await runGuardOp('install', h.deps)).kind, 'timedOut');
  assert.deepEqual(readPending(h.store, 1_000_000), { op: 'install', startedAtUtcMs: 1_000_000, deadlineUtcMs: 1_360_000 });
  assert.match(h.reports[0]?.message ?? '', /answering it still runs it/);
  const second = harness(true, exited(0), 1_100_000);
  await second.store.update(PENDING_KEY, h.store.get(PENDING_KEY));
  assert.deepEqual(await runGuardOp('remove', second.deps), { kind: 'busy' });
  assert.deepEqual(second.events, ['report'], 'while it stands, nothing is shown, asked or run — in any window');
  const later = harness(true, exited(0), 1_360_000);
  await later.store.update(PENDING_KEY, h.store.get(PENDING_KEY));
  assert.deepEqual(await runGuardOp('remove', later.deps), { kind: 'done' }, 'past its deadline it holds nothing');
});

function withEngine(h: Harness, source: GuardFlowDeps['engine']): GuardFlowDeps {
  return { ...h.deps, engine: source };
}

additional('pwsh D3: an engine that changed while the modal was open runs nothing and writes no pending record', async () => {
  const h = harness(true, exited(0));
  assert.equal((await runGuardOp('remove', withEngine(h, fixedEngine(STORE_READ, PS51_READ)))).kind, 'notRun');
  assert.deepEqual(h.requests, []);
  assert.equal(h.store.writes, 0);
  assert.match(h.reports[0]?.message ?? '', /^Nothing ran: the elevated program changed while the question was open/);
  assert.equal(h.reports[0]?.failed, true);
});

additional('pwsh §11 R5: a run another window confirmed DURING the re-read still makes this one busy — the busy check comes after the read', async () => {
  const h = harness(true, exited(0));
  const source: GuardFlowDeps['engine'] = {
    engine: () => Promise.resolve(STORE_READ),
    reread: async () => { await h.store.update(PENDING_KEY, { op: 'remove', startedAtUtcMs: 999_000, deadlineUtcMs: 2_000_000 }); return STORE_READ; },
    last: () => STORE_READ,
  };
  assert.deepEqual(await runGuardOp('install', withEngine(h, source)), { kind: 'busy' });
  assert.deepEqual(h.requests, []);
  assert.equal(readPending(h.store, 1_000_000)?.op, 'remove');
});
