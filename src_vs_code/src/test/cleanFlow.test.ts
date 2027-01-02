import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { DEFAULT_NUMBERS } from '../settings/numbers';

import { CleanFlow, type CleanUi } from '../cleanup/cleanFlow';
import { CleanupJournal } from '../cleanup/journal';
import type { Modal } from '../cleanup/modalText';
import type { NoticeLevel } from '../cleanup/resultText';
import { CleanupController, type CleanupClient } from '../root/cleanupController';
import { runIdOf, type RunId } from '../root/rootIds';
import { MapStore } from './support/memento';
import { answered, headBody } from './support/outcomes';
import { GOLDEN_ROOT } from './support/paths';
import { exited, recordingRunner, type Scripted } from './support/recordingRunner';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import { critical } from './support/suites';

/**
 * The cleanup buttons' host transaction: the REAL controller over a recording runner that starts nothing, a journal
 * over a `globalState`-shaped store, recorded modals and the test's own clock.
 */

const ROOT = '-d Ubuntu -u root --cd / --exec /opt/wsl-care/bin/wsl-care';
const RUN = '20000101T000000Z-1';
const ROOT_CHECK = `${ROOT} --version`;
const PREVIEW_A4 = `${ROOT} act A4 --preview --json`;
const CONFIRM_A4 = `${ROOT} act A4 --confirm --manual --detach --only - --json`;

function runId(text: string): RunId {
  const id = runIdOf(text);
  assert.ok(id !== undefined);
  return id;
}

function previewText(edit: (actions: Record<string, unknown>[]) => void = () => undefined): string {
  const body = JSON.parse(fs.readFileSync(path.join(GOLDEN_ROOT, 'head', 'act-a4-preview.json'), 'utf8')) as Record<string, unknown>;
  edit(body.actions as Record<string, unknown>[]);
  return JSON.stringify(body);
}

function action(id: string): Record<string, unknown> {
  return { id, summary: '', status: 'previewed', reason: '', preview: { what: `${id} things`, available: true, count: 2, bytes: 2e9, items: [] } };
}

function handOff(): string {
  return JSON.stringify({ schemaVersion: 1, result: 'accepted', kind: 'act', runId: RUN, unit: `wsl-care-act@${RUN}.service`, productVersion: '0.1.0' });
}

class World {
  readonly runner: ReturnType<typeof recordingRunner>;
  readonly store = new MapStore();
  readonly journal: CleanupJournal;
  readonly modals: Modal[] = [];
  readonly notices: { level: NoticeLevel; sentence: string }[] = [];
  readonly started: string[] = [];
  readonly clock = { now: 1_000_000 };
  readonly flow: CleanFlow;
  answers: boolean[] = [];
  onModal: () => void = () => undefined;
  kicks = 0;

  constructor(script: Readonly<Record<string, Scripted>>) {
    this.runner = recordingRunner({ [ROOT_CHECK]: exited(0, '0.1.0\n'), ...script });
    const client: CleanupClient = { rootTarget: () => Promise.resolve({ wsl: 'C:\\Windows\\System32\\wsl.exe', distro: 'Ubuntu' }), run: () => Promise.resolve(answered('status', headBody('status'))) };
    const controller = new CleanupController({ client, runner: this.runner.runner, now: () => this.clock.now, sleep: (ms) => { this.clock.now += ms; return Promise.resolve(); } });
    this.journal = new CleanupJournal(this.store, () => Date.parse('2026-10-05T10:00:00.000Z'));
    const ui: CleanUi = {
      confirm: (modal) => { this.modals.push(modal); this.onModal(); return Promise.resolve(this.answers.length === 0 ? true : (this.answers.shift() ?? true)); },
      choose: () => Promise.resolve(undefined),
      notify: (level, sentence) => { this.notices.push({ level, sentence }); return Promise.resolve(undefined); },
    };
    this.flow = new CleanFlow({
      controller, journal: this.journal, ui,
      follower: { started: (id) => { this.started.push(id); }, kick: () => { this.kicks += 1; } },
      now: () => this.clock.now, wallNow: () => Date.parse('2026-10-05T10:00:00.000Z'), distro: () => 'Ubuntu', changed: () => undefined, numbers: () => DEFAULT_NUMBERS,
    });
  }
}

critical('Clean A4: preview, ONE modal, the confirm — persisted UNRESOLVED before the call goes out, then the run; followed; told', async () => {
  let seenBeforeCall: unknown;
  const w = new World({ [PREVIEW_A4]: exited(0, previewText()), [CONFIRM_A4]: () => { seenBeforeCall = new CleanupJournal(w.store).entries().map((e) => e.kind); return exited(0, handOff()); } });
  const outcome = await w.flow.clean(['A4'], false, DEFAULT_TARGET);
  assert.equal(outcome.kind, 'handedOff');
  assert.deepEqual(w.runner.argvs(), [ROOT_CHECK, PREVIEW_A4, CONFIRM_A4]);
  assert.deepEqual(seenBeforeCall, ['unresolved'], 'common.durable-status rule 1: written before the work starts');
  const entries = w.journal.entries();
  assert.equal(entries.length, 1);
  assert.ok(entries[0]?.kind === 'run' && entries[0].runId === runId(RUN), JSON.stringify(entries));
  assert.deepEqual(w.started, [entries[0]?.id]);
  assert.ok(w.kicks > 0, 'the follower was kicked');
  assert.equal(w.modals.length, 1, 'A4 needs no second confirmation');
  assert.equal(w.notices.at(-1)?.level, 'info');
  assert.match(w.notices.at(-1)?.sentence ?? '', /run 20000101T000000Z-1/);
  assert.equal(w.flow.busy(), false);
});

critical('declined: nothing confirmed, nothing written, the in-flight flag back to idle', async () => {
  const w = new World({ [PREVIEW_A4]: exited(0, previewText()) });
  w.answers = [false];
  assert.equal((await w.flow.clean(['A4'], false, DEFAULT_TARGET)).kind, 'declined');
  assert.deepEqual(w.runner.argvs(), [ROOT_CHECK, PREVIEW_A4]);
  assert.deepEqual(w.journal.entries(), []);
  assert.equal(w.store.writes, 0);
});

critical('Clean selected = ONE act call holding every selected id; the second confirmation (A5, A6Unused) is asked, and declining it confirms nothing', async () => {
  const preview = `${ROOT} act A4,A5,A6Unused --preview --json`;
  const confirm = `${ROOT} act A4,A5,A6Unused --confirm --manual --detach --only - --json`;
  const script = { [preview]: exited(0, previewText((a) => a.push(action('A5'), action('A6Unused')))), [confirm]: exited(0, handOff()) };
  const declined = new World(script);
  declined.answers = [true, false];
  assert.equal((await declined.flow.clean(['A6Unused', 'A5', 'A4'], true, DEFAULT_TARGET)).kind, 'declined');
  assert.equal(declined.modals.length, 2);
  assert.match(declined.modals[1]?.detail ?? '', /containers\.stoppedOlderThanDays/);
  assert.equal(declined.runner.argvs().filter((a) => a.includes('--confirm')).length, 0);
  const w = new World(script);
  assert.equal((await w.flow.clean(['A6Unused', 'A5', 'A4'], true, DEFAULT_TARGET)).kind, 'handedOff');
  assert.deepEqual(w.runner.argvs().filter((a) => a.includes(' act ')), [preview, confirm], 'ONE preview, ONE confirm');
  assert.match(w.modals[0]?.message ?? '', /the 3 selected rows/);
});

critical('§15k #12: the preview\'s age is re-checked AFTER the last modal — expired, it is taken again and the NEW count shown before any confirm', async () => {
  let previews = 0;
  const w = new World({
    [PREVIEW_A4]: () => { previews += 1; return exited(0, previewText((a) => { if (previews > 1) { const a4 = a[0] as { preview: { count: number }; shown: string[] }; a4.preview.count = 380; a4.shown = a4.shown.slice(0, 380); } })); },
    [CONFIRM_A4]: exited(0, handOff()),
  });
  w.onModal = () => { if (w.modals.length === 1) { w.clock.now += DEFAULT_NUMBERS.previewExpiryMinutes * 60_000 + 1; } };
  assert.equal((await w.flow.clean(['A4'], false, DEFAULT_TARGET)).kind, 'handedOff');
  assert.equal(previews, 2);
  assert.equal(w.modals.length, 2, 'the modal shown again over the new preview');
  assert.match(w.modals[1]?.detail ?? '', /380 objects/);
  assert.ok(w.notices.some((n) => /older than 5 minutes/.test(n.sentence)));
  assert.deepEqual(w.runner.argvs().slice(-1), [CONFIRM_A4]);
});

critical('Stop: a modal first, then act --stop as one call; a run already followed is not followed twice; declining starts nothing', async () => {
  const stop = `${ROOT} act --stop ${RUN} --json`;
  const stopping = JSON.stringify({ schemaVersion: 1, result: 'stopping', kind: 'act', runId: RUN, unit: `wsl-care-act@${RUN}.service`, productVersion: '0.1.0' });
  const declined = new World({ [stop]: exited(0, stopping) });
  declined.answers = [false];
  assert.equal((await declined.flow.stop({ runId: runId(RUN), actions: ['A4'] }, DEFAULT_TARGET)).kind, 'declined');
  assert.deepEqual(declined.runner.argvs(), []);
  const w = new World({ [stop]: exited(0, stopping) });
  await w.journal.add({ kind: 'run', op: 'clean', distro: 'Ubuntu', actions: ['A4'], since: '2026-10-05T09:00:00.000Z', runId: runId(RUN) });
  assert.equal((await w.flow.stop({ runId: runId(RUN), actions: ['A4'] }, DEFAULT_TARGET)).kind, 'handedOff');
  assert.match(w.modals[0]?.message ?? '', /Stop run 20000101T000000Z-1/);
  assert.deepEqual(w.runner.argvs(), [ROOT_CHECK, stop]);
  assert.equal(w.journal.entries().length, 1, 'still the one entry');
  assert.match(w.notices.at(-1)?.sentence ?? '', /^Stopping run/);
});

critical('E6.S3 review A3: a preview that does not describe every asked id is NOT confirmed — told, nothing written', async () => {
  const preview = `${ROOT} act A4,A5 --preview --json`;
  const w = new World({ [preview]: exited(0, previewText()) });
  const outcome = await w.flow.clean(['A5', 'A4'], true, DEFAULT_TARGET);
  assert.equal(outcome.kind, 'incomplete');
  assert.equal(w.modals.length, 0, 'no modal over a preview that does not describe A5');
  assert.equal(w.runner.argvs().filter((a) => a.includes('--confirm')).length, 0);
  assert.equal(w.store.writes, 0);
  assert.match(w.notices.at(-1)?.sentence ?? '', /did not describe A5/);
});
