import assert from 'node:assert/strict';

import { CleanupJournal, JOURNAL_KEY, type NewEntry } from '../cleanup/journal';
import { runIdOf, type RunId } from '../root/rootIds';
import { MapStore } from './support/memento';
import { additional } from './support/suites';

/**
 * The cleanup journal, persisted in a `globalState`-shaped store: what a reload reads back.
 */

const NOW = Date.parse('2026-10-05T10:05:00.000Z');

function journalOver(store: MapStore): CleanupJournal {
  return new CleanupJournal(store, () => NOW);
}

function run(id: string): RunId {
  const runId = runIdOf(id);
  assert.ok(runId !== undefined, id);
  return runId;
}

const UNRESOLVED: NewEntry = { kind: 'unresolved', op: 'clean', distro: 'Ubuntu', actions: ['A4'], since: '2026-10-05T10:00:00.000Z' };
const RUN: NewEntry = { kind: 'run', op: 'clean', distro: 'Ubuntu', actions: ['A4'], since: '2026-10-05T10:00:00.000Z', runId: run('20261005T100000Z-77') };

additional('a store another build (or a corruption) wrote is read entry by entry: the valid ones kept, every other dropped — never a crash', () => {
  const store = new MapStore();
  store.values.set(JOURNAL_KEY, {
    entries: [
      { ...RUN, id: 'a' },
      { ...RUN, id: 'b', runId: '20261005T100000Z-077' },
      { ...RUN, id: 'c', kind: 'paused' },
      { ...RUN, id: 'd', actions: ['A4', 'rm -rf /'] },
      { ...RUN, id: 'e', since: 'yesterday' },
      { ...RUN, id: 'f', distro: '' },
      { ...RUN, id: 'g', op: 'shutdown' },
      { ...UNRESOLVED, id: 'h', actions: ['collect'] },
      { ...UNRESOLVED, id: 'i', actions: [] },
      7,
      null,
    ],
    removed: [],
  });
  assert.deepEqual(journalOver(store).entries().map((e) => e.id), ['a', 'h']);
  for (const junk of [undefined, 'x', 42, [{ ...RUN, id: 'v1' }], { entries: 'x' }]) {
    store.values.set(JOURNAL_KEY, junk);
    assert.deepEqual(journalOver(store).entries(), [], JSON.stringify(junk));
  }
});
