import type { TaskName } from '../client/verbs';
import { principalLine } from '../scheduler/principalPolicy';
import { taskOf, type SchedulerRead, type TaskRead } from '../scheduler/schedulerAnswer';
import type { TasksOutcome } from './tasksOutcome';

/** What Task Scheduler's read says against a start now of a registered task, asked before anything is started. Pure. */

function notStarted(reason: string): TasksOutcome {
  return { kind: 'notStarted', reason };
}

/**
 * The principal line a task of THIS extension has: the reader's own SID, an interactive token (`logon=3`), the least privilege (`level=0`) — the numbers
 * of the canonical summary (`SUMMARY_FUNCTION`). A registered task whose line is anything else was registered elsewhere (an
 * elevated run level, another account, a stored password): a start now would run IT, while the modal says "your account, interactive, the least
 * privilege" — so it starts nothing, the install's rule ("a problem starts nothing") applied to a task that already exists.
 */
/** The refusal for a registered task that does not run as the reader (naming the principal line it has), or none. */
function principalRefusal(row: Extract<TaskRead, { kind: 'present' }>, user: string): TasksOutcome | undefined {
  const line = row.summary[0];

  return line === principalLine(user) ? undefined : notStarted(`the registered task does not run as you at the least privilege (${line ?? 'no principal line'}) — install it again`);
}

function presentBlock(task: TaskName, row: Extract<TaskRead, { kind: 'present' }>, user: string): TasksOutcome | undefined {
  if (!row.enabled) {
    return notStarted('the task is disabled in Task Scheduler — install it again to enable it');
  }
  const foreign = principalRefusal(row, user);
  if (foreign !== undefined) {
    return foreign;
  }

  return row.running ? { kind: 'alreadyRunning', task } : undefined;
}

const ROW_BLOCKS: { readonly [K in TaskRead['kind']]: (task: TaskName, row: Extract<TaskRead, { kind: K }>, user: string) => TasksOutcome | undefined } = {
  absent: (task) => notStarted(`install the Windows ${task} task first: it is not registered`),
  unreadable: (_task, row) => notStarted(row.reason),
  present: presentBlock,
};

/** The read, asked BEFORE anything is started (R2): not answered, not installed, unreadable, disabled — and already running, which starts nothing and is told as information. */
export function runBlock(task: TaskName, read: SchedulerRead): TasksOutcome | undefined {
  if (read.kind !== 'read') {
    return notStarted('Task Scheduler has not answered what is registered; refresh the panel and try again');
  }
  const row = taskOf(read, task);

  return (ROW_BLOCKS[row.kind] as (t: TaskName, r: TaskRead, u: string) => TasksOutcome | undefined)(task, row, read.user);
}
