import assert from 'node:assert/strict';

import { TASK_NAMES, type TaskName } from '../client/verbs';
import type { SchedulerFixture, TaskFixture } from './support/schedulerAnswers';
import { runTasksOp, type TasksOp, type TasksOutcome } from '../windowsTasks/tasksFlow';
import { PENDING_KEY } from '../windowsTasks/tasksPending';
import { RUN_CONFIRM } from '../windowsTasks/tasksPrompts';
import { runNowScript } from '../windowsTasks/tasksScripts';
import { decoded, tasksWorld, type World, type WorldOptions } from './support/tasksWorld';
import { USER_SID } from './support/schedulerAnswers';
import { critical } from './support/suites';
import { registeredSummary } from './support/windowsTasks';

/**
 * *Run the Windows watch now* / *Archive Windows sessions now*: the REAL flow over the recorder, with no daemon call
 * and no real PowerShell.
 */

const WATCH: TasksOp = { kind: 'run', task: 'watch' };
/** The tasks with buttons of their own in Logs. The cleanup reads first what it would do (`windowsCleanupFlow.test.ts`). */
const RUN_OPS: readonly TasksOp[] = TASK_NAMES.filter((task) => task !== 'cleanup').map((task) => ({ kind: 'run', task }));

/** A read with the task installed as the golden would install it: present, enabled, idle. */
function installed(task: TaskName, over: Partial<TaskFixture> = {}): SchedulerFixture {
  return { tasks: [{ name: task, summary: registeredSummary(task), ...over }] };
}

async function run(op: TasksOp, options: WorldOptions = {}): Promise<{ readonly w: World; readonly outcome: TasksOutcome }> {
  const w = tasksWorld({ read: installed(op.kind === 'run' ? op.task : 'watch'), ...options });

  return { w, outcome: await runTasksOp(op, w.deps) };
}

function message(w: World): string {
  return w.recorder.reports[0]?.message ?? '';
}

const SHOWN = (outcome: TasksOutcome): string => `${outcome.kind}: ${JSON.stringify(outcome)}`;

critical('run-now starts the person\'s own task and nothing else', async () => {
  for (const op of RUN_OPS) {
    const task = op.kind === 'run' ? op.task : 'watch';
    const { w, outcome } = await run(op);
    assert.equal(outcome.kind, 'done', SHOWN(outcome));
    assert.equal(outcome.kind === 'done' && outcome.done.op === 'run' ? outcome.done.task : '', task);
    assert.deepEqual(w.events, ['engine', 'confirm', 'reread', `run(pending=run:${task})`, 'query', 'report']);
    assert.equal(w.ps().length, 1, 'a request was made: ' + w.ps().length);
    assert.equal(decoded(w.ps()[0]), runNowScript(task));
    assert.deepEqual(w.daemon(), [], 'a daemon call was made: ' + w.daemon().join(', '));
    assert.equal(w.store.get(PENDING_KEY), undefined);
    assert.match(message(w), new RegExp('The Windows ' + task + ' task was started: Task Scheduler runs .* now, as you, not elevated\\. The panel shows it running until it ends\\. Program: Windows PowerShell 5\\.1'));
    assert.equal(w.recorder.reports[0]?.failed, false);
  }
});

critical('the modal names the task, what it does, the program and carries the script verbatim; a decline says nothing and runs nothing', async () => {
  const { w } = await run(WATCH);
  const prompt = w.recorder.prompts[0];
  const detail = prompt?.detail ?? '';
  assert.match(prompt?.message ?? '', /Start the Windows watch task now/);
  assert.equal(prompt?.confirm, RUN_CONFIRM);
  assert.equal(RUN_CONFIRM, 'Start it now (one PowerShell, not elevated)');
  assert.ok(detail.includes(runNowScript('watch')), 'the script is in the modal verbatim');
  assert.match(detail, /The program: Windows PowerShell 5\.1/);
  assert.match(detail, /runs AS YOU — not elevated, no UAC prompt — and asks Task Scheduler to start \\wsl-care\\watch exactly as its next trigger would/);
  assert.match(detail, /samples the Windows MCP|the Windows MCP watch/);
  assert.match(detail, /already running nothing new is started/);
  assert.deepEqual(w.recorder.shown, [], 'no document: the script is in the modal');
  const declined = await run(WATCH, { answer: false });
  assert.equal(declined.outcome.kind, 'declined');
  assert.deepEqual([declined.w.ps(), declined.w.recorder.reports, declined.w.store.writes], [[], [], 0]);
});

critical('Fable major 1: a registered task that does not run as the reader, interactive, at the least privilege starts nothing — and the sentence names the principal line', async () => {
  const doctored: readonly (readonly [string, string])[] = [
    ['highest available (elevated, no UAC prompt)', 'principal=' + USER_SID + ' logon=3 level=1'],
    ['a foreign account', 'principal=S-1-5-21-9-9-9-500 logon=3 level=0'],
    ['SYSTEM', 'principal=S-1-5-18 logon=5 level=1'],
    ['a stored password', 'principal=' + USER_SID + ' logon=1 level=0'],
  ];
  for (const [name, line] of doctored) {
    const summary = [line, ...registeredSummary('watch').slice(1)];
    const { w, outcome } = await run(WATCH, { read: installed('watch', { summary }) });
    assert.equal(outcome.kind, 'notStarted', name + ': ' + SHOWN(outcome));
    assert.ok(message(w).includes(line), name + ': the sentence does not name the principal line');
    assert.match(message(w), /does not run as you at the least privilege/);
    assert.match(message(w), /install it again/);
    assert.deepEqual([w.ps().length, w.recorder.prompts.length, w.store.writes], [0, 0, 0], name + ': something started');
  }
  const running = await run(WATCH, { read: installed('watch', { state: '4', lastResult: '267009', summary: ['principal=S-1-5-18 logon=5 level=1', ...registeredSummary('watch').slice(1)] }) });
  assert.equal(running.outcome.kind, 'notStarted', 'the principal is judged BEFORE "already running"');
  const none = await run(WATCH, { read: installed('watch', { summary: [] }) });
  assert.equal(none.outcome.kind, 'notStarted', 'a task with no principal line is refused');
  const ours = registeredSummary('watch');
  const differs = [ours[0] as string, 'trigger=logon enabled=True delay=PT99S interval=PT7M', ...ours.slice(2)];
  const { w: ran, outcome: allowed } = await run(WATCH, { read: installed('watch', { summary: differs }) });
  assert.equal(allowed.kind, 'done', 'an updateNeeded row whose principal IS ours still runs: ' + SHOWN(allowed));
  assert.equal(ran.ps().length, 1);
});
