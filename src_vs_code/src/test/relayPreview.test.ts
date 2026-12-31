import assert from 'node:assert/strict';

import { parsePreview } from '../root/rootAnswers';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import { relayKeys, relayPreviewBody } from './support/relayBodies';
import { critical } from './support/suites';

/**
 * A21's preview held by the REAL `parsePreview`: its `shown` processes are validated one by one.
 */

const CONTEXT = { distro: 'Ubuntu', target: DEFAULT_TARGET, ids: ['A21'], takenAtMs: 0 } as const;

critical('an A21 entry that is not a canonical pid:start refuses the preview — nothing can be confirmed', () => {
  for (const bad of ['1:5', '5:1 --timer', 'x', 5]) {
    const outcome = parsePreview(JSON.stringify(relayPreviewBody([...relayKeys(1), bad as string])), CONTEXT);
    assert.equal('kind' in outcome && outcome.kind, 'shownListInvalid', JSON.stringify(bad));
    assert.match(JSON.stringify(outcome), /entry 2 of its shown list is not a process as pid:start/);
  }
});
