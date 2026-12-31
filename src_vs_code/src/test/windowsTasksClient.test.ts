import assert from 'node:assert/strict';

import { staged } from '../client/WindowsCareClient';
import type { ProcessResult } from '../process/runner';
import { critical } from './support/suites';
import { exited, recording, renderAnswer, STAGED_DIGEST, STAGED_EXE, stageFixture, windowsClient } from './support/windowsTasks';

/**
 * `WindowsCareClient`'s `tasks` verbs: the staged exe is named by a digest that is checked first, and an answer is
 * typed from the exit code AND the JSON.
 */

const client = windowsClient;

const BAD_DIGESTS: readonly (readonly [string, string])[] = [
  ['a path above the staging folder', '../../other.exe'],
  ['a path above it, backslashes', '..\\..\\other'],
  ['a drive path', 'C:\\Windows\\System32'],
  ['upper case', STAGED_DIGEST.toUpperCase()],
  ['one upper-case digit', `A${STAGED_DIGEST.slice(1)}`],
  ['63 digits', STAGED_DIGEST.slice(1)],
  ['65 digits', `${STAGED_DIGEST}0`],
  ['a trailing newline', `${STAGED_DIGEST}\n`],
  ['a leading space', ` ${STAGED_DIGEST.slice(1)}`],
  ['64 characters that are not hex', 'g'.repeat(64)],
  ['empty', ''],
];

critical('a staged digest that is not 64 lower-case hex digits throws before any path is built or any process started', async () => {
  for (const [what, digest] of BAD_DIGESTS) {
    const r = recording(exited(0, ''));
    const c = client(r.runner);
    assert.throws(() => c.exe(staged(digest)), RangeError, `exe: ${what}`);
    await assert.rejects(() => c.tasksRender('watch', digest), RangeError, `tasksRender: ${what}`);
    await assert.rejects(() => c.read({ read: 'archiveStatus' }, staged(digest)), RangeError, `read: ${what}`);
    assert.deepEqual(r.requests, [], `nothing started for ${what}`);
  }
});

critical('tasks render <task> runs on the STAGED exe with the render tail and the tasks ceiling, and reads a registrable answer', async () => {
  const answer = renderAnswer('watch from the staged copy');
  const r = recording(exited(0, answer));
  const result = await client(r.runner).tasksRender('watch', STAGED_DIGEST);
  assert.deepEqual(r.requests, [{ file: STAGED_EXE, args: ['tasks', 'render', 'watch', '--json'], timeoutMs: 60_000 }]);
  assert.equal(result.kind, 'registrable');
  if (result.kind === 'registrable') {
    assert.equal(result.answer.task, 'watch');
    assert.equal(result.answer.digest, STAGED_DIGEST);
    assert.equal(result.answer.xml, answer.xml);
    assert.deepEqual(result.answer.summary, answer.summary);
    assert.equal(result.answer.dry.week, 'notStarted');
    assert.equal(result.answer.executionTimeLimitMinutes, 20);
  }
});

critical('the exit code and the JSON must agree: staged with exit 1, refused or busy with exit 0, and an empty answer, are failures', async () => {
  const cases: readonly (readonly [string, ProcessResult, RegExp])[] = [
    ['exit 1 but the answer says staged', exited(1, stageFixture('stage-staged.json')), /exited 1 but.*staged/],
    ['exit 0 but the answer says refused', exited(0, stageFixture('stage-refused.json')), /exited 0 but.*refused/],
    ['exit 0 but the answer says busy', exited(0, stageFixture('stage-busy.json')), /exited 0 but.*busy/],
    ['exit 0 and nothing printed', exited(0, ''), /not JSON/],
    ['exit 0 and an outcome from a later daemon', exited(0, { ...stageFixture('stage-staged.json'), outcome: 'quarantined' }), /quarantined/],
    ['exit 70', exited(70, '', 'internal error'), /exited 70: internal error/],
  ];
  for (const [what, result, reason] of cases) {
    const read = await client(recording(result).runner).tasksStage();
    assert.equal(read.kind, 'failed', what);
    assert.match(JSON.stringify(read), reason, what);
  }
});

critical('a stage answer for another digest than the one the extension computed is refused as provenanceRefused — for a new copy and a reused one', async () => {
  const other = 'e'.repeat(64);
  for (const fixture of ['stage-staged.json', 'stage-reused.json']) {
    const result = await client(recording(exited(0, stageFixture(fixture))).runner, { digest: other }).tasksStage();
    assert.equal(result.kind, 'provenanceRefused', fixture);
    assert.match(JSON.stringify(result), new RegExp(`${other}`), 'the refusal names the digest it expected');
    assert.match(JSON.stringify(result), new RegExp(STAGED_DIGEST), 'and the digest it got');
  }
});
