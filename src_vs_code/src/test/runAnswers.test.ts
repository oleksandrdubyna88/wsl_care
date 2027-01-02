import assert from 'node:assert/strict';

import { parseRunShow } from '../cleanup/runAnswers';
import { goldenFile } from './support/paths';
import { additional } from './support/suites';

/** The run reads' answers as the extension types them. Run it when the daemon's record of an action gets a field. */

additional('the exact count of entries kept in use is read past the capped list, and a record without it is "not said", never 0', () => {
  const ofTemp = parseRunShow(goldenFile('runs-show-temp.json')).line?.actions[0];
  assert.equal(ofTemp?.id, 'A23');
  assert.equal(ofTemp?.keptInUse, 23, 'the list of kept entries in the same answer ends at 20');
  const older = parseRunShow(goldenFile('runs-show-done.json')).line?.actions[0];
  assert.equal(older?.id, 'A10');
  assert.equal(older?.keptInUse, undefined);
});
