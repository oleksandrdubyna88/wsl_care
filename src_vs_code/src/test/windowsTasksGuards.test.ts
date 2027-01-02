import assert from 'node:assert/strict';

import type { RenderAnswer } from '../client/windowsTasks';
import { schedulerReadOf, type SchedulerRead } from '../scheduler/schedulerAnswer';
import { registrationProblem } from '../windowsTasks/tasksGuards';
import { exited } from './support/recordingRunner';
import { schedulerStdout, USER_SID } from './support/schedulerAnswers';
import { critical } from './support/suites';
import { EXTENSION, renderAnswerOf, STAGED_EXE } from './support/windowsTasks';

/**
 * What the extension checks of the daemon's render before it shows or asks: pure, fail closed, each refusal naming the
 * FIELD.
 */

const READ: SchedulerRead = schedulerReadOf(exited(0, schedulerStdout()));

function golden(): RenderAnswer {
  return renderAnswerOf('watch from the staged copy', 'watch');
}

function withXml(edit: (xml: string) => string): RenderAnswer {
  const answer = golden();

  return { ...answer, xml: edit(answer.xml) };
}

function problem(answer: RenderAnswer, read: SchedulerRead = READ): string {
  return registrationProblem(answer, answer.task, read, STAGED_EXE, EXTENSION.fsPath);
}

critical('every defect of the principal is refused with a sentence naming it', () => {
  const cases: readonly (readonly [string, RenderAnswer, RegExp])[] = [
    ['SYSTEM', withXml((x) => x.replaceAll(USER_SID, 'S-1-5-18')), /S-1-5-18 \(SYSTEM\)/],
    ['LOCAL SERVICE', withXml((x) => x.replaceAll(USER_SID, 'S-1-5-19')), /S-1-5-19/],
    ['NETWORK SERVICE', withXml((x) => x.replaceAll(USER_SID, 'S-1-5-20')), /S-1-5-20/],
    ['HighestAvailable', withXml((x) => x.replace('LeastPrivilege', 'HighestAvailable')), /HighestAvailable/],
    ['no least privilege', withXml((x) => x.replace('<RunLevel>LeastPrivilege</RunLevel>', '')), /least privilege/],
    ['S4U', withXml((x) => x.replace('InteractiveToken', 'S4U')), /<LogonType>S4U/],
    ['Password', withXml((x) => x.replace('InteractiveToken', 'Password')), /<LogonType>Password/],
    ['ServiceAccount', withXml((x) => x.replace('InteractiveToken', 'ServiceAccount')), /<LogonType>ServiceAccount/],
    ['no logon type', withXml((x) => x.replace('<LogonType>InteractiveToken</LogonType>', '')), /interactive token/],
    ['a group', withXml((x) => x.replace('<Principal id="Author">', '<Principal id="Author"><GroupId>S-1-5-32-544</GroupId>')), /<GroupId>/],
    ['RunAs', withXml((x) => x.replace('Samples', 'runas Samples')), /RunAs/],
    ['a second account in a trigger', withXml((x) => x.replace('<Delay>', '<UserId>S-1-5-21-9-9-9-500</UserId><Delay>')), /names an account other than/],
  ];
  for (const [name, answer, why] of cases) {
    assert.match(problem(answer), why, name);
  }
});

critical('the account is the reader\'s own: the render\'s SID has the account shape and equals the read\'s; an unanswered read refuses', () => {
  const other = schedulerReadOf(exited(0, schedulerStdout({ user: 'S-1-5-21-1-2-3-1002' })));
  assert.match(problem(golden(), other), /render is for the account .*1001.*you are .*1002/);
  assert.match(problem({ ...golden(), userSid: 'S-1-5-18' }), /not the SID of a domain, local or Entra ID account/);
  assert.match(problem({ ...golden(), userSid: 'S-1-5-21-1-2-3' }), /not the SID of a domain, local or Entra ID account/);
  assert.match(problem(golden(), { kind: 'unknown', cause: 'failed', reason: 'x' }), /has not answered who you are/);
  assert.match(problem(golden(), { kind: 'unknown', cause: 'checking', reason: 'checking…' }), /has not answered who you are/);
});

critical('an Entra ID account may have the tasks, as the daemon says', () => {
  const user = 'S-1-12-1-1000000001-1000000002-1000000003-1000000004';
  const read = schedulerReadOf(exited(0, schedulerStdout({ user })));
  const answer = { ...withXml((x) => x.replaceAll(USER_SID, user)), userSid: user };

  assert.equal(problem(answer, read), '');
  assert.match(problem({ ...answer, userSid: 'S-1-12-1-1-2-3' }, read), /not the SID of a domain, local or Entra ID account/);
});

critical('the action is the staged copy, named again in the XML, and the extension folder is nowhere in it', () => {
  assert.match(problem({ ...golden(), command: 'C:\\elsewhere\\wsl-care.exe' }), /is not the staged copy/);
  assert.match(problem({ ...golden(), command: STAGED_EXE.toUpperCase() }), /does not run its command/, 'the XML must say it too, exactly as the daemon wrote it');
  assert.match(problem(withXml((x) => x.replace(STAGED_EXE, 'C:\\elsewhere\\wsl-care.exe'))), /does not run its command/);
  assert.match(problem(withXml((x) => x.replace('Samples', `${EXTENSION.fsPath.toUpperCase()} Samples`))), /extension's own folder/);
  assert.equal(registrationProblem(golden(), 'watch', READ, STAGED_EXE, ''), '', 'an empty folder name matches nothing (not everything)');
});
