import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { ACTION_IDS } from '../root/rootIds';
import { REPOSITORY_ROOT } from './support/paths';
import { additional } from './support/suites';

/**
 * The action ids a root call may carry are the daemon's own registry.
 */

const ACTIONS_JSON = path.join(REPOSITORY_ROOT, 'contracts', 'actions.json');

additional('the compiled registry is EXACTLY the ids of contracts/actions.json — the daemon writes that file from ActionId.All', () => {
  const contract = JSON.parse(fs.readFileSync(ACTIONS_JSON, 'utf8')) as { ids: string[] };
  assert.ok(contract.ids.length >= 19, `only ${contract.ids.length} ids read`);
  assert.deepEqual([...ACTION_IDS].sort(), [...contract.ids].sort());
});
