import assert from 'node:assert/strict';

import { parseSchedulerAnswer, taskOf, type SchedulerRead } from '../scheduler/schedulerAnswer';
import { schedulerStdout } from './support/schedulerAnswers';
import { critical } from './support/suites';

/**
 * The ONE Task Scheduler read, parsed into one closed answer: one task's trouble is that task's, never the whole
 * read's.
 */

function readOf(stdout: string): Extract<SchedulerRead, { kind: 'read' }> {
  const read = parseSchedulerAnswer(stdout);
  assert.equal(read.kind, 'read', JSON.stringify(read));

  return read as Extract<SchedulerRead, { kind: 'read' }>;
}

critical('the Opus own review M1: a task this account cannot read reads UNREADABLE with its HRESULT — not "not installed" — beside one that is simply not there', () => {
  const read = readOf(schedulerStdout({ tasks: [{ name: 'watch', unreadable: '0x80070005' }] }));
  assert.deepEqual(taskOf(read, 'watch'), { kind: 'unreadable', reason: 'Task Scheduler did not let this account read its definition (0x80070005)', hresult: '0x80070005' });
  assert.equal(taskOf(read, 'archive').kind, 'absent');
});
