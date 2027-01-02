import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { firstModal, secondModal } from '../cleanup/modalText';
import { parsePreview } from '../root/rootAnswers';
import { ACTION_IDS, type ActionIds } from '../root/rootIds';
import type { HeldPreview } from '../root/rootOutcome';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import { GOLDEN_ROOT } from './support/paths';
import { critical } from './support/suites';

/**
 * The confirmation modals' words, built from a preview read by the REAL `parsePreview` over the daemon's golden.
 */

function previewBody(edit: (actions: Record<string, unknown>[]) => void = () => undefined): Record<string, unknown> {
  const body = JSON.parse(fs.readFileSync(path.join(GOLDEN_ROOT, 'head', 'act-a4-preview.json'), 'utf8')) as Record<string, unknown>;
  edit(body.actions as Record<string, unknown>[]);
  return body;
}

function held(ids: ActionIds, body = previewBody()): HeldPreview {
  const preview = parsePreview(JSON.stringify(body), { distro: 'Ubuntu', target: DEFAULT_TARGET, ids, takenAtMs: 0 });
  assert.ok(!('kind' in preview), JSON.stringify(preview).slice(0, 300));
  return preview;
}

function withActions(...extra: Record<string, unknown>[]): Record<string, unknown> {
  return previewBody((actions) => actions.push(...extra));
}

function action(id: string, what: string, count: number, bytes: number): Record<string, unknown> {
  return { id, summary: '', status: 'previewed', reason: '', preview: { what, available: true, count, bytes, items: [] } };
}

critical('the second confirmation (§7.3): A5, A6Unused, A8, A11, A12 — each named with the setting it used; none for the others', () => {
  const second = secondModal(['A4', 'A5', 'A6Unused', 'A8', 'A11', 'A12']);
  assert.ok(second !== undefined);
  assert.equal(second.confirm, 'Clean anyway');
  for (const setting of ['containers.stoppedOlderThanDays', 'images.unusedOlderThanDays', 'auto.A8', 'processes.idleOlderThanHours', 'the timer never runs it']) {
    assert.ok(second.detail.includes(setting), setting);
  }
  assert.doesNotMatch(second.detail, /^A4 /m);
  assert.equal(secondModal(['A4', 'A5Testcontainers', 'A6', 'A7', 'A9']), undefined);
  for (const id of ACTION_IDS.filter((a) => !['A5', 'A6Unused', 'A8', 'A11', 'A12'].includes(a))) {
    assert.equal(secondModal([id]), undefined, id);
  }
});

critical('E6.S3 review A3: the modal has ONE block per id the confirm acts on — in that order — whatever the daemon answered', () => {
  const body = withActions(action('A9', 'apt', 1, 1), action('A8', 'npm', 1, 1), action('A7', 'not asked', 9, 9));
  const modal = firstModal(held(['A4', 'A8', 'A9'], body), true);
  const heads = modal.detail.split('\n\n').filter((b) => /^A\d/.test(b)).map((b) => b.split(' ')[0]);
  assert.deepEqual(heads, ['A4', 'A8', 'A9'], 'the confirmed ids, not the answer\'s entries');
  assert.doesNotMatch(modal.detail, /not asked/);
});
