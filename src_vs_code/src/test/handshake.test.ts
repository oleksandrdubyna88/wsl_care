import assert from 'node:assert/strict';

import { parseAnswer } from '../client/handshake';
import type { Answer, Failure } from '../client/outcome';
import { golden, goldenSets } from './support/paths';
import { additional, critical } from './support/suites';

/**
 * The per-verb schema handshake, replayed over EVERY golden set present: an unknown major blanks only that verb.
 */

const VERBS = ['status', 'preview', 'doctor'] as const;

function isAnswer(result: Answer | Failure): result is Answer {
  return 'verb' in result;
}

function edited(set: string, verb: (typeof VERBS)[number], edit: (body: Record<string, unknown>) => void): string {
  const body = golden(set, verb);
  edit(body);
  return JSON.stringify(body);
}

for (const set of goldenSets()) {
  for (const verb of VERBS) {
    critical(`${set}/${verb}.json parses with its schema accepted`, () => {
      const result = parseAnswer(verb, JSON.stringify(golden(set, verb)));
      assert.ok(isAnswer(result), JSON.stringify(result));
      assert.equal(result.verb, verb);
      assert.ok('schemaVersion' in result && result.schemaVersion === 1);
    });

    critical(`${set}/${verb}.json with an unknown schemaVersion major says the extension is too old for THIS verb`, () => {
      const result = parseAnswer(verb, edited(set, verb, (b) => { b.schemaVersion = 2; }));
      assert.deepEqual(result, { kind: 'needsNewerExtension', schemaVersion: 2 });
    });
  }
}

additional('a verdict with an unknown level reads as unknown; one without an id is left out; extra keys ignored', () => {
  const body = { schemaVersion: 1, verdicts: [{ id: 'a', level: 'purple', extra: true }, { level: 'ok' }, { id: 'b', level: 'warn', value: '1', limit: '2', reason: '3' }] };
  const result = parseAnswer('status', JSON.stringify(body));
  assert.ok(isAnswer(result) && result.verb === 'status');
  assert.deepEqual(result.verdicts, [
    { id: 'a', level: 'unknown', value: undefined, limit: undefined, reason: undefined },
    { id: 'b', level: 'warn', value: '1', limit: '2', reason: '3' },
  ]);
});
