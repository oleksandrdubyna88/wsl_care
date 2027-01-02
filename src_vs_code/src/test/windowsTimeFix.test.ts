import assert from 'node:assert/strict';

import type { ProcessRequest, ProcessResult } from '../process/runner';
import { CONFIRM_LABEL, EXIT, innerScript, startWindowsTime, type FixDeps, type FixPrompt } from '../windowsTime/windowsTimeFix';
import type { EngineRead } from '../powershell/engineSource';
import { fixedEngine, PS51_READ, STORE_READ } from './support/engines';
import { additional, critical } from './support/suites';

/**
 * *Start Windows Time*: shown verbatim before anything starts, ONE elevated PowerShell, nothing on a decline.
 */

const ENV = { SystemRoot: 'C:\\Windows' } as const;

function exited(code: number): ProcessResult {
  return { kind: 'exited', code, stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) };
}

function deps(answer: boolean, result: ProcessResult, setAutomatic = true): { deps: FixDeps; events: string[]; prompts: FixPrompt[]; requests: ProcessRequest[]; reports: { message: string; failed: boolean }[] } {
  const events: string[] = [];
  const prompts: FixPrompt[] = [];
  const requests: ProcessRequest[] = [];
  const reports: { message: string; failed: boolean }[] = [];
  return {
    events,
    prompts,
    requests,
    reports,
    deps: {
      env: ENV,
      setAutomaticStart: () => setAutomatic,
      timeoutMs: () => 180_000,
      confirm: (prompt) => { events.push('confirm'); prompts.push(prompt); return Promise.resolve(answer); },
      run: (request) => { events.push('run'); requests.push(request); return Promise.resolve(result); },
      report: (message, failed) => { events.push('report'); reports.push({ message, failed }); },
      afterDone: () => { events.push('fullCheck'); },
      engine: fixedEngine(PS51_READ),
    },
  };
}

critical('the elevated script starts and resyncs by absolute paths, and sets Automatic only while the setting is on', () => {
  const on = innerScript(true);
  const off = innerScript(false);

  assert.match(on, /^\$env:PSModulePath = "\$PSHOME\\Modules"\n/, 'modules from $PSHOME only — never a user\'s Documents folder');
  assert.match(on, /Set-Service -Name w32time -StartupType Automatic -ErrorAction Stop/);
  assert.doesNotMatch(off, /Set-Service/);
  for (const script of [on, off]) {
    assert.match(script, /Start-Service -Name w32time -ErrorAction Stop/);
    assert.match(script, /Join-Path \$env:SystemRoot 'System32\\w32tm\.exe'/);
    assert.match(script, /& \$w32tm \/resync \/force/);
    assert.doesNotMatch(script, /(^|[\s;])w32tm[\s.]/, 'w32tm is never found through PATH');
  }
});

critical('the modal comes BEFORE the one process; a decline starts nothing and says nothing', async () => {
  const declined = deps(false, exited(0));
  assert.deepEqual(await startWindowsTime(declined.deps), { kind: 'declined' });
  assert.deepEqual(declined.events, ['confirm']);
  assert.equal(declined.prompts[0]?.confirm, CONFIRM_LABEL);
  assert.ok(declined.prompts[0]?.detail.includes(innerScript(true)), 'the modal shows the exact elevated script');

  const done = deps(true, exited(0));
  assert.deepEqual(await startWindowsTime(done.deps), { kind: 'done' });
  assert.deepEqual(done.events, ['confirm', 'run', 'fullCheck', 'report'], 'a finished fix starts the full check, so the persisted verdicts show it');
  assert.equal(done.requests.length, 1);
  assert.equal(done.reports[0]?.failed, false);
});

critical('a refused UAC prompt and a failed fix are told, and no full check is started for them', async () => {
  const uac = deps(true, exited(EXIT.declined));
  assert.deepEqual(await startWindowsTime(uac.deps), { kind: 'declined' });
  assert.match(uac.reports[0]?.message ?? '', /UAC prompt was declined/);
  assert.ok(!uac.events.includes('fullCheck'));

  const failed = deps(true, exited(EXIT.startFailed));
  assert.equal((await startWindowsTime(failed.deps)).kind, 'failed');
  assert.equal(failed.reports[0]?.failed, true);
  assert.ok(!failed.events.includes('fullCheck'));
});

function engineDeps(answer: boolean, result: ProcessResult, before: EngineRead, after: EngineRead = before): ReturnType<typeof deps> {
  const d = deps(answer, result);
  return { ...d, deps: { ...d.deps, engine: fixedEngine(before, after, d.events) } };
}

additional('pwsh D3: an engine that changed while the modal was open starts nothing — no run, no full check — and says so', async () => {
  const h = engineDeps(true, exited(0), STORE_READ, PS51_READ);
  assert.equal((await startWindowsTime(h.deps)).kind, 'notRun');
  assert.deepEqual(h.events, ['engine', 'confirm', 'reread', 'report']);
  assert.equal(h.requests.length, 0);
  assert.match(h.reports[0]?.message ?? '', /^Nothing ran: the elevated program changed while the question was open \(PowerShell 7 .+ is now Windows PowerShell 5\.1 .+\)\. Press the button again\.$/);
  assert.equal(h.reports[0]?.failed, true);
});
