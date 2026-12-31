import assert from 'node:assert/strict';

import type { StatusAnswer } from '../client/outcome';
import { volumeMarkOf } from '../statusBar/statusBarModel';
import { answered, headBody, type Body } from './support/outcomes';
import { critical } from './support/suites';

/**
 * The status bar's VOLUME mark: a critical `disk.volumeFree` adds ` · D: low space` and the volume's figures.
 */

function statusAnswer(body: Body): StatusAnswer {
  const outcome = answered('status', body);
  assert.ok(outcome.kind === 'answered' && outcome.answer.verb === 'status');

  return outcome.answer;
}

/** The daemon's own regenerated golden — what its CLI answers — with the golden's `disk.volumeFree` verdict at `level`. */
function goldenWith(level: string, volumeLevel?: string): Body {
  const body = headBody('status');
  const verdict = (body.verdicts as Record<string, unknown>[]).find((v) => v.id === 'disk.volumeFree');
  assert.ok(verdict !== undefined, 'the golden carries the disk.volumeFree verdict — the daemon wrote it');
  verdict.level = level;
  if (volumeLevel !== undefined) {
    const lettered = (body.disk as Record<string, unknown>).lettered as Record<string, unknown>[];
    const d = lettered.find((v) => v.letter === 'D');
    assert.ok(d !== undefined, 'the golden lists D');
    d.level = volumeLevel;
  }

  return body;
}

critical("contract: the golden with ONLY D's level and the verdict set to critical marks the bar with D and the golden's own figures", () => {
  const body = goldenWith('critical', 'critical');

  const mark = volumeMarkOf(statusAnswer(body));

  assert.equal(mark.text, ' · D: low space');
  assert.equal(mark.level, 'critical');
  assert.equal(mark.lines[0], 'D: 23.1 GiB free (11.8 %), read under a minute ago by the full run', "the golden's own figures and basis (age 0)");
});
