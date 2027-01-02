import assert from 'node:assert/strict';

import { barView } from '../statusBar/statusBarModel';
import { answered, headBody, type Body } from './support/outcomes';
import { critical } from './support/suites';

/**
 * The status bar's colour from the daemon's `verdicts`, over the `head` golden and edited copies.
 */

function verdict(body: Body, id: string, level: string): Body {
  const verdicts = body.verdicts as { id: string; level: string }[];
  const found = verdicts.find((v) => v.id === id);
  assert.ok(found !== undefined, id);
  found.level = level;

  return body;
}

/** The head golden with its one relevant warning (E15.S5: the captured full run's `host.compression`, 9.86 GiB) set to ok — the
 * calm machine the tests below colour one verdict at a time. */
function calm(): Body {
  return verdict(headBody('status'), 'host.compression', 'ok');
}

critical("what wsl-care itself costs never colours the bar (#230)", () => {
  const body = calm() as { verdicts: { id: string }[] };
  const ids = body.verdicts.filter((v) => v.id.startsWith('selfCost.')).map((v) => v.id);
  assert.equal(ids.length, 4);
  for (const id of ids) {
    assert.equal(barView(answered('status', verdict(calm(), id, 'warn'))).level, barView(answered('status', calm())).level, id);
  }
});

critical('a memory warning colours the bar warn, a critical memory or kernel verdict colours it critical — the worst wins', () => {
  assert.equal(barView(answered('status', verdict(calm(), 'memory.swap', 'warn'))).level, 'warn');
  assert.equal(barView(answered('status', verdict(headBody('status'), 'memory.available', 'critical'))).level, 'critical');
  assert.equal(barView(answered('status', verdict(headBody('status'), 'kernel.oomKills', 'critical'))).level, 'critical');
  const both = verdict(verdict(headBody('status'), 'memory.swap', 'warn'), 'memory.fragmentation', 'critical');
  assert.equal(barView(answered('status', both)).level, 'critical');
});
