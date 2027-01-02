import assert from 'node:assert/strict';

import { ArchiveController } from '../../archivePage/archiveController';
import type { ArchivePageView } from '../../archivePage/archiveView';
import type { ReadOutcome } from '../../client/outcome';
import { bodyOf } from '../support/body';
import { answered, headBody } from '../support/outcomes';
import { recordingRestore, type RecordingRestore } from '../support/archiveRestore';
import { goldenFile } from '../support/paths';
import { additional, critical } from '../support/suites';

/**
 * The Archive page's host side: it shows what `archive list --json` answers and acts on an index into the list it
 * holds, never on a value the page sends.
 */

type Entry = Record<string, unknown>;

/** The golden list's one entry — every fixture entry below is this shape with some fields edited. */
function goldenEntry(): Entry {
  const entries = goldenFile('archive-list.json').entries;
  assert.ok(Array.isArray(entries), 'archive-list.json carries entries');
  return bodyOf(entries[0], 'archive-list.json entries[0]');
}

const ENTRY: Entry = goldenEntry();

/** The golden list answer with `entries` in place of its one — each entry the golden's shape, its fields edited. */
function listWith(entries: readonly Entry[]): Record<string, unknown> {
  return { ...goldenFile('archive-list.json'), entries: entries.map((e) => ({ ...ENTRY, ...e })) };
}

function read(body: Record<string, unknown>): ReadOutcome {
  return { kind: 'read', read: 'archiveList', distro: 'Ubuntu', body };
}

interface Harness {
  readonly controller: ArchiveController;
  readonly views: ArchivePageView[];
  /** What the next read answers — a test replaces it. */
  readonly script: { answer: () => Promise<ReadOutcome> };
  readonly restore: RecordingRestore;
}

function harness(): Harness {
  const views: ArchivePageView[] = [];
  const script = { answer: (): Promise<ReadOutcome> => Promise.resolve(read(goldenFile('archive-list.json'))) };
  const restore = recordingRestore();
  const controller = new ArchiveController({ read: () => script.answer(), status: () => answered('status', headBody('status')), post: (view) => { views.push(view); }, restore, windows: { read: () => assert.fail('nobody chose Windows'), copy: () => ({ kind: 'checking' }), probe: () => undefined } });

  return { controller, views, script, restore };
}

function last(h: Harness): ArchivePageView {
  const view = h.views.at(-1);
  assert.ok(view !== undefined, 'a view was posted');
  return view;
}

/** A verified entry removed at its source — selectable — in `month`. */
function restorable(id: string, month = '2000/01'): Entry {
  return { entryId: id, agent: 'claude-code', month, key: `projects/p/${id}.jsonl`, status: 'sourceRemoved', verified: true, archivedAtUtc: '2000-01-01T00:00:00+00:00' };
}

const R1 = '00000000000000a1';
const R2 = '00000000000000a2';
const R3 = '00000000000000a3';

additional('a very long path never shows a folder name while the full paths are off', async () => {
  const h = harness();
  const key = `projects/${'f'.repeat(450)}/s1.jsonl`;
  h.script.answer = () => Promise.resolve(read(listWith([{ ...restorable(R1), key }])));
  await h.controller.receive({ type: 'ready' });
  await h.controller.receive({ type: 'expandMonth', index: 0, generation: last(h).generation });
  const session = (): string | undefined => last(h).agents[0]?.months[0]?.rows[0]?.cells[0];
  assert.equal(session(), '…/s1.jsonl');
  await h.controller.receive({ type: 'showPaths' });
  assert.ok(session()?.startsWith('projects/fff'), 'the whole path when the person asks for it');
});

additional('an index from an OLDER view is refused and told — never applied to a list it was not chosen from', async () => {
  const h = harness();
  h.script.answer = () => Promise.resolve(read(listWith([restorable(R1), restorable(R2, '2000/02')])));
  await h.controller.receive({ type: 'ready' });
  const old = last(h).generation;
  await h.controller.receive({ type: 'refresh' });
  assert.notEqual(last(h).generation, old, 'a new read is a new generation');
  for (const message of [{ type: 'expandMonth', index: 0, generation: old }, { type: 'toggleEntry', index: 0, generation: old }, { type: 'selectMonth', index: 0, generation: old }]) {
    await h.controller.receive(message);
    assert.match(last(h).notice, /list changed since the page was drawn/, JSON.stringify(message));
  }
  assert.ok(last(h).agents.every((a) => a.months.every((m) => !m.expanded)));
  assert.equal(last(h).selection.count, 0);
});

critical('Restore hands the HOST selection, in the order of the list, as text to the cleanup host — refused with nothing selected, while a restore runs, or while the host blocks it', async () => {
  const h = harness();
  h.script.answer = () => Promise.resolve(read(listWith([restorable(R1), restorable(R2), restorable(R3)])));
  await h.controller.receive({ type: 'ready' });
  await h.controller.receive({ type: 'restore' });
  assert.match(last(h).notice, /Select at least one session/);
  for (const index of [2, 0]) {
    await h.controller.receive({ type: 'toggleEntry', index, generation: last(h).generation });
  }
  h.restore.facts = () => ({ inFlight: false, state: '', blocker: 'a run is in flight' });
  assert.equal(h.controller.view().selection.restoreEnabled, false);
  assert.equal(h.controller.view().selection.line, 'Restore is not available: a run is in flight.');
  await h.controller.receive({ type: 'restore' });
  assert.match(last(h).notice, /Restore is not available: a run is in flight/);
  h.restore.facts = () => ({ inFlight: true, state: 'Restoring… archived sessions', blocker: 'a run is in flight' });
  assert.equal(h.controller.view().selection.line, 'Restoring… archived sessions');
  await h.controller.receive({ type: 'restore' });
  assert.match(last(h).notice, /already running/);
  assert.deepEqual(h.restore.started, []);
  h.restore.facts = () => ({ inFlight: false, state: '', blocker: '' });
  await h.controller.receive({ type: 'restore' });
  assert.deepEqual(h.restore.started, [[R1, R3]], 'the order of the list, the ids as text');
});
