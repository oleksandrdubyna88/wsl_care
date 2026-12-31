import assert from 'node:assert/strict';

import { SingleFlight } from '../shared/singleFlight';
import { additional } from './support/suites';

/**
 * The "one in flight, one more when asked meanwhile" rule the Windows tasks' hosts share.
 */

additional('one at a time: three requests at once run the work twice — the flight and ONE more, which the later two share', async () => {
  let runs = 0;
  const flight = new SingleFlight(() => { runs += 1; return Promise.resolve(); });
  await Promise.all([flight.request(), flight.request(), flight.request()]);
  assert.equal(runs, 2);
  assert.equal(flight.running, false);
});
