import assert from 'node:assert/strict';

import { ARCHIVE_CAPABILITY, deriveArchive, retentionBadge, type ArchiveState } from '../archive/archiveView';
import type { ReadOutcome } from '../client/outcome';
import { bodyOf, type Body } from './support/body';
import { goldenFile } from './support/paths';
import { additional, critical } from './support/suites';

/**
 * The archive's part of the panel, derived from the daemon's `archive status` / `archive preview` answers and the
 * capabilities its `status` advertised.
 */

function read(read: 'archiveStatus' | 'archivePreview', body: Record<string, unknown>): ReadOutcome {
  return { kind: 'read', read, distro: 'Ubuntu', body };
}

const CAPABLE = [ARCHIVE_CAPABILITY, 'archive.preview', 'archive.run'];

function state(overrides: Partial<ArchiveState> = {}): ArchiveState {
  return { status: read('archiveStatus', goldenFile('archive-status.json')), preview: read('archivePreview', goldenFile('archive-preview.json')), capabilities: CAPABLE, busy: '', reading: false, asked: true, unavailable: '', cleanupFree: true, a13Offered: true, ...overrides };
}

/** The golden preview's agents, each read through `bodyOf` — no cast stands in for the daemon's shape (the code round of follow-up 2). */
function goldenAgents(): Body[] {
  const agents = goldenFile('archive-preview.json').agents;
  assert.ok(Array.isArray(agents), 'the golden preview lists its agents');
  return agents.map((agent: unknown, i: number) => bodyOf(agent, `archive-preview.json agents[${i}]`));
}

additional('the retention badge shows EXACTLY when the agent\'s own retention is below the effective age', () => {
  const agent = (days: number, known: boolean, age: number): Record<string, unknown> => ({ retention: { known, days }, effectiveAgeDays: age });
  assert.equal(retentionBadge(agent(30, true, 14)), '', 'retention above the age');
  assert.equal(retentionBadge(agent(14, true, 14)), '', 'equal: the archive takes them on the same day the agent would delete them');
  assert.equal(retentionBadge(agent(7, true, 14)), 'sessions are deleted before the archive takes them at 14 d', 'the retention beside it says "after 7 d"; the badge says what is at risk — sessions — and never repeats the retention');
  assert.equal(retentionBadge(agent(7, false, 14)), '', 'an unknown retention says nothing it does not know');
  const preview = goldenFile('archive-preview.json');
  const agents = goldenAgents().map((agent, i) => (i === 0 ? { ...agent, retention: { known: true, days: 7, source: 's' } } : agent));
  assert.equal(deriveArchive(state({ preview: read('archivePreview', { ...preview, agents }) })).agents[0]?.badge, 'sessions are deleted before the archive takes them at 14 d');
});

critical('Open archive… can always be pressed: the page also shows the archive of Windows, and WSL may be stopped', () => {
  const stopped = deriveArchive(state({ status: undefined, preview: undefined, capabilities: undefined, unavailable: 'WSL is stopped', cleanupFree: false }));
  assert.deepEqual(stopped.buttons.filter((button) => button.enabled).map(({ id }) => id), ['openArchive']);
});
