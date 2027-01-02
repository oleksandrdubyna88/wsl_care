import assert from 'node:assert/strict';

import { CleanupHost } from '../cleanup/cleanupHost';
import { newCleanRecorder, recordingCleanUi } from '../cleanup/cleanRecorder';
import { CleanupJournal } from '../cleanup/journal';
import { answerOf, tickedAfter, tickedFirst, type PickList, type PickRow } from '../cleanup/pickList';
import { WSLC_IDS, WSLC_SETTINGS, type WslcId } from '../cleanup/wslcParts';
import type { WslcBlock, WslcButtonId } from '../cleanup/wslcView';
import type { JsonObject, ReadOutcome } from '../client/outcome';
import { parsePreview } from '../root/rootAnswers';
import { runIdOf } from '../root/rootIds';
import type { HandOffOutcome, PreviewOutcome } from '../root/rootOutcome';
import { OutcomeStore } from '../state/outcomeStore';
import type { DistroTarget } from '../wsl/distroTarget';
import { ManualTimers, MapStore } from './support/memento';
import { answered, headBody } from './support/outcomes';
import { goldenFile } from './support/paths';
import { critical } from './support/suites';

/** The buttons of the three cleanups of WSL containers and of all three, over the real cleanup host. The daemon is invented; its two lists are its golden files. */

const AT = Date.parse('2026-10-05T10:00:00.000Z');
const SETTINGS: Readonly<Record<string, unknown>> = {
  'wslContainers.unusedDays': 30, 'wslContainers.removeLocalImages': false, 'wslContainers.unreadDays': 30, 'wslContainers.volumes': ['models', 'cache'],
  'wslContainers.keepFiles': ['my-models'], 'wslContainers.minFileMb': 100, 'wslContainers.writableVolumes': [], 'wslContainers.maxFiles': 1000,
};
const CONTAINERS: JsonObject = {
  id: 'A25', summary: '', status: 'previewed', reason: '',
  preview: { what: 'stopped containers', available: true, count: 2, bytes: null, basis: 'the times that Docker keeps for each container; kept: 1 runs', items: [{ kind: 'container', name: 'old-shop', bytes: 0, note: 'last used 2026-08-01' }, { kind: 'container', name: 'old-test', bytes: 0, note: 'last used 2026-07-01' }] },
};

type Actions = Record<WslcId, JsonObject>;

function goldens(): Actions {
  return { A25: structuredClone(CONTAINERS), A26: goldenFile('act-a26-preview-action.json'), A27: goldenFile('act-a27-preview-action.json') };
}

/** The same preview without anything to remove. */
function empty(action: JsonObject): JsonObject {
  const { shown: _shown, images: _images, volumeFiles: _files, ...rest } = action;

  return { ...rest, preview: { ...(action.preview as JsonObject), count: 0, bytes: 0, items: [] } };
}

function runOf(n: number) {
  return runIdOf(`20261005T10000${n}Z-7${n}`) ?? assert.fail();
}

/** What `runs show` says of a run that did everything, or as `change` says. */
function ended(id: string, count: number, change: JsonObject = {}): JsonObject {
  return { schemaVersion: 1, state: 'done', run: { kind: 'act', trigger: 'manual', startedAt: '2026-10-05T10:00:01Z', outcome: 'completed', freedBytes: 0, actions: [{ id, status: 'ran', count, freedBytes: count * 1e9 }] }, detail: { actions: [] }, ...change };
}

class World {
  readonly recorder = newCleanRecorder();
  readonly outcomes = new OutcomeStore();
  readonly timers = new ManualTimers();
  readonly actions = goldens();
  readonly settings: Record<string, unknown> = { ...SETTINGS };
  readonly looked: string[] = [];
  readonly confirms: { readonly id: string; readonly ticked: readonly string[]; readonly target: DistroTarget }[] = [];
  /** How the daemon answers a hand-off; taken as a run unless a test says otherwise. */
  handOffs: Partial<Record<WslcId, HandOffOutcome>> = {};
  shows: Partial<Record<WslcId, JsonObject>> = {};
  onConfirm: () => void = () => undefined;
  now = 0;
  readonly host: CleanupHost;

  constructor(readonly durable = new MapStore(), actions: readonly string[] = ['A4', ...WSLC_IDS]) {
    this.recorder.answer = true;
    this.status({ actions, running: { state: 'none' } });
    this.host = new CleanupHost({
      durable, outcomes: this.outcomes, timers: this.timers, ui: recordingCleanUi(this.recorder),
      controller: {
        preview: (ids, target) => { this.looked.push(ids.join()); return Promise.resolve(this.previewOf(ids.join() as WslcId, target)); },
        confirm: (held, ticked = []) => { const id = held.ids.join() as WslcId; this.confirms.push({ id, ticked, target: held.target }); this.onConfirm(); return Promise.resolve(this.handOffs[id] ?? { kind: 'accepted', runId: runOf(this.confirms.length), unit: 'x.service', productVersion: '0.30.0' }); },
        previewRestore: assert.fail, stop: assert.fail, runFullCheck: () => assert.fail(),
      },
      read: (request) => Promise.resolve(this.answerTo(request)), askStatus: () => Promise.resolve(this.outcomes.snapshot().status ?? assert.fail()), refreshPanel: () => Promise.resolve(),
      focused: () => true, now: () => this.now, wallNow: () => AT, log: assert.fail,
    });
  }

  status(change: JsonObject): void {
    this.outcomes.set('status', answered('status', { ...headBody('status'), ...change }, 'Ubuntu'));
  }

  private previewOf(id: WslcId, target: DistroTarget): PreviewOutcome {
    const preview = parsePreview(JSON.stringify({ ...goldenFile('act-a4-preview.json'), actions: [this.actions[id]] }), { distro: 'Ubuntu', target, ids: [id], takenAtMs: this.now });

    return 'kind' in preview ? preview : { kind: 'previewed', preview };
  }

  private answerTo(request: { readonly read: string; readonly runId?: string }): ReadOutcome {
    const id = (this.confirms.find((_, i) => runOf(i + 1) === request.runId)?.id ?? 'A25') as WslcId;
    const body = request.read === 'configGet' ? { values: Object.entries(this.settings).map(([key, value]) => ({ key, value })) } : { runId: request.runId, ...(this.shows[id] ?? ended(id, 1)) };

    return { kind: 'read', read: request.read, distro: 'Ubuntu', body } as ReadOutcome;
  }

  press(id: WslcButtonId, distro = 'Ubuntu'): Promise<void> {
    const keys = id === 'all' ? Object.keys(SETTINGS) : WSLC_SETTINGS[id];

    return this.host.cleanWslContainers(id, Object.fromEntries(keys.map((key) => [key, SETTINGS[key]])), distro);
  }

  block(id: WslcButtonId): WslcBlock {
    return this.host.wslContainers()?.blocks.find((block) => block.id === id) ?? assert.fail('no block');
  }

  lines(id: WslcButtonId): string {
    return this.block(id).lines.join('\n');
  }

  /** One look of the follower, and what comes of it. */
  async tick(): Promise<void> {
    await this.host.follower.tick();
    await settle();
  }

  ids(): readonly string[] {
    return this.confirms.map(({ id }) => id);
  }
}

const settle = async (): Promise<void> => { for (let i = 0; i < 40; i += 1) { await new Promise((resolve) => { setImmediate(resolve); }); } };

/** What is ticked in a list, by what its lines say. */
function ticks({ rows }: PickList): Readonly<Record<string, boolean>> {
  return Object.fromEntries(rows.flatMap((row) => (row.kind === 'line' ? [[row.label, row.ticked]] : [])));
}

function everyLine(list: PickList): readonly string[] {
  return list.rows.flatMap((row) => (row.kind === 'line' ? [row.id] : []));
}

function shownOf(action: JsonObject): readonly string[] {
  return action.shown as readonly string[];
}

critical('the files: nothing is ticked at first, each volume says its warning, and only what was ticked is confirmed', async () => {
  const w = new World();
  const second = shownOf(w.actions.A27)[1] ?? assert.fail();
  w.recorder.choose = () => [second];
  await w.press('A27');
  const list = w.recorder.lists[0] ?? assert.fail();
  assert.deepEqual(Object.values(ticks(list)), [false, false, false]);
  assert.deepEqual(list.rows.flatMap((row) => (row.kind === 'all' ? [[row.label, row.covers.length, /cannot tell|read-only/.test(row.detail ?? '')]] : [])), [['All files in 2 volumes', 3, false], ['All files of models', 2, true], ['All files of cache', 1, true]]);
  const { message, detail, confirm } = w.recorder.modals[0] ?? assert.fail();
  assert.deepEqual([message, confirm], ['WSL containers: remove 1 file from 1 volume?', 'Remove']);
  assert.match(detail, /models: hub\/other-model\/weights\.bin — 3\.0 GB[^]*cannot tell whether a container read the files of volume models[^]*can not be brought back[^]*Only what you ticked is removed[^]*also while the timer only counts/);
  assert.ok(!detail.includes('volume cache'), 'nothing of that volume goes');
  assert.deepEqual(w.confirms, [{ id: 'A27', ticked: [second], target: { kind: 'picked', distro: 'Ubuntu' } }]);
  assert.match(w.lines('A27'), /^Removing files in volumes since \d\d:\d\d\. You can close this window\.$/);
  w.shows.A27 = ended('A27', 0, { detail: { actions: [{ id: 'A27', status: 'ran', preview: { facts: { shownNotCandidates: 0 } }, run: { removed: [], notRemoved: [{ kind: 'file', name: 'models: hub/other-model/weights.bin', bytes: 3e9, note: 'a container uses the volume' }], failure: '' } }] } });
  await w.tick();
  assert.match(w.lines('A27'), /^0 files removed; 1 stays: models: hub\/other-model\/weights\.bin \(a container uses the volume\)\.$/);
  assert.deepEqual([w.block('A27').level, w.block('A27').button?.label], ['warn', 'Look again']);
});

critical('the images: the warning is about the ticked ones, and the containers have one question without a list', async () => {
  const w = new World();
  const [unwatched = '', ...watched] = shownOf(w.actions.A26);
  w.recorder.choose = () => watched;
  await w.press('A26');
  w.recorder.choose = () => [unwatched];
  await w.tick();
  await w.press('A26');
  await w.tick();
  await w.press('A25');
  assert.deepEqual(w.recorder.modals.map(({ message }) => message), ['WSL containers: remove 2 images?', 'WSL containers: remove 1 image?', 'WSL containers: remove 2 stopped containers?']);
  assert.deepEqual(w.recorder.modals.map(({ detail }) => /It is not known whether/.test(detail)), [false, true, false]);
  assert.match(w.recorder.modals[2]?.detail ?? '', /old-shop — last used 2026-08-01[^]*Files that exist only inside a container are lost\. Volumes stay\.[^]*may also remove other containers/);
  assert.deepEqual([w.recorder.lists.length, w.confirms.map(({ ticked }) => ticked)], [2, [watched, [unwatched], []]]);
});

critical('no tick, a closed list, a no, an old list and another setting remove nothing', async () => {
  const cases: readonly [(w: World) => void, RegExp][] = [
    [(w) => { w.recorder.choose = () => []; }, /^Nothing was ticked, so nothing was removed\.$/],
    [(w) => { w.recorder.choose = () => undefined; }, /^The button shows a list/],
    [(w) => { w.recorder.choose = everyLine; w.recorder.answer = false; }, /^The button shows a list/],
    [(w) => { w.recorder.choose = (list) => { w.now += 6 * 60_000; return everyLine(list); }; }, /too old when you confirmed it, so nothing was removed/],
    [(w) => { w.settings['wslContainers.unreadDays'] = 7; }, /^The settings are not the ones that the page shows/],
    [(w) => { w.recorder.choose = (list) => { w.settings['wslContainers.keepFiles'] = ['my-models', 'other']; return everyLine(list); }; }, /^The settings are not the ones that the page shows/],
    [(w) => { w.actions.A27 = { ...w.actions.A27, shown: [] }; }, /list/],
    [(w) => { w.actions.A27 = empty(w.actions.A27); }, /^Nothing to clean: no file in the named volumes/],
    [(w) => { w.actions.A27 = { ...w.actions.A27, reason: 'the machine is too busy' }; }, /^Looking did not work: the machine is too busy\. Nothing was removed\.$/],
  ];
  for (const [change, said] of cases) {
    const w = new World();
    change(w);
    await w.press('A27');
    assert.match(w.lines('A27'), said);
    assert.deepEqual([w.confirms, w.host.journal.entries()], [[], []], String(said));
  }
});

critical('all three: one list, ticked where the use is known, one question with the totals, and three runs one after the other', async () => {
  const w = new World();
  const reads = (w.actions.A27.volumeFiles as { volumes: Record<string, unknown>[] }).volumes;
  Object.assign(reads[1] ?? {}, { reads: 'known', warning: '' });
  const going = w.press('all');
  await settle();
  assert.deepEqual([w.looked, w.recorder.lists.length, w.recorder.modals.length], [[...WSLC_IDS], 1, 1]);
  assert.deepEqual(ticks(w.recorder.lists[0] ?? assert.fail()), {
    '2 stopped containers': true, 'example/app-3:1': false, 'example/app-2:1': true, 'example/app-1:1': true, 'hub/old-model/weights.bin': false, 'hub/other-model/weights.bin': false, 'packages/big.tar': true,
  });
  const { message, detail } = w.recorder.modals[0] ?? assert.fail();
  assert.equal(message, 'WSL containers: remove 2 stopped containers, 2 images and 1 file from 1 volume (3.4 GB)?');
  assert.match(detail, /Images that only these containers used stay this time/);
  assert.deepEqual(w.ids(), ['A25'], 'the next part waits for the end of this one');
  assert.match(w.lines('all'), /^Removing stopped containers since \d\d:\d\d\. If you close this window, this part goes on and the others do not start\.$/);
  assert.match(w.host.controls().reason, /./, 'no other cleanup starts beside it');
  await w.tick();
  assert.deepEqual(w.ids(), ['A25', 'A26']);
  assert.match(w.lines('all'), /^Stopped containers: 1 container removed, 1\.0 GB\.\nRemoving images/);
  await w.tick();
  await w.tick();
  await going;
  assert.deepEqual(w.confirms.map(({ id, ticked }) => [id, ticked.length]), [['A25', 0], ['A26', 2], ['A27', 1]]);
  assert.match(w.lines('all'), /^Stopped containers: 1 container[^]*\nImages: 1 image removed[^]*\nFiles in volumes: 1 file removed, 1\.0 GB\.$/);
  assert.deepEqual(w.recorder.notices.map(({ sentence }) => /^Clean WSL containers: /.test(sentence)), [true], 'one message at the end');
  assert.equal(w.durable.get('wslCare.cleanup.wslcAll.v1'), undefined);
});

critical('all three: a part that is refused or fails does not stop the others, and the result says why', async () => {
  const w = new World();
  w.recorder.choose = everyLine;
  w.handOffs.A25 = { kind: 'busy', messages: [], running: undefined };
  w.shows.A26 = ended('A26', 0, { run: { kind: 'act', trigger: 'manual', startedAt: '2026-10-05T10:00:01Z', outcome: 'failed', actions: [{ id: 'A26', status: 'failed', count: 0, freedBytes: 0 }] }, detail: { actions: [{ id: 'A26', status: 'failed', reason: 'Docker gave no answer', run: {} }] } });
  const going = w.press('all');
  await settle();
  await w.tick();
  await w.tick();
  await going;
  assert.deepEqual(w.ids(), [...WSLC_IDS]);
  assert.match(w.lines('all'), /^Stopped containers: refused, nothing was removed: Another run holds the daemon[^\n]*\nImages: 0 images removed; Docker gave no answer\.\nFiles in volumes: 1 file removed/);
  assert.equal(w.block('all').level, 'warn');
});

critical('all three: nothing more starts when it is not known how a part ended, after Stop, and after another setting', async () => {
  const cases: readonly [(w: World) => void, RegExp][] = [
    [(w) => { w.handOffs.A25 = { kind: 'outcomeUnknown', runId: undefined, reason: 'no answer' } as HandOffOutcome; }, /^Stopped containers: it is not known whether it started\.\nImages: not started, because it is not known how the part before ended\.\nFiles/],
    [(w) => { w.shows.A25 = { schemaVersion: 1, state: 'interrupted', reason: 'the machine went down' }; }, /^Stopped containers: interrupted, a part may be removed: the machine went down\.\nImages: not started, because it is not known/],
    [(w) => { w.onConfirm = () => { w.host.stopWslContainers(); }; }, /^Stopped containers: 1 container removed, 1\.0 GB\.\nImages: not started, because you stopped after the part before\./],
    [(w) => { w.onConfirm = () => { w.settings['wslContainers.unusedDays'] = 90; }; }, /^Stopped containers: 1 container removed, 1\.0 GB\.\nImages: not started, because the settings changed or could not be read\./],
  ];
  for (const [change, said] of cases) {
    const w = new World();
    w.recorder.choose = everyLine;
    change(w);
    const going = w.press('all');
    await settle();
    await w.tick();
    await going;
    assert.deepEqual(w.ids(), ['A25'], String(said));
    assert.match(w.lines('all'), said);
    assert.match(w.lines('all'), /Files in volumes: not started/);
  }
});

critical('all three: a run that hangs can be stopped meanwhile, and a result that another window took is asked for', async () => {
  const w = new World();
  w.recorder.choose = everyLine;
  const going = w.press('all');
  await settle();
  assert.equal(w.host.flow.busy(), false, 'Stop of a run that hangs needs the slot of this window');
  const other = new CleanupJournal(w.durable, () => AT);
  for (const _part of WSLC_IDS) {
    await other.remove(w.host.journal.entries()[0]?.id ?? assert.fail());
    while (w.timers.fire()) {
      await settle();
      if (w.host.journal.entries().length > 0) {
        break;
      }
    }
  }
  await going;
  assert.deepEqual(w.ids(), [...WSLC_IDS]);
  assert.match(w.lines('all'), /^Stopped containers: 1 container removed[^]*Images: 1 image removed[^]*Files in volumes: 1 file removed/);
});

critical('all three: what can not be looked at is said, and the rest is offered all the same', async () => {
  const w = new World();
  w.settings['wslContainers.volumes'] = [];
  w.actions.A25 = empty(w.actions.A25);
  const going = w.host.cleanWslContainers('all', { ...SETTINGS, 'wslContainers.volumes': [] }, 'Ubuntu');
  await settle();
  assert.deepEqual([w.looked, w.ids()], [['A25', 'A26'], ['A26']]);
  assert.match(w.recorder.modals[0]?.detail ?? '', /Stopped containers: Nothing to clean: no stopped container is old enough\. What stays: 1 runs\.\nFiles in volumes: not looked at, because no volume is named\./);
  await w.tick();
  await going;
});

critical('a window that closed in the middle leaves a note, and nothing starts by itself', async () => {
  const w = new World();
  w.recorder.choose = everyLine;
  void w.press('all');
  await settle();
  w.host.dispose();
  const next = new World(w.durable);
  assert.match(next.lines('all'), /^The window closed while all three were cleaned\. Begun: Stopped containers\. Not started: Images, Files in volumes\./);
  await next.tick();
  assert.deepEqual(next.confirms, []);
  assert.match(next.recorder.notices[0]?.sentence ?? '', /stopped WSL containers/, 'the run that went on is still told');
  next.host.forgetWslContainers();
  await settle();
  assert.match(next.lines('all'), /^One list of stopped containers/);
  assert.match(next.lines('A25'), /Last time, today \d\d:\d\d: 1 container removed, 1\.0 GB\./);
});

critical('a daemon without these cleanups shows nothing, and a press for another distribution starts nothing', async () => {
  const older = new World(new MapStore(), ['A4', 'A25']);
  assert.equal(older.host.wslContainers(), undefined);
  const w = new World();
  await w.press('all', 'Debian');
  assert.deepEqual(w.looked, []);
});

critical('an "All" line ticks and unticks its lines, a line unticks the "All" line, and a name can not draw a picture', async () => {
  const line = (id: string): PickRow => ({ kind: 'line', id, label: id, description: '', ticked: id === 'a' });
  const list: PickList = { title: '', placeholder: '', rows: [{ kind: 'all', id: 'every', label: '', covers: ['a', 'b', 'c'] }, { kind: 'all', id: 'two', label: '', covers: ['a', 'b'] }, line('a'), line('b'), line('c')] };
  const first = tickedFirst(list);
  const press = (before: ReadonlySet<string>, id: string): ReturnType<typeof tickedAfter> => tickedAfter(list, before, before.has(id) ? new Set([...before].filter((known) => known !== id)) : new Set([...before, id]));
  const two = press(first, 'two');
  assert.deepEqual([[...first], answerOf(list, two.ticked), two.whole, two.ticked.has('every')], [['a'], ['a', 'b'], true, false]);
  const all = press(two.ticked, 'c');
  assert.deepEqual([all.ticked.has('every'), all.whole], [true, false]);
  const less = press(all.ticked, 'a');
  assert.deepEqual([answerOf(list, less.ticked), less.ticked.has('every'), less.ticked.has('two')], [['b', 'c'], false, false]);
  assert.deepEqual(answerOf(list, press(all.ticked, 'every').ticked), []);
  const w = new World();
  (w.actions.A26.images as { images: { name: string }[] }).images.forEach((image) => { image.name = 'x$(check)[a](command:b)'; });
  await w.press('A26');
  assert.ok(w.recorder.lists[0]?.rows.every((row) => !row.label.includes('$(')));
});
