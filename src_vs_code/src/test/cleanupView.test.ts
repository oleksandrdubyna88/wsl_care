import assert from 'node:assert/strict';

import { deriveCleanup, type CleanupState } from '../cleanup/cleanupView';
import type { Snapshot } from '../state/outcomeStore';
import { answered, headBody, type Body } from './support/outcomes';
import { additional } from './support/suites';

/** The cleanup controls, derived from the daemon's goldens and the journal. */

const IDLE: CleanupState = { entries: [], results: [], flowBusy: false };

function snapshot(status: Body, preview: Body | null = headBody('preview')): Snapshot {
  return { status: answered('status', status), preview: preview === null ? undefined : answered('preview', preview), doctor: undefined, checking: false };
}

additional('E6.S3 review C2: absent is not zero — an unread count reads "? objects" (no button), unread bytes "? GB"; a real 0 is "nothing to clean"', () => {
  const preview = headBody('preview');
  const rows = preview.rows as Body[];
  rows[0] = { ...rows[0], count: undefined, reclaimableBytes: 5e9 };
  rows[1] = { ...rows[1], count: 3, reclaimableBytes: undefined };
  rows[2] = { ...rows[2], count: 0, reclaimableBytes: 0 };
  const { controls } = deriveCleanup(snapshot(headBody('status'), preview), IDLE);
  const [first, second, third] = controls.rows;
  assert.deepEqual([first?.note, first?.enabled], ['? objects · 5.0 GB', false]);
  assert.deepEqual([second?.note, second?.enabled], ['3 · ? GB', true]);
  assert.deepEqual([third?.note, third?.enabled], ['nothing to clean', false]);
});
