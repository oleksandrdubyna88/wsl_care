import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { judgedFolderOf } from '../archive/judgedFolder';
import { configOutcomeOf } from '../config/configCall';
import { GOLDEN_ROOT } from './support/paths';
import { exited } from './support/recordingRunner';
import { critical } from './support/suites';

/**
 * The ONE user-layer writer: one key, two values (a folder the daemon accepted, or the empty value that stops the
 * archive), unprivileged.
 */

function golden(name: string): Record<string, unknown> {
  return JSON.parse(fs.readFileSync(path.join(GOLDEN_ROOT, 'head', name), 'utf8')) as Record<string, unknown>;
}

critical('judgedFolderOf: the accepted report\'s folder, as the daemon spelt it — and nothing from a refused or odd report', () => {
  assert.equal(judgedFolderOf(golden('archive-check-base.json')), '/mnt/v/ai-archive');
  assert.equal(judgedFolderOf(golden('archive-check-base-refused.json')), undefined, 'a refused folder is never written');
  const accepted = golden('archive-check-base.json');
  for (const odd of [{ accepted: 'true' }, { folder: 42 }, { folder: '' }, { folder: '-u' }, { folder: 'a\u0007b' }, { folder: 'x'.repeat(1025) }]) {
    assert.equal(judgedFolderOf({ ...accepted, ...odd }), undefined, JSON.stringify(odd).slice(0, 60));
  }
});

critical('the outcome is read by the exit alone: 0 written (its line), 2 refused, 81 not as root, 70 a defect', () => {
  assert.deepEqual(configOutcomeOf(exited(0, 'archive.baseFolder = /mnt/v/ai-archive (user)\n'), 'Ubuntu'), { kind: 'written', line: 'archive.baseFolder = /mnt/v/ai-archive (user)', notes: '' });
  assert.deepEqual(configOutcomeOf(exited(2, '', 'wsl-care: archive.baseFolder: refused (on-system-drive): no. Nothing was written.\n'), 'Ubuntu'), { kind: 'refused', messages: ['wsl-care: archive.baseFolder: refused (on-system-drive): no. Nothing was written.'] });
  assert.equal(configOutcomeOf(exited(81, '', 'wsl-care: run it as that user.\n'), 'Ubuntu').kind, 'notAsRoot');
  assert.equal(configOutcomeOf(exited(70, '', 'wsl-care: internal error: x\n'), 'Ubuntu').kind, 'internalDefect');
  assert.deepEqual(configOutcomeOf({ kind: 'timedOut', timeoutMs: 20_000, treeEnded: false, stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) }, 'Ubuntu'), { kind: 'timedOut', timeoutMs: 20_000 });
  assert.equal(configOutcomeOf({ kind: 'failedToStart', reason: 'no' }, 'Ubuntu').kind, 'wslFailed');
});
