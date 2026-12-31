import assert from 'node:assert/strict';
import * as fs from 'node:fs';

import { deriveCleanup, type CleanupState } from '../cleanup/cleanupView';
import { MAX_TEXT } from '../panel/format';
import type { PanelView } from '../panel/view';
import { buildPanelView } from '../panel/viewModel';
import type { Snapshot } from '../state/outcomeStore';
import { Element, runPageScript, type Page } from './support/pageHarness';
import { answered, goldenOutcomes, headBody } from './support/outcomes';
import { goldenSets, PAGE_SCRIPT } from './support/paths';
import { critical } from './support/suites';

/**
 * `media/panel.js`, exactly the file the webview loads, RUN in the strict harness, which throws on every HTML sink and
 * every member it does not model.
 */

function snapshot(parts: Partial<Snapshot>): Snapshot {
  return { status: undefined, preview: undefined, doctor: undefined, checking: false, ...parts };
}

function load(): { page: Page; root: Element } {
  const root = new Element('MAIN');
  return { page: runPageScript(fs.readFileSync(PAGE_SCRIPT, 'utf8'), { panel: root }), root };
}

function show(view: PanelView): { page: Page; root: Element } {
  const loaded = load();
  loaded.page.message({ type: 'view', view: structuredClone(view) });
  return loaded;
}

critical('hostile process names, command lines and container names render as inert TEXT — no element is made from them', () => {
  const body = headBody('status');
  const top = (body.vm as { processes: { top: Record<string, unknown>[] } }).processes.top;
  const hostile = '</script><img src=x onerror=alert(1)>';
  top[0] = { ...top[0], name: hostile, commandLine: `<script>alert(2)</script>${'Y'.repeat(10_000)}` };
  top[1] = { ...top[1], name: 'nul\u0000bell\u0007esc\u001b[2Jrtl\u202Eexe' };
  const stats = (body.slow as { containerStats: { containers: Record<string, unknown>[] } }).containerStats.containers;
  stats[0] = { ...stats[0], name: '"><svg onload=alert(3)>' };
  const view = buildPanelView(snapshot({ ...goldenOutcomes(), status: answered('status', body) }));
  const { root } = show(view);
  const cells = root.one('tr[data-items-for="holders.processes"]').all('td[data-cell]').map((td) => td.textContent);
  assert.ok(cells.includes(hostile), 'the markup arrived as the exact text');
  assert.ok(cells.includes(`<script>alert(2)</script>${'Y'.repeat(MAX_TEXT - 25)}…`), 'the long command line is clipped');
  assert.ok(cells.includes('nul\uFFFDbell\uFFFDesc\uFFFD[2Jrtl\uFFFDexe'), 'control and bidi characters are visible, not obeyed');
  assert.ok(root.one('tr[data-items-for="holders.containers"]').all('td[data-cell]').some((td) => td.textContent === '"><svg onload=alert(3)>'));
  const tags = new Set([root, ...root.descendants()].map((e) => e.tagName));
  for (const tag of tags) {
    assert.ok(['MAIN', 'HEADER', 'H1', 'H2', 'P', 'DIV', 'BUTTON', 'SECTION', 'TABLE', 'THEAD', 'TBODY', 'TR', 'TH', 'TD', 'UL', 'LI', 'SPAN'].includes(tag), `the page made a ${tag}`);
  }
});

const IDLE_CLEANUP: CleanupState = { entries: [], results: [], flowBusy: false };

for (const set of goldenSets()) {
  critical(`E6.S3 over the ${set} goldens: a Clean and a Select per cleanup row, inside the Cleanup section; a row's Clean posts ONLY its row id`, () => {
    const outcomes = goldenOutcomes(set);
    const snap = snapshot(outcomes);
    const view = buildPanelView(snap, deriveCleanup(snap, IDLE_CLEANUP).controls);
    const { page, root } = show(view);
    const box = root.one('section[data-section="cleanup"]').one('div[data-cleanup]');
    assert.deepEqual(box.all('div[data-clean-row]').map((d) => d.dataset.cleanRow), view.cleanup.rows.map((r) => r.rowId));
    for (const row of view.cleanup.rows) {
      const button = box.one(`button[data-clean="${row.rowId}"]`);
      assert.equal(button.textContent, row.label);
      assert.equal(button.disabled, !row.enabled, row.rowId);
      assert.equal(button.attributes.type, 'button');
    }
    const enabled = view.cleanup.rows.find((r) => r.enabled);
    assert.ok(enabled !== undefined, 'the golden has a row to clean');
    page.click(box.one(`button[data-clean="${enabled.rowId}"]`));
    assert.deepEqual(page.posted.at(-1), { type: 'clean', rowIds: [enabled.rowId] });
  });
}
