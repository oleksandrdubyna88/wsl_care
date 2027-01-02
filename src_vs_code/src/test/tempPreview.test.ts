import assert from 'node:assert/strict';

import { tempPreviewOf } from '../client/tempPreview';
import type { Body } from './support/body';
import { critical } from './support/suites';
import { exited, recording, stageFixture, windowsClient } from './support/windowsTasks';

/** What the look at the Windows temp folder may mean. Only a whole answer with exit 0 is a look. */

const LOOKED = (): Body => structuredClone(stageFixture('preview-cleanup.json'));

critical('a look is read whole: the folder, the counts, every group with its paths, and what stays', () => {
  const result = tempPreviewOf(exited(0, LOOKED()));
  assert.ok(result.kind === 'looked', JSON.stringify(result));
  const { preview } = result;
  assert.deepEqual([preview.folder, preview.refusal, preview.bytes, preview.olderThanDays], ['C:\\Users\\user\\AppData\\Local\\Temp', '', 1300, 7]);
  assert.deepEqual(preview.counts, { eligible: 2, young: 2, unknown: 0, changed: 0, deferred: 0, total: 8 });
  assert.deepEqual(preview.groups.map(({ verdict, pattern }) => `${verdict} ${pattern}`), ['eligible coai-*', 'eligible wsl-care-test-*', 'wouldBeEligible othertool-*', 'wouldBeEligible sometool-*', 'wouldBeEligible stray*']);
  assert.deepEqual(preview.excluded, [{ reason: 'the folder Claude Code keeps under the temp directory - never cleaned', count: 1 }]);
});

critical('a look without a whole answer is never "nothing was found"', () => {
  const timedOut = tempPreviewOf({ kind: 'timedOut', timeoutMs: 180_000, stdout: Buffer.from(''), stderr: Buffer.from('') } as never);
  assert.deepEqual(timedOut, { kind: 'timedOut', timeoutMs: 180_000 });
  assert.equal(tempPreviewOf(exited(81, '', 'elevated')).kind, 'elevated');
  for (const broken of [{ ...LOOKED(), counts: undefined }, { ...LOOKED(), eligibleBytes: 'many' }, { ...LOOKED(), task: 'watch' }, { ...LOOKED(), groups: [{ verdict: 'eligible' }] }, { ...LOOKED(), groups: [{ verdict: 'another', pattern: 'x-*', count: 1, bytes: 1, paths: [], more: 1 }] }, { ...LOOKED(), root: undefined }]) {
    assert.equal(tempPreviewOf(exited(0, broken)).kind, 'failed', JSON.stringify(broken).slice(0, 80));
  }
  assert.equal(tempPreviewOf(exited(0, 'no json')).kind, 'failed');
  assert.equal(tempPreviewOf(exited(1, LOOKED())).kind, 'failed', 'an answer with an error code is no look');
});

critical('the look starts the program that the extension carries, with exactly these words, and ends its whole process tree at the ceiling', async () => {
  const { runner, requests } = recording(exited(0, LOOKED()));
  await windowsClient(runner).tasksPreview();
  assert.deepEqual(requests.map(({ args }) => args), [['tasks', 'preview', 'cleanup', '--json']]);
  assert.match(requests[0]?.file ?? '', /extensions\\pub\.ai-os-care/);
  assert.deepEqual([requests[0]?.timeoutMs, requests[0]?.killTree], [180_000, true]);
});
