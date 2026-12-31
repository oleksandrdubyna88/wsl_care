import assert from 'node:assert/strict';

import { TASKS_REMOVE_TAIL, TASKS_STAGE_TAIL, tasksRenderTail } from '../client/verbs';
import { UNELEVATED_SWITCHES } from '../powershell/unelevatedLauncher';
import type { ProcessRequest, ProcessResult } from '../process/runner';
import { OP_EXIT } from '../scheduler/registerScript';
import { runTasksOp, type TasksFlowDeps, type TasksOutcome, type TasksOp } from '../windowsTasks/tasksFlow';
import { PENDING_KEY, readPending } from '../windowsTasks/tasksPending';
import { elevatedProgramOf, PS51, PS51_READ, STORE_READ } from './support/engines';
import { exited } from './support/recordingRunner';
import { decoded, tasksWorld, type World, type WorldOptions } from './support/tasksWorld';
import { renderAnswer, STAGED_EXE } from './support/windowsTasks';
import { isElevatedPowerShell, revealed } from './support/noRealWsl';
import { additional, critical } from './support/suites';

/**
 * *Install the Windows watch / archive task* and *Remove the Windows tasks*: the REAL Windows client over a runner
 * that starts nothing, every surface recorded in ONE event list.
 */

const WATCH: TasksOp = { kind: 'install', task: 'watch' };
const ARCHIVE: TasksOp = { kind: 'install', task: 'archive' };
const REMOVE: TasksOp = { kind: 'remove' };
const NOW = 1_000_000;

async function run(op: TasksOp, options: WorldOptions = {}): Promise<{ readonly w: World; readonly outcome: TasksOutcome }> {
  const w = tasksWorld(options);

  return { w, outcome: await runTasksOp(op, w.deps) };
}

function message(w: World): string {
  return w.recorder.reports[0]?.message ?? '';
}

function timedOut(treeEnded: boolean): ProcessResult {
  return { kind: 'timedOut', timeoutMs: 60_000, treeEnded, stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) };
}

const NOT_BUILT = (outcome: TasksOutcome): string => `${outcome.kind}: ${JSON.stringify(outcome)}`;

critical('the order is stage → render → show → modal → pending → one unelevated PowerShell → read', async () => {
  const { w, outcome } = await run(WATCH);
  assert.deepEqual(w.events, ['stage', 'render', 'engine', 'show', 'confirm', 'reread', 'run(pending=install:watch)', 'query', 'report']);
  assert.deepEqual(w.daemon(), [TASKS_STAGE_TAIL.join(' '), tasksRenderTail('watch').join(' ')]);
  assert.equal(w.ps().length, 1);
  assert.equal(outcome.kind, 'done', NOT_BUILT(outcome));
  assert.equal(w.recorder.reports[0]?.failed, false);
  assert.equal(w.recorder.shown[0]?.text, decoded(w.ps()[0]), 'what was shown is byte for byte what PowerShell decodes');
  assert.ok(w.recorder.shown[0]?.text.includes(String(renderAnswer('watch from the staged copy').xml)), 'the XML shown is the render\'s, verbatim');
  assert.equal(w.store.get(PENDING_KEY), undefined);
});

critical('a decline runs nothing', async () => {
  const { w, outcome } = await run(WATCH, { answer: false });
  assert.equal(outcome.kind, 'declined', NOT_BUILT(outcome));
  assert.equal(w.ps().length, 0, `a declined modal started a PowerShell (requests: ${w.ps().length})`);
  assert.deepEqual(w.daemon(), [TASKS_STAGE_TAIL.join(' '), tasksRenderTail('watch').join(' ')]);
  assert.equal(w.store.writes, 0);
  assert.equal(w.recorder.reports.length, 1);
  assert.equal(w.recorder.reports[0]?.failed, false);
  assert.ok(message(w).includes(STAGED_EXE), 'it names the staged copy it leaves behind');
  assert.match(message(w), /Remove the Windows tasks/);
});

critical('a decline of the removal says nothing and runs nothing', async () => {
  const { w, outcome } = await run(REMOVE, { answer: false });
  assert.equal(outcome.kind, 'declined');
  assert.deepEqual([w.ps(), w.recorder.reports, w.daemon()], [[], [], []]);
  assert.equal(w.store.writes, 0);
});

critical('busy, a guard refusal and an engine disagreement write nothing and run nothing', async () => {
  const busy = tasksWorld();
  await busy.store.update(PENDING_KEY, { op: 'remove', startedAtUtcMs: NOW - 1, deadlineUtcMs: NOW + 100_000 });
  const writes = busy.store.writes;
  assert.equal((await runTasksOp(WATCH, busy.deps)).kind, 'busy');
  assert.deepEqual(busy.events, ['report'], 'nothing staged, shown, asked or run while any window\'s record stands');
  assert.equal(busy.store.writes, writes, 'the other window\'s record is left as it was');

  const refused = await run(WATCH, { read: { user: 'S-1-5-21-1-2-3-1002' } });
  assert.equal(refused.outcome.kind, 'notStarted');
  assert.deepEqual([refused.w.recorder.shown, refused.w.ps(), refused.w.store.writes], [[], [], 0]);

  const moved = await run(WATCH, { engine: [STORE_READ, PS51_READ] });
  assert.equal(moved.outcome.kind, 'notRun');
  assert.deepEqual([moved.w.ps(), moved.w.store.writes], [[], 0]);
  assert.equal(moved.w.events.at(-2), 'reread');
});

additional('a run another window confirmed while this modal was open makes this one busy — nothing runs', async () => {
  const w = tasksWorld();
  const deps: TasksFlowDeps = { ...w.deps, ui: { ...w.deps.ui, confirm: async (prompt) => { await w.store.update(PENDING_KEY, { op: 'remove', startedAtUtcMs: NOW - 1, deadlineUtcMs: NOW + 100_000 }); return w.deps.ui.confirm(prompt); } } };
  assert.equal((await runTasksOp(WATCH, deps)).kind, 'busy');
  assert.deepEqual(w.ps(), []);
  assert.equal(readPending(w.store, NOW)?.op, 'remove', 'the other window\'s record is left as it was');
});

critical('finding 1: the record is cleared on ANY answer but a timeout, and kept to its deadline after one', async () => {
  const endings: readonly (readonly [string, (request: ProcessRequest) => Promise<ProcessResult>])[] = [
    ['exit 0', () => Promise.resolve(exited(0))],
    ['exit 30', () => Promise.resolve(exited(30, '', 'Register-ScheduledTask: access denied'))],
    ['exit 33', () => Promise.resolve(exited(33))],
    ['exit 1', () => Promise.resolve(exited(1, '', 'boom'))],
    ['exit -1', () => Promise.resolve(exited(4294967295))],
    ['failedToStart', () => Promise.resolve<ProcessResult>({ kind: 'failedToStart', reason: 'ENOENT' })],
    ['a runner that throws', () => Promise.reject(new Error('the runner broke'))],
    ['signalled', () => Promise.resolve<ProcessResult>({ kind: 'signalled', signal: 'SIGKILL', stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) })],
    ['tooMuchOutput', () => Promise.resolve<ProcessResult>({ kind: 'tooMuchOutput', stream: 'stdout', limitBytes: 1 })],
  ];
  for (const [name, answer] of endings) {
    const { w } = await run(WATCH, { run: answer });
    assert.equal(w.store.get(PENDING_KEY), undefined, `${name}: an answer left the pending record`);
    assert.equal(w.recorder.reports.length, 1, `${name}: not told exactly once`);
    assert.ok(w.events.includes('query'), `${name}: the status was not read again`);
  }
  const first = await run(WATCH, { run: () => Promise.resolve(timedOut(true)) });
  assert.equal(first.outcome.kind, 'timedOut');
  assert.deepEqual(readPending(first.w.store, NOW), { op: 'install', task: 'watch', startedAtUtcMs: NOW, deadlineUtcMs: NOW + 2 * 60_000 }, 'a timed-out run did not keep its record');
  const early = tasksWorld({ store: first.w.store, now: NOW + 1 });
  assert.equal((await runTasksOp(REMOVE, early.deps)).kind, 'busy');
  const atDeadline = tasksWorld({ store: first.w.store, now: NOW + 2 * 60_000 });
  assert.equal((await runTasksOp(REMOVE, atDeadline.deps)).kind, 'done', 'past its deadline it holds nothing');
});

critical('an install request is never elevated, carries the fixed switches and asks for the tree kill', async () => {
  for (const op of [WATCH, ARCHIVE, REMOVE]) {
    const { w } = await run(op);
    const request = w.ps()[0];
    assert.ok(request !== undefined, 'a request was made');
    assert.equal(isElevatedPowerShell(request.file, request.args), false, 'the install request asks for elevation');
    assert.doesNotMatch(revealed(request.args), /runas|-Verb|Start-Process|ProcessStartInfo/i);
    assert.deepEqual(request.args.slice(0, 3), [...UNELEVATED_SWITCHES]);
    assert.equal(request.file, PS51);
    assert.equal(request.killTree, true, 'the registration request does not ask for the tree kill');
    assert.equal(request.timeoutMs, 60_000);
    assert.equal(elevatedProgramOf(request), '');
  }
});

critical('every exit of the ONE PowerShell is one closed outcome with its own sentence and the first line of its stderr', async () => {
  const cases: readonly (readonly [ProcessResult, TasksOutcome['kind'], RegExp, boolean])[] = [
    [exited(0), 'done', /The Windows watch task is installed: Task Scheduler runs the Windows MCP watch every 5 min while you are logged on\. Program: Windows PowerShell 5\.1/, false],
    [exited(OP_EXIT.registerFailed, '', 'Register-ScheduledTask: the user name or password is incorrect\r\nsecond line'), 'failed', /did not register the task \(creating the \\wsl-care folder or Register-ScheduledTask failed\): Register-ScheduledTask: the user name or password is incorrect\.[^]*Program:/, true],
    [exited(OP_EXIT.importFailed), 'failed', /could not load its ScheduledTasks module \(Windows PowerShell 5\.1/, true],
    [exited(1, '', 'cannot start'), 'failed', /failed before its first step \(exit 1\): cannot start/, true],
    [exited(4294967295), 'failed', /exited -1/, true],
    [exited(77), 'failed', /exited 77/, true],
    [{ kind: 'failedToStart', reason: 'spawn ENOENT' }, 'notStarted', /could not start: spawn ENOENT/, true],
    [{ kind: 'signalled', signal: 'SIGTERM', stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) }, 'failed', /was stopped \(SIGTERM\)/, true],
    [{ kind: 'tooMuchOutput', stream: 'stdout', limitBytes: 1 }, 'failed', /printed more than the extension reads/, true],
    [timedOut(true), 'timedOut', /did not finish within 60 s \(wslCare\.timeouts\.windowsTasksSeconds\); its PowerShell and everything it started were ended/, true],
    [timedOut(false), 'timedOut', /the extension could not confirm that its PowerShell and everything it started were ended/, true],
  ];
  for (const [result, kind, sentence, failed] of cases) {
    const { w, outcome } = await run(WATCH, { run: () => Promise.resolve(result) });
    assert.equal(outcome.kind, kind, JSON.stringify(result));
    assert.match(message(w), sentence, JSON.stringify(result));
    assert.equal(w.recorder.reports[0]?.failed, failed, JSON.stringify(result));
    assert.equal(w.recorder.reports.length, 1);
  }
});

critical('the removal runs the tasks\' PowerShell, then the daemon\'s staged-copy removal, only after exit 0 or 32', async () => {
  const cases: readonly (readonly [string, ProcessResult, boolean, TasksOutcome['kind']])[] = [
    ['exit 0', exited(0), true, 'done'],
    ['exit 31', exited(OP_EXIT.unregisterFailed, '', 'access denied'), false, 'failed'],
    ['exit 32', exited(OP_EXIT.cleanupFailed), true, 'done'],
    ['timedOut', timedOut(true), false, 'timedOut'],
    ['failedToStart', { kind: 'failedToStart', reason: 'ENOENT' }, false, 'notStarted'],
  ];
  for (const [name, result, called, kind] of cases) {
    const { w, outcome } = await run(REMOVE, { run: () => Promise.resolve(result) });
    assert.equal(outcome.kind, kind, name);
    assert.equal(w.daemon().includes(TASKS_REMOVE_TAIL.join(' ')), called, `${name}: the remove deleted the folder with a task in it / the copies went before the tasks`);
    assert.equal(readPending(w.store, NOW) !== undefined, name === 'timedOut', `${name}: the record`);
  }
  const folder = await run(REMOVE, { run: () => Promise.resolve(exited(OP_EXIT.cleanupFailed)) });
  assert.match(message(folder.w), /the folder could not be removed/);
  const failed = await run(REMOVE, { run: () => Promise.resolve(exited(OP_EXIT.unregisterFailed, '', 'access denied')) });
  assert.match(message(failed.w), /did not delete a task: access denied/);
});
