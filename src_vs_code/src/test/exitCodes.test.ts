import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { DAEMON_EXIT } from '../client/exitCodes';
import { REPOSITORY_ROOT } from './support/paths';
import { critical } from './support/suites';

/**
 * The client's exit-code names are the daemon's: read from the contract the daemon writes, never retyped.
 */

const EXIT_CODES_JSON = path.join(REPOSITORY_ROOT, 'contracts', 'exit-codes.json');

function contractCodes(): Map<string, number> {
  const json = JSON.parse(fs.readFileSync(EXIT_CODES_JSON, 'utf8')) as { codes: { name: string; code: number }[] };
  return new Map(json.codes.map((c) => [c.name, c.code]));
}

critical('the client names EXACTLY the codes of contracts/exit-codes.json — the daemon writes that file from ExitCode', () => {
  const contract = contractCodes();
  assert.ok(contract.size >= 16, `only ${contract.size} codes read from the contract`);
  assert.deepEqual(Object.fromEntries(Object.entries(DAEMON_EXIT).sort()), Object.fromEntries([...contract.entries()].sort()),
    'a code the daemon added without a name here is an exit the act paths would read as an unknown failure');
});
