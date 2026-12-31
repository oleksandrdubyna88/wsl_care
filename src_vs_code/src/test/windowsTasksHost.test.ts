import assert from 'node:assert/strict';

import { SchedulerHost } from '../scheduler/schedulerHost';
import { PENDING_KEY, readPending } from '../windowsTasks/tasksPending';
import { TasksHost } from '../windowsTasks/tasksHost';
import { QUERY_SCRIPT } from '../windowsTime/guardScripts';
import { exited } from './support/recordingRunner';
import { schedulerStdout, type SchedulerFixture } from './support/schedulerAnswers';
import { quietTasks } from './support/tasksDeps';
import { tasksWorld } from './support/tasksWorld';
import { renderAnswerOf } from './support/windowsTasks';
import { MapStore } from './support/memento';
import { additional } from './support/suites';

/**
 * The Windows tasks' host: a persisted pending run holds the buttons in EVERY window.
 */

const ENV = { SystemRoot: 'C:\\Windows' } as const;
const NOW = 1_000_000;

/** What Task Scheduler reads back of a registered task: the render's summary, the delay as Task Scheduler spells it (`PT60S` → `PT1M`). */
function registered(task: 'watch' | 'archive'): readonly string[] {
  return renderAnswerOf(task + ' from the staged copy', task).summary.map((line) => line.replaceAll('delay=PT60S', 'delay=PT1M'));
}

interface Options {
  readonly read: SchedulerFixture;
  readonly store: MapStore;
  readonly now: () => number;
}

function hostOf(options: Options) {
  const scheduler = new SchedulerHost({ env: ENV, queryTimeoutMs: () => 30_000, script: QUERY_SCRIPT, query: () => Promise.resolve(exited(0, schedulerStdout(options.read))) });
  const quiet = quietTasks(options.now);
  quiet.recorder.answer = true;
  const host = new TasksHost({ scheduler, client: tasksWorld().client, pin: '0.4.0', formatInstant: (iso) => iso, ...quiet.deps, durable: options.store });

  return { host, scheduler };
}

/** Lets every detached continuation (a store write is a later turn) finish. */
async function settle(): Promise<void> {
  for (let i = 0; i < 8; i += 1) {
    await new Promise<void>((resolve) => { setImmediate(resolve); });
  }
}

async function ready(h: ReturnType<typeof hostOf>): Promise<void> {
  await Promise.all([h.scheduler.refresh(), h.host.refresh()]);
  await settle();
}

const ENABLED = (h: ReturnType<typeof hostOf>): boolean[] => h.host.view().buttons.map((b) => b.enabled);

additional('Fable major 2: a record another window\'s live PowerShell holds is NOT settled early from the read — only once its ceiling has passed', async () => {
  const store = new MapStore();
  // Window A confirmed an install of an ALREADY installed task: its PowerShell runs (ceiling 60 s, record deadline 120 s) while the read still shows the old task.
  await store.update(PENDING_KEY, { op: 'install', task: 'watch', startedAtUtcMs: NOW, deadlineUtcMs: NOW + 120_000 });
  let now = NOW + 1_000;
  const b = hostOf({ store, now: () => now, read: { tasks: [{ name: 'watch', summary: registered('watch') }] } });
  await ready(b);
  assert.equal(readPending(store, now)?.op, 'install', 'window B settled window A\'s live record');
  assert.deepEqual(ENABLED(b), [false, false, false, false, false], 'window B\'s buttons are enabled while A\'s PowerShell may still run');
  assert.equal(await b.host.run({ kind: 'remove' }).then((o) => o?.kind), 'busy', 'B\'s Remove could run beside A\'s Register');
  now = NOW + 64_999;
  await b.scheduler.refresh();
  await settle();
  assert.equal(readPending(store, now)?.op, 'install', 'one millisecond before the ceiling and its margin it still holds');
  now = NOW + 65_000;
  await b.scheduler.refresh();
  await settle();
  assert.equal(store.get(PENDING_KEY), undefined, 'past the ceiling the read settles it');
  assert.deepEqual(ENABLED(b), [true, true, true, true, true]);
});
