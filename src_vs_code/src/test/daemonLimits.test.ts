import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { LIMIT_FIELDS } from '../shared/daemonLimits';
import { REPOSITORY_ROOT } from './support/paths';
import { additional } from './support/suites';

/**
 * Values that MIRROR the daemon are read from its own `status.limits`, field by field, with today's values as the
 * fallback — never a second setting that can drift.
 */

interface ContractField {
  readonly name: string;
  readonly unit: string;
  readonly min: number;
  readonly max: number;
  readonly default: number;
}

/** The daemon's generated contract of `status.limits` (daemon #17, `StatusLimits.Fields`) — the field names come from HERE. */
function contract(): readonly ContractField[] {
  const file = JSON.parse(fs.readFileSync(path.join(REPOSITORY_ROOT, 'contracts', 'status-limits.json'), 'utf8')) as { object: string; fields: ContractField[] };
  assert.equal(file.object, 'limits');
  return file.fields;
}

additional('the reader is held EQUAL to contracts/status-limits.json: every field the daemon publishes, its range and its default', () => {
  const fields = contract();
  // The comparison below is derived from the contract; this only proves the contract was READ (a parse that found nothing
  // would compare empty with empty) — known instances from three daemon changes, never the whole list a second time.
  const names = fields.map((f) => f.name);
  for (const known of ['historyRetentionDays', 'drainGraceMilliseconds', 'mcpCpuWindowMilliseconds']) {
    assert.ok(names.includes(known), `the contract lists ${known} (read ${names.length} fields)`);
  }
  assert.deepEqual(LIMIT_FIELDS.map((f) => ({ name: f.name, min: f.min, max: f.max, default: f.default })), fields.map((f) => ({ name: f.name, min: f.min, max: f.max, default: f.default })));
});
