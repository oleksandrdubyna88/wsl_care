import assert from 'node:assert/strict';

import type { ProcessResult } from '../process/runner';
import { SchedulerHost } from '../scheduler/schedulerHost';
import { WindowsTimeGuardHost } from '../windowsTime/guardHost';
import { PENDING_KEY, readPending } from '../windowsTime/guardPending';
import { QUERY_SCRIPT } from '../windowsTime/guardScripts';
import { GUARD_NAME, guardSummary, type GuardOptions } from '../windowsTime/guardTask';
import { fixedEngine, PS51_READ } from './support/engines';
import { MapStore } from './support/memento';
import { exited } from './support/recordingRunner';
import { schedulerStdout } from './support/schedulerAnswers';
import { critical } from './support/suites';

/** The Windows Time guard's host in two windows that share one store (#249). Every runner is a stub: no PowerShell starts. */

const OPTIONS: GuardOptions = { setAutomaticStart: true, everyHours: 4, minMinutesBetweenStarts: 10, delaySeconds: 60, timeLimitMinutes: 5 };
const ENV = { SystemRoot: 'C:\\Windows' } as const;
const NOW = 1_000_000;

/** Two windows over one store, on a machine where the guard is already installed; an elevated run ends when the test says so. */
function windows() {
  const store = new MapStore();
  const clock = { now: NOW };
  const runs: ((result: ProcessResult) => void)[] = [];
  const installed = schedulerStdout({ tasks: [{ name: GUARD_NAME, summary: guardSummary(OPTIONS) }] });
  const open = () => new WindowsTimeGuardHost({
    env: ENV,
    options: () => OPTIONS,
    opTimeoutMs: () => 60_000,
    ui: {
      show: () => Promise.resolve(),
      confirm: () => Promise.resolve(true),
      run: () => new Promise((resolve) => { runs.push(resolve); }),
      report: () => undefined,
    },
    scheduler: new SchedulerHost({ env: ENV, queryTimeoutMs: () => 30_000, script: QUERY_SCRIPT, query: () => Promise.resolve(exited(0, installed)) }),
    durable: store,
    nowUtcMs: () => clock.now,
    formatInstant: (iso) => iso,
    engine: fixedEngine(PS51_READ),
  });

  return { store, clock, runs, a: open(), b: open() };
}

async function until(what: string, done: () => boolean): Promise<void> {
  for (let i = 0; i < 50 && !done(); i += 1) {
    await new Promise<void>((resolve) => { setImmediate(resolve); });
  }
  assert.ok(done(), what);
}

const enabled = (host: WindowsTimeGuardHost): boolean[] => host.view().buttons.map((b) => b.enabled);

critical('window B does not release the live re-install of window A, and A releases it at once when the answer arrives', async () => {
  const w = windows();
  const install = w.a.run('install');
  await until('window A started its run', () => w.runs.length === 1);
  await w.b.refresh();
  assert.equal(readPending(w.store, w.clock.now)?.op, 'install', 'the task was there before, so the read says nothing about the run');
  assert.deepEqual(enabled(w.b), [false, false]);
  assert.equal((await w.b.run('remove'))?.kind, 'busy');
  assert.equal(w.runs.length, 1, 'no second elevated run');

  w.runs[0]?.(exited(0, ''));
  assert.equal((await install)?.kind, 'done');
  assert.equal(w.store.get(PENDING_KEY), undefined);
});

critical('a record nobody will clear (a reload, a timeout) is settled by the read once its time and the margin have passed', async () => {
  const w = windows();
  await w.store.update(PENDING_KEY, { op: 'install', startedAtUtcMs: NOW, deadlineUtcMs: NOW + 120_000 });
  w.clock.now = NOW + 64_999;
  await w.b.refresh();
  assert.equal(readPending(w.store, w.clock.now)?.op, 'install');
  w.clock.now = NOW + 65_000;
  await w.b.refresh();
  assert.equal(w.store.get(PENDING_KEY), undefined);
  assert.ok(enabled(w.b).includes(true));
});
