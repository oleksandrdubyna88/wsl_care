import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { staysLine } from '../cleanup/buildPreview';
import { CleanupHost } from '../cleanup/cleanupHost';
import { newCleanRecorder, recordingCleanUi } from '../cleanup/cleanRecorder';
import type { JsonObject, ReadOutcome } from '../client/outcome';
import { parsePreview } from '../root/rootAnswers';
import { runIdOf } from '../root/rootIds';
import type { HandOffOutcome, HeldPreview, PreviewOutcome } from '../root/rootOutcome';
import { OutcomeStore } from '../state/outcomeStore';
import type { DistroTarget } from '../wsl/distroTarget';
import { ManualTimers, MapStore } from './support/memento';
import { answered, headBody } from './support/outcomes';
import { goldenFile, REPOSITORY_ROOT } from './support/paths';
import { critical } from './support/suites';

/** *Look and clean now…* of the Settings page over the real cleanup host: what it asks, when it asks nothing, and where the run goes. The daemon is invented. */

const RUN = runIdOf('20261005T100000Z-77') ?? assert.fail();
const AT = Date.parse('2026-10-05T10:00:00.000Z');
const SIZES = 'the sizes of the files, read now by the account itself';
const KEPT = 'kept: 14 (3.2 GB) holds a file that nothing proves a build writes again, 9 (0.5 GB) younger than the age limit, 2 (0.1 GB) holds a publish folder, which a build does not write again';

function what(days: number): string {
  return `bin and obj folders of .NET projects under ~/git, unchanged for ${days} days, where every file is one a build writes again; the run judges afresh and may also take folders that became old or free since this list`;
}

const FOUND: JsonObject = {
  what: what(30), available: true, count: 120, bytes: 95e9, basis: `${SIZES}; ${KEPT}`,
  items: Array.from({ length: 20 }, (_, i) => ({ kind: 'build output', name: `~/git/shop/Part${i + 1}`, bytes: 6e9 - i, note: 'last written 2026-09-02' })),
};

class World {
  readonly recorder = newCleanRecorder();
  readonly outcomes = new OutcomeStore();
  readonly durable = new MapStore();
  readonly timers = new ManualTimers();
  readonly previews: DistroTarget[] = [];
  readonly confirms: HeldPreview[] = [];
  age: number | undefined = 30;
  preview: JsonObject = FOUND;
  reason = '';
  outcome: PreviewOutcome | undefined;
  handOff: HandOffOutcome = { kind: 'accepted', runId: RUN, unit: 'x.service', productVersion: '0.19.0' };
  /** While set, the look goes on. */
  look: Promise<void> = Promise.resolve();
  read: (request: { readonly read: string }) => JsonObject = () => ({});
  now = 0;
  wall = AT;
  readonly host: CleanupHost;

  constructor(actions: readonly string[] = ['A4', 'A24']) {
    this.recorder.answer = true;
    this.status({ actions });
    this.host = new CleanupHost({
      durable: this.durable, outcomes: this.outcomes, timers: this.timers, ui: recordingCleanUi(this.recorder),
      controller: {
        preview: async (ids, target) => { assert.deepEqual(ids, ['A24']); this.previews.push(target); await this.look; return this.answer(target); },
        confirm: (held) => { this.confirms.push(held); return Promise.resolve(this.handOff); },
        previewRestore: assert.fail, stop: assert.fail, runFullCheck: () => assert.fail(),
      },
      read: (request) => Promise.resolve(this.answerTo(request)), askStatus: () => Promise.resolve(this.outcomes.snapshot().status ?? assert.fail()), refreshPanel: () => Promise.resolve(),
      focused: () => true, now: () => this.now, wallNow: () => this.wall, log: assert.fail,
    });
  }

  status(change: JsonObject, distro = 'Ubuntu'): void {
    this.outcomes.set('status', answered('status', { ...headBody('status'), ...change }, distro));
  }

  private answer(target: DistroTarget): PreviewOutcome {
    const body = { ...goldenFile('act-a4-preview.json'), actions: [{ id: 'A24', summary: '', status: 'previewed', reason: this.reason, preview: this.preview }] };
    const preview = parsePreview(JSON.stringify(body), { distro: 'Ubuntu', target, ids: ['A24'], takenAtMs: this.now });

    return this.outcome ?? ('kind' in preview ? preview : { kind: 'previewed', preview });
  }

  private answerTo(request: { readonly read: string }): ReadOutcome {
    const body = request.read === 'configGet' ? { values: [{ key: 'dryRun', value: true }, { key: 'buildOutput.olderThanDays', value: this.age }] } : this.read(request);

    return { kind: 'read', read: request.read, distro: 'Ubuntu', body } as ReadOutcome;
  }

  press(days = 30): Promise<void> {
    return this.host.cleanBuildFolders(days, 'Ubuntu');
  }

  block(): { readonly lines: string; readonly button: string } {
    const view = this.host.buildFolders() ?? assert.fail('no block');

    return { lines: view.lines.join('\n'), button: view.button === undefined ? '' : `${view.button.label}${view.button.enabled ? '' : ' (off)'}` };
  }
}

const settle = async (): Promise<void> => { for (let i = 0; i < 20; i += 1) { await new Promise((resolve) => { setImmediate(resolve); }); } };

critical('a look of two minutes that is pressed twice asks once and starts one run, in the distribution it began in', async () => {
  const w = new World();
  assert.equal(w.block().button, 'Look and clean now…');
  let found: () => void = assert.fail;
  w.look = new Promise((resolve) => { found = resolve; });
  const first = w.press();
  await settle();
  w.now += 120_000;
  await w.press();
  assert.match(w.block().lines, /Looking through your projects/);
  assert.equal(w.block().button, 'Look and clean now… (off)');
  assert.equal(w.host.controls().reason, 'old build folders are being looked for', 'no other cleanup starts beside it');
  w.status({ actions: ['A24'] }, 'Debian');
  assert.deepEqual([/Looking/.test(w.block().lines), w.block().button], [false, 'Look and clean now… (off)'], 'the other distribution shows its own folders');
  found();
  await first;
  assert.deepEqual([w.previews, w.confirms.map(({ target }) => target), w.recorder.modals.length], [[{ kind: 'picked', distro: 'Ubuntu' }], [{ kind: 'picked', distro: 'Ubuntu' }], 1]);
  assert.deepEqual(w.host.journal.entries().map(({ kind, distro, targetKind, actions }) => ({ kind, distro, targetKind, actions })), [{ kind: 'run', distro: 'Ubuntu', targetKind: 'picked', actions: ['A24'] }]);
});

critical('the question names the machine, the sum, the largest projects, why others stay, and what the person may not expect', async () => {
  const w = new World();
  w.recorder.answer = false;
  await w.press();
  const { message, detail, confirm } = w.recorder.modals[0] ?? assert.fail();
  assert.deepEqual([message, confirm], ['Clean old build folders on this WSL (Ubuntu)?', 'Clean']);
  assert.match(detail, /^120 projects, 95\.0 GB, unchanged for 30 days\. A build writes every file again\.\n/);
  assert.match(detail, /~\/git\/shop\/Part1 — 6\.0 GB, last written 2026-09-02[^]*… and 110 more/);
  assert.match(detail, /Projects that stay: 14 with a file that a build may not write again, 9 younger, 2 with a publish folder\./);
  assert.match(detail, /Cleaning looks again[^]*This removes files also while the timer only counts\./);
  assert.deepEqual([w.confirms, w.block().button], [[], 'Look and clean now…'], 'a no starts nothing');
});

critical('nothing to clean, a part that was looked at, and a look that failed ask nothing and say why', async () => {
  const cases: readonly [(w: World) => void, RegExp][] = [
    [(w) => { w.preview = { ...FOUND, count: 0, bytes: 0, items: [] }; w.reason = 'nothing to remove: no build output is both old and proven'; }, /^Nothing to clean\. No build folder is older than 30 days and safe to remove\.\nProjects that stay: 14 /],
    [(w) => { w.preview = { ...FOUND, count: 0, bytes: 0, items: [] }; w.reason = 'nothing is removed, because the processes could not be looked through'; }, /^Nothing can go now: .*processes could not be looked through/],
    [(w) => { w.preview = { ...FOUND, count: 40, bytes: 31e9, basis: `${SIZES}; only a part was looked at before the limit buildOutput.scanMaxSeconds was reached, so there may be more; ${KEPT}` }; }, /the time limit was reached\. 40 projects, 31\.0 GB could go so far\. Nothing was removed\./],
    [(w) => { w.preview = { ...FOUND, basis: `${SIZES}; only a part was looked at before the limit buildOutput.scanMaxEntries was reached, so there may be more` }; }, /^Not everything was looked at: there are too many files/],
    [(w) => { w.preview = { ...FOUND, basis: 'only a part was looked at for a reason of tomorrow' }; }, /^Not everything was looked at: a limit was reached\. [^\n]*$/],
    [(w) => { w.preview = { ...FOUND, available: false }; w.reason = 'two accounts log in here and none is named'; }, /^Looking did not work: two accounts log in here/],
    [(w) => { w.outcome = { kind: 'timedOut', timeoutMs: 31 * 60_000 }; }, /^The daemon did not answer within 1860 s/],
  ];
  for (const [change, said] of cases) {
    const w = new World();
    change(w);
    await w.press();
    assert.deepEqual([w.recorder.modals, w.confirms, w.recorder.notices.length], [[], [], 1], String(said));
    assert.match(w.recorder.notices[0]?.sentence ?? '', /^Old build folders: /, 'the page may be closed by then');
    assert.match(w.block().lines, said);
    assert.equal(w.block().button, 'Look again');
    w.host.forgetBuildFolders();
    assert.equal(w.block().button, 'Look and clean now…');
  }
});

critical('the cleaning never uses another age than the page showed: not before the look, not in the look, not after the yes', async () => {
  const before = new World();
  before.age = 7;
  await before.press();
  assert.deepEqual([before.previews, before.block().lines], [[], 'The age is 7 days now, and the page showed 30. Nothing was removed. Press Read again, and look at the age before you clean.']);
  assert.equal(before.block().button, '', 'another look with the same page would end in the same way');
  const during = new World();
  during.preview = { ...FOUND, what: what(7) };
  await during.press();
  assert.deepEqual([during.recorder.modals, /^The age is 7 days/.test(during.block().lines)], [[], true]);
  for (const age of [7, undefined]) {
    const after = new World();
    after.recorder.answer = undefined as never;
    Object.defineProperty(after.recorder, 'answer', { get: () => { after.age = age; return true; } });
    await after.press();
    assert.deepEqual([after.recorder.modals.length, after.confirms, after.host.journal.entries()], [1, [], []]);
    assert.match(after.block().lines, /Nothing was removed|nothing was removed/);
  }
});

critical('a list that lay too long is not cleaned, and a hand-off that the daemon refused is said on the page', async () => {
  const late = new World();
  Object.defineProperty(late.recorder, 'answer', { get: () => { late.now += 6 * 60_000; return true; } });
  await late.press();
  assert.deepEqual([late.confirms, late.previews.length, late.block().button], [[], 1, 'Look again']);
  const busy = new World();
  busy.handOff = { kind: 'busy', messages: [], running: undefined };
  await busy.press();
  assert.deepEqual([busy.host.journal.entries(), busy.block().button], [[], 'Look again']);
});

critical('while it cleans the page says since when, and afterwards what it freed, also after a reload', async () => {
  const w = new World();
  await w.press();
  w.status({ actions: ['A24'], running: { state: 'live', reason: '', runId: RUN, actions: ['A24'], current: 'A24', trigger: 'manual' } });
  assert.match(w.block().lines, /^Cleaning on this WSL since \d\d:\d\d\. It can take half an hour or longer\. You can close this window\.$/);
  assert.equal(w.block().button, '');
  assert.equal(w.host.buildFolders()?.holdsAge, true);
  w.status({ actions: ['A24'], running: { state: 'none' } });
  w.read = () => ({ schemaVersion: 1, runId: RUN, state: 'done', run: { runId: RUN, kind: 'act', trigger: 'manual', startedAt: '2026-10-05T10:00:01Z', outcome: 'completed', freedBytes: 95e9, actions: [{ id: 'A24', status: 'ran', count: 120, freedBytes: 95e9 }] } });
  await w.host.follower.tick();
  await settle();
  assert.match(w.recorder.notices.at(-1)?.sentence ?? '', /old build folders\) is done: freed 95\.0 GB from 120 projects\./);
  assert.match(w.block().lines, /Last time: 95\.0 GB freed from 120 projects, today \d\d:\d\d\./);
  const kept = new World();
  await kept.durable.update('wslCare.cleanup.buildFolders.v1', w.durable.get('wslCare.cleanup.buildFolders.v1'));
  assert.match(kept.block().lines, /Last time: 95\.0 GB/);
});

critical('a daemon that can not clean build folders shows nothing, and a run of another cleanup holds the button', async () => {
  const older = new World(['A4']);
  assert.equal(older.host.buildFolders(), undefined);
  await older.press();
  const busy = new World();
  busy.status({ actions: ['A24'], running: { state: 'live', reason: '', runId: RUN, actions: ['A4'], current: 'A4', trigger: 'timer' } });
  await busy.press();
  assert.deepEqual([older.previews, busy.previews, busy.block().button], [[], [], 'Look and clean now… (off)']);
  assert.match(busy.block().lines, /Not possible now: a run is in flight\./);
});

critical('the sentences of the daemon that decide about a question are still the ones that are read here', () => {
  const core = path.join(REPOSITORY_ROOT, 'src_daemon', 'src', 'WslCare.Core');
  const action = fs.readFileSync(path.join(core, 'Actions', 'BuildOutput', 'OldBuildOutput.cs'), 'utf8');
  for (const part of ['unchanged for {', '} days, where every file', 'only a part was looked at before the limit {report.StoppedBy} was reached', '"kept: " + Kept(report.Kept)', '{k.Projects} ({k.Bytes / (double)Gb:0.0} GB) {k.Reason}', 'nothing is removed, because ', 'string.Join("; "']) {
    assert.ok(action.includes(part), part);
  }
  const reasons = [...fs.readFileSync(path.join(core, 'BuildOutput', 'BuildOutputSettings.cs'), 'utf8').matchAll(/public const string \w+ = "([^"]+)";/g)].map(([, reason]) => reason);
  assert.ok(reasons.length > 10);
  assert.deepEqual(reasons.filter((reason = '') => staysLine(`kept: 2 (0.1 GB) ${reason}`) === `Projects that stay: 2 ${reason}.`), [], 'each has words of its own');
  assert.equal(staysLine('kept: 2 (0.1 GB) a reason of tomorrow'), 'Projects that stay: 2 a reason of tomorrow.');
});

