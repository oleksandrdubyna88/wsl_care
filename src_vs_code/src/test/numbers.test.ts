import assert from 'node:assert/strict';

import { DEFAULT_NUMBERS, NUMBER_SETTINGS, numberOf, readNumbers } from '../settings/numbers';
import { additional } from './support/suites';

/**
 * The `wslCare.*` number settings: a value outside its range never reaches the code.
 */

additional('a value read back is an integer inside its range: out of range clamped, anything else the default', () => {
  const s = NUMBER_SETTINGS.detachSeconds;
  assert.equal(numberOf(s, 900), 900);
  assert.equal(numberOf(s, 5), s.minimum, 'a hand-edited value below the worst case is clamped up to the minimum');
  assert.equal(numberOf(s, 10 ** 9), s.maximum);
  for (const bad of [undefined, null, '900', 900.5, Number.NaN, Number.POSITIVE_INFINITY, [900], { value: 900 }]) {
    assert.equal(numberOf(s, bad), s.default, JSON.stringify(bad));
  }
  const read = readNumbers((key) => (key === 'cleanup.followPollSeconds' ? 10 : undefined));
  assert.deepEqual(read, { ...DEFAULT_NUMBERS, followPollSeconds: 10 });
});
