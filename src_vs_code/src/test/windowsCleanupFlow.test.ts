import assert from 'node:assert/strict';

import { runTasksOp, type TasksOp, type TasksOutcome } from '../windowsTasks/tasksFlow';
import { PENDING_KEY } from '../windowsTasks/tasksPending';
import { removeTaskScript, runNowScript } from '../windowsTasks/tasksScripts';
import type { Body } from './support/body';
import { goldenFile } from './support/paths';
import type { SchedulerFixture, TaskFixture } from './support/schedulerAnswers';
import { additional, critical } from './support/suites';
import { decoded, tasksWorld, type CleanupAnswers, type World, type WorldOptions } from './support/tasksWorld';
import { exited, registeredSummary, renderAnswer, stageFixture } from './support/windowsTasks';

/** The three flows of the cleanup of the Windows temp folder, real, over a recorder: no PowerShell and no program is started. */

const RUN: TasksOp = { kind: 'run', task: 'cleanup' };
const INSTALL: TasksOp = { kind: 'install', task: 'cleanup' };
const REMOVE: TasksOp = { kind: 'removeOne', task: 'cleanup' };
const NOW = Date.parse('2026-10-20T12:00:00Z');

/** The render with another dry state of the program. */
function render(dry: Body): Body {
  const answer = renderAnswer('cleanup from the staged copy');

  return { ...answer, dry: { ...(answer.dry as Body), ...dry } };
}

const DELETES = (): Body => render({ dryRun: false, setting: false, week: 'passed', reason: 'it acts' });
const COUNTS = (): Body => render({ dryRun: true, setting: true, week: 'notStarted', reason: 'dry' });

/** `config get` with these values. */
function config(own: Readonly<Record<string, unknown>> = {}, over: Body = {}): Body {
  const body = structuredClone(goldenFile('config-get.json'));

  return { ...body, ...over, values: (body.values as Body[]).map((value) => (Object.hasOwn(own, String(value.key)) ? { ...value, value: own[String(value.key)] } : value)) };
}

function registered(over: Partial<TaskFixture> = {}): SchedulerFixture {
  return { tasks: [{ name: 'cleanup', summary: registeredSummary('cleanup'), ...over }] };
}

async function run(op: TasksOp, program: CleanupAnswers = {}, options: WorldOptions = {}): Promise<{ readonly w: World; readonly outcome: TasksOutcome }> {
  const w = tasksWorld({ read: registered(), now: NOW, program, ...options });

  return { w, outcome: await runTasksOp(op, w.deps) };
}

const said = (w: World): string => w.recorder.reports.map(({ message }) => message).join('\n');
const asked = (w: World): string => w.recorder.prompts.map(({ message, detail }) => `${message}\n${detail}`).join('\n');

critical('a run that deletes makes a fresh look first, and the question names every group, its count, its size and its first paths', async () => {
  const many = { ...stageFixture('preview-cleanup.json'), groups: [{ verdict: 'eligible', pattern: 'coai-*', count: 1200, bytes: 3_400_000, paths: ['a', 'b', 'c', 'd'].map((n) => `C:\\Temp\\coai-${n}`), more: 1196 }], counts: { ...(stageFixture('preview-cleanup.json').counts as Body), eligible: 1200 }, eligibleBytes: 3_400_000, groupsNotShown: { eligible: 2, wouldBeEligible: 0 } };
  const { w, outcome } = await run(RUN, { render: DELETES, look: () => exited(0, many) });
  assert.equal(outcome.kind, 'done', JSON.stringify(outcome));
  const question = asked(w);
  for (const part of ['Delete these old entries', 'can not be brought back', '1,200 entries', 'coai-*: 1,200 entries', 'C:\\Temp\\coai-a', 'C:\\Temp\\coai-c', 'and 1,197 more', 'and 2 more groups', 'The program looks again when it starts']) {
    assert.ok(question.includes(part), `the question has no "${part}": ${question}`);
  }
  assert.ok(!question.includes('coai-d') && !/freed/i.test(question));
  assert.ok(w.events.indexOf('look') < w.events.indexOf('confirm'), w.events.join(' '));
  assert.equal(decoded(w.ps()[0]), runNowScript('cleanup'));
  assert.equal(w.ps().length, 1);
  assert.match(said(w), /The page Cleaning on Windows shows it running until it ends/);
});

critical('without a whole look at what would be deleted there is no question and no start', async () => {
  const refused = { ...stageFixture('preview-cleanup-refused.json') };
  const cases: readonly (readonly [string, CleanupAnswers, RegExp])[] = [
    ['the look failed', { look: () => exited(70, '', 'broken') }, /the look at the temp folder failed/],
    ['an administrator', { look: () => exited(81) }, /runs as an administrator/],
    ['too slow', { look: () => ({ kind: 'timedOut', timeoutMs: 180_000, stdout: Buffer.from(''), stderr: Buffer.from('') }) as never }, /did not end in 180 seconds/],
    ['a refused folder', { look: () => exited(0, refused) }, /refuses to clean here/],
  ];
  for (const [name, answers, why] of cases) {
    const { w, outcome } = await run(RUN, { render: DELETES, ...answers });
    assert.equal(outcome.kind, 'notStarted', name);
    assert.deepEqual([w.ps().length, w.recorder.prompts.length, w.store.writes], [0, 0, 0], `${name}: something started`);
    assert.match(said(w), why, name);
  }
});

critical('in the first days a run only counts: the question says so, no look is needed, and nothing says that it deletes', async () => {
  const { w, outcome } = await run(RUN, { render: COUNTS });
  assert.equal(outcome.kind, 'done');
  assert.ok(!w.events.includes('look'));
  assert.match(asked(w), /only counts now and deletes nothing\.\nThe first 7 days of counting begin with this run/);
  assert.doesNotMatch(asked(w), /Delete/);
});

critical('when the run would do something else after the yes than the question said, it does not start', async () => {
  // The renders: the first before the question, the second after the yes.
  const week = await run(RUN, { render: (calls) => (calls === 1 ? COUNTS() : DELETES()) });
  assert.equal(week.outcome.kind, 'notRun', JSON.stringify(week.outcome));
  assert.deepEqual([week.w.ps().length, week.w.store.get(PENDING_KEY)], [0, undefined]);
  assert.match(said(week.w), /Nothing was started.*has changed while the question was open/);
  const broken = await run(RUN, { render: DELETES, config: (calls) => (calls === 1 ? config() : config({}, { observeOnly: true })) });
  assert.deepEqual([broken.outcome.kind, broken.w.ps().length], ['notRun', 0]);
});

critical('what is not known, switched off or not installed starts nothing and says why', async () => {
  const off = await run(RUN, { render: DELETES, config: () => config({ 'auto.A23': false }) });
  assert.deepEqual([off.outcome.kind, off.w.ps().length, off.w.recorder.prompts.length], ['notNeeded', 0, 0]);
  assert.match(said(off.w), /auto\.A23 .* is off/);
  const nothing = await run(RUN, { render: DELETES, look: () => exited(0, { ...stageFixture('preview-cleanup.json'), counts: { ...(stageFixture('preview-cleanup.json').counts as Body), eligible: 0 } }) });
  assert.deepEqual([nothing.outcome.kind, nothing.w.ps().length], ['notNeeded', 0]);
  for (const [name, program, read] of [
    ['a broken settings file', { config: () => config({}, { observeOnly: true }) }, registered()],
    ['settings without the age', { config: () => ({ ...config(), values: [] }) }, registered()],
    ['a task of another version', {}, registered({ summary: [...registeredSummary('cleanup').slice(0, -1), 'action=other'] })],
    ['a task that is switched off', {}, registered({ enabled: 'False' })],
    ['no task', {}, { tasks: [] }],
  ] as const) {
    const { w, outcome } = await run(RUN, { render: DELETES, ...program }, { read });
    assert.equal(outcome.kind, 'notStarted', name);
    assert.deepEqual([w.ps().length, w.recorder.prompts.length], [0, 0], name);
  }
});

critical('the question before the installation says what may go, when it starts, that it only counts first, and that no administrator is needed', async () => {
  const { w, outcome } = await run(INSTALL, { render: COUNTS }, { read: {} });
  assert.equal(outcome.kind, 'done', JSON.stringify(outcome));
  for (const part of ['coai-*', '7 days', 'The folder claude is never touched', '30 minutes after you log on', 'every 24 hours', 'stopped after 300 minutes', 'At first it only counts and deletes nothing. The 7 days', 'setting dryRun', 'without administrator rights', 'UAC is off']) {
    assert.ok(asked(w).includes(part), `no "${part}" in: ${asked(w)}`);
  }
  assert.ok(w.events.indexOf('settings') < w.events.indexOf('stage'), 'the settings are read before anything is copied');
  const passed = await run(INSTALL, { render: DELETES });
  assert.match(asked(passed.w), /^Install the daily cleanup of your Windows temp folder again\?/);
  assert.match(asked(passed.w), /It deletes from its first run on/);
  const broken = await run(INSTALL, { config: () => config({}, { observeOnly: true }) }, { read: {} });
  assert.deepEqual([broken.outcome.kind, broken.w.events.includes('stage'), broken.w.ps().length], ['notStarted', false, 0]);
});

critical('the removal takes only this task away: the other tasks and the copy of the program stay', async () => {
  const { w, outcome } = await run(REMOVE);
  assert.deepEqual(outcome, { kind: 'done', done: { op: 'removeOne', task: 'cleanup' } });
  assert.deepEqual(w.daemon(), [], 'the copy is not removed');
  const script = decoded(w.ps()[0]);
  assert.equal(script, removeTaskScript('cleanup'));
  assert.ok(script.includes('cleanup') && !/'watch'|'archive'/.test(script), script);
  assert.match(asked(w), /Files are not touched\. The other Windows tasks stay/);
  const no = await run(REMOVE, {}, { answer: false });
  assert.deepEqual([no.outcome.kind, no.w.ps().length], ['declined', 0]);
  assert.throws(() => removeTaskScript('other' as never), RangeError);
});

additional('the removal of all Windows tasks names the cleanup too', async () => {
  const { w } = await run({ kind: 'remove' });
  assert.match(asked(w), /\\wsl-care\\watch, \\wsl-care\\archive, \\wsl-care\\cleanup/);
  assert.match(decoded(w.ps()[0]), /cleanup/);
});
