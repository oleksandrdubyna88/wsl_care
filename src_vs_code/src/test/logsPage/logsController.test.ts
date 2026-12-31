import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import type { ReadOutcome, VerbOutcome } from '../../client/outcome';
import { type RunRead } from '../../client/verbs';
import { LogsController } from '../../logsPage/logsController';
import type { LogsView } from '../../logsPage/logsView';
import { answered, headBody } from '../support/outcomes';
import { MapStore } from '../support/memento';
import { GOLDEN_ROOT } from '../support/paths';
import { critical } from '../support/suites';
import { withZone } from '../support/zone';

/**
 * The Logs page's host side: the reads are recorded and answered from the goldens.
 */

const RUN = '20261005T080000Z-4242';
/** 2026-10-05 12:00 in Kyiv. */
const NOW = Date.parse('2026-10-05T09:00:00Z');

function golden(name: string): Record<string, unknown> {
  return JSON.parse(fs.readFileSync(path.join(GOLDEN_ROOT, 'head', name), 'utf8')) as Record<string, unknown>;
}

const ANSWERS: { readonly [K in RunRead['read']]: string } = { logs: 'logs-local-day.json', runs: 'runs-local-day.json', runsShow: 'runs-show-done.json', archiveStatus: 'archive-status.json', archivePreview: 'archive-preview.json', archiveCheckBase: 'archive-check-base.json', configGet: 'config-get.json', archiveList: 'archive-list.json' };

/** A status answer naming `runId` as the last cleanup. */
function statusWith(runId: string): VerbOutcome {
  const body = headBody('status');
  body.lastCleanup = { runId, startedAt: '2026-10-05T08:00:00+00:00', trigger: 'manual', freedBytes: 1000, count: 1 };
  return answered('status', body);
}

class World {
  readonly views: LogsView[] = [];
  answer: (request: RunRead) => ReadOutcome = (request) => ({ kind: 'read', read: request.read, distro: 'Ubuntu', body: golden(ANSWERS[request.read]) });
  readonly controller = new LogsController({
    durable: new MapStore(),
    read: (request) => Promise.resolve(this.answer(request)),
    status: () => statusWith(RUN),
    post: (view) => { this.views.push(view); },
    wallNow: () => NOW,
  });

  view(): LogsView {
    const last = this.views.at(-1);
    assert.ok(last !== undefined, 'a view was posted');
    return last;
  }
}

/** Every test runs in Kyiv, the zone held across its awaits (`withZone` restores it once the promise settles, review K1). */
const KYIV = 'Europe/Kyiv';

critical('review C1: an answer with `problem` (the history could not be read, exit 4) is its own state — no figures, the reason shown', async () => {
  await withZone(KYIV, async () => {
    const w = new World();
    const problem = `history.jsonl could not be read: permission denied${String.fromCharCode(0x202e)}`;
    w.answer = (request) => ({ kind: 'read', read: request.read, distro: 'Ubuntu', body: { ...golden(ANSWERS[request.read]), freedBytes: 0, problem } });
    await w.controller.receive({ type: 'today' });
    const view = w.view();
    const expected = `the run history could not be read: history.jsonl could not be read: permission denied${String.fromCharCode(0xfffd)} — no figures`;
    for (const block of view.blocks) {
      assert.equal(block.state, 'failed', block.id);
      assert.deepEqual(block.lines, [], `${block.id}: no figure shown as fact`);
      assert.deepEqual(block.tables, [], `${block.id}: no table shown as fact`);
      assert.equal(block.notes[0], expected);
    }
    assert.equal(view.runList.state, 'failed');
    assert.deepEqual(view.runList.rows, []);
    assert.deepEqual(view.runList.notes, [expected]);
    await w.controller.receive({ type: 'thisRun' });
    assert.ok(w.view().blocks.every((b) => b.state === 'failed' && b.lines.length === 0), 'This run too');
  });
});
