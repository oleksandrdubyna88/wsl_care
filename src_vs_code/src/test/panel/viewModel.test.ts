import assert from 'node:assert/strict';

import { FIELD_MAP, isArriving, type ReadRow } from '../../panel/fieldMap';
import { at } from '../../panel/jsonPath';
import type { PanelView, ViewRow } from '../../panel/view';
import { buildPanelView } from '../../panel/viewModel';
import type { Snapshot } from '../../state/outcomeStore';
import { answered, goldenOutcomes, headBody, setAt } from '../support/outcomes';
import { critical } from '../support/suites';

/**
 * The panel's view model, built from the field map over the golden answers: a row without a figure says why — never
 * blank, never a made-up 0.
 */

function snapshot(parts: Partial<Snapshot> = {}): Snapshot {
  return { status: undefined, preview: undefined, doctor: undefined, checking: false, ...parts };
}

function rowOf(view: PanelView, id: string): ViewRow {
  const row = view.sections.flatMap((s) => s.rows).find((r) => r.id === id);
  assert.ok(row !== undefined, `no row ${id}`);
  return row;
}

critical('every row the field map READS exists at its path in the head goldens — the table names real fields', () => {
  const bodies = { status: headBody('status'), preview: headBody('preview'), doctor: headBody('doctor') };
  const missing = FIELD_MAP.filter((r): r is ReadRow => !isArriving(r)).filter((r) => at(bodies[r.verb], r.path) === undefined).map((r) => `${r.verb} ${r.path}`);
  assert.deepEqual(missing, []);
});

critical('a folder walk that was cut shows a lower bound, and the worktrees name their part of build output', () => {
  const size = (bytes: number) => ({ available: true, bytes });
  const rows = [
    { id: 'git-worktrees', path: '/w', size: size(5e9), complete: false, buildOutput: size(2e9), growthSincePrevious: { available: false, reason: 'cut' } },
    { id: 'user-cache', path: '/c', size: size(1e9), complete: true, growthSincePrevious: size(1e9) },
  ];
  const view = buildPanelView(snapshot({ ...goldenOutcomes(), status: answered('status', setAt(headBody('status'), 'folders.folders', rows)) }));
  assert.deepEqual(rowOf(view, 'folders.sizes').items.map((item) => item[2]), ['at least 5.0 GB (build output at least 2.0 GB)', '1.0 GB']);
});

critical('an unavailable PARENT reads "unavailable — <its reason>" on every row under it, never "update the daemon"', () => {
  const memory = setAt(headBody('status'), 'vm.memory', { available: false, reason: '/proc/meminfo could not be read' });
  const view = buildPanelView(snapshot({ ...goldenOutcomes(), status: answered('status', memory) }));
  for (const id of ['memory.total', 'memory.availablePercent', 'memory.fragmentation', 'swap.used', 'swap.total']) {
    assert.equal(rowOf(view, id).value, 'unavailable — /proc/meminfo could not be read', id);
    assert.equal(rowOf(view, id).state, 'unavailable', id);
  }

  const vm = setAt(headBody('status'), 'vm', { available: false, reason: 'no procfs to read' });
  const whole = buildPanelView(snapshot({ ...goldenOutcomes(), status: answered('status', vm) }));
  for (const id of ['memory.total', 'memory.unattributed', 'holders.processes', 'disk.distro', 'containers.now']) {
    assert.equal(rowOf(whole, id).value, 'unavailable — no procfs to read', id);
  }
});
