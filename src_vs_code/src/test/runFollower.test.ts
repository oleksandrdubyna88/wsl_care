import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { DEFAULT_NUMBERS, type Numbers } from '../settings/numbers';
import { FALLBACK_LIMITS, type DaemonLimits } from '../shared/daemonLimits';

import { CleanupJournal, type JournalEntry, type NewEntry } from '../cleanup/journal';
import { RunFollower, type RunResult } from '../cleanup/runFollower';
import type { ReadOutcome, VerbOutcome } from '../client/outcome';
import type { RunRead } from '../client/verbs';
import { runIdOf, type RunId } from '../root/rootIds';
import type { RunningBlock } from '../root/rootOutcome';
import { ManualTimers, MapStore } from './support/memento';
import { answered, headBody } from './support/outcomes';
import { GOLDEN_ROOT } from './support/paths';
import { additional, critical } from './support/suites';

/**
 * The durable poll over a `globalState`-shaped store, a scripted `status`, scripted run reads, and a timer and clock
 * the test moves. Every read is recorded.
 */

const T0 = Date.parse('2026-10-05T10:00:00.000Z');
const RUN = '20261005T100000Z-77';
/** The poll's numbers, in milliseconds, as the default settings give them. */
const FOLLOW_POLL = {
  intervalMs: DEFAULT_NUMBERS.followPollSeconds * 1000,
  ceilingMs: DEFAULT_NUMBERS.followCeilingMinutes * 60_000,
  graceMs: DEFAULT_NUMBERS.requestGraceSeconds * 1000,
};

function runId(text: string): RunId {
  const id = runIdOf(text);
  assert.ok(id !== undefined);
  return id;
}

function golden(name: string): Record<string, unknown> {
  return JSON.parse(fs.readFileSync(path.join(GOLDEN_ROOT, 'head', name), 'utf8')) as Record<string, unknown>;
}

function running(state: string, extra: Record<string, unknown> = {}): Record<string, unknown> {
  return { state, reason: `run ${RUN} is ${state}`, runId: RUN, actions: ['A4'], current: 'A4', trigger: 'manual', ...extra };
}

function statusWith(block: Record<string, unknown> | undefined): VerbOutcome {
  const body = headBody('status');
  body.running = block ?? { state: 'none' };
  return answered('status', body);
}

function show(state: string): ReadOutcome {
  return { kind: 'read', read: 'runsShow', distro: 'Ubuntu', body: { schemaVersion: 1, runId: RUN, state } };
}

function done(): ReadOutcome {
  return { kind: 'read', read: 'runsShow', distro: 'Ubuntu', body: golden('runs-show-done.json') };
}

function listing(runs: unknown[]): ReadOutcome {
  return { kind: 'read', read: 'runs', distro: 'Ubuntu', body: { schemaVersion: 1, count: runs.length, runs } };
}

class World {
  readonly timers = new ManualTimers();
  readonly journal: CleanupJournal;
  readonly reads: RunRead[] = [];
  readonly shown: RunResult[] = [];
  readonly faults: unknown[] = [];
  readonly clock = { now: T0 };
  readonly follower: RunFollower;
  statusCalls = 0;
  afterTerminal = 0;
  status: VerbOutcome = statusWith(undefined);
  /** What the store's newest status says is running — the follower's `running()`. */
  storeRunning: RunningBlock | undefined = undefined;
  answer: (request: RunRead) => ReadOutcome | Promise<ReadOutcome> = () => show('unknown');
  focused = true;
  numbers: Numbers = DEFAULT_NUMBERS;
  limits: DaemonLimits = FALLBACK_LIMITS;

  constructor(readonly store = new MapStore()) {
    this.journal = new CleanupJournal(store, () => this.clock.now);
    this.follower = new RunFollower({
      journal: this.journal,
      status: () => { this.statusCalls += 1; return Promise.resolve(this.status); },
      read: (request) => { this.reads.push(request); return Promise.resolve(this.answer(request)); },
      show: (result) => { this.shown.push(result); },
      afterTerminal: () => { this.afterTerminal += 1; return Promise.resolve(); },
      focused: () => this.focused,
      running: () => this.storeRunning,
      wallNow: () => this.clock.now,
      timers: this.timers,
      fault: (error) => { this.faults.push(error); },
      numbers: () => this.numbers,
      limits: () => this.limits,
    });
  }
}

async function addedTo(journal: CleanupJournal, entry: NewEntry): Promise<JournalEntry> {
  const added = await journal.add(entry);
  assert.ok(added !== undefined, 'the journal took it');
  return added;
}

const RUN_ENTRY: NewEntry = { kind: 'run', op: 'clean', distro: 'Ubuntu', actions: ['A4'], since: new Date(T0).toISOString(), runId: runId(RUN) };
const UNRESOLVED: NewEntry = { kind: 'unresolved', op: 'clean', distro: 'Ubuntu', actions: ['A4'], since: new Date(T0).toISOString() };

/** Fires the armed poll and waits for its tick to finish. */
async function poll(w: World): Promise<void> {
  assert.ok(w.timers.fire(), 'a poll was armed');
  await settle();
}

async function settle(): Promise<void> {
  for (let i = 0; i < 30; i += 1) {
    await new Promise((resolve) => setImmediate(resolve));
  }
}

async function ours(w: World, entry: NewEntry): Promise<JournalEntry> {
  const added = await addedTo(w.journal, entry);
  w.follower.started(added.id);
  return added;
}

critical('a run this window follows: status every 4 s while it is in flight, then ONE runs show at the terminal state, shown, removed, and the poll stops', async () => {
  const w = new World();
  await ours(w, RUN_ENTRY);
  w.status = statusWith(running('live'));
  w.follower.kick();
  assert.equal(w.timers.armed[0]?.ms, FOLLOW_POLL.intervalMs);
  assert.ok(FOLLOW_POLL.intervalMs >= 3_000 && FOLLOW_POLL.intervalMs <= 5_000, 'M6: every 3–5 s');
  await poll(w);
  await poll(w);
  assert.deepEqual(w.reads, [], 'status only, while the run is in flight');
  w.answer = done;
  w.status = statusWith(undefined);
  await poll(w);
  assert.deepEqual(w.reads, [{ read: 'runsShow', runId: RUN }]);
  assert.equal(w.shown.length, 1);
  assert.equal(w.shown[0]?.kind, 'run');
  assert.deepEqual(new CleanupJournal(w.store, () => w.clock.now).entries(), [], 'the entry left with its terminal answer');
  assert.equal(w.afterTerminal, 1, 'the panel re-read once (Docker after)');
  assert.equal(w.timers.pending(), 0, 'it stopped itself');
  assert.equal(w.statusCalls, 3);
});

critical('§15k #4 + review B1: past 30 minutes a run in flight gets ONE record read; only then does it end as "state unknown" WITH its run id', async () => {
  const w = new World();
  await ours(w, RUN_ENTRY);
  w.status = statusWith(running('wedged'));
  w.answer = () => show('running');
  w.follower.kick();
  await poll(w);
  assert.deepEqual(w.reads, []);
  w.clock.now = T0 + FOLLOW_POLL.ceilingMs + 1;
  await poll(w);
  assert.deepEqual(w.reads, [{ read: 'runsShow', runId: RUN }], 'the one record read before the ceiling may end it');
  assert.equal(w.shown[0]?.kind, 'ceiling');
  assert.equal(w.shown[0]?.entry.kind === 'run' ? w.shown[0].entry.runId : '', RUN);
  assert.deepEqual(w.journal.entries(), []);
  assert.equal(w.timers.pending(), 0);
});

critical('a run that is alive goes on past the 30 minutes: its end is shown, never "state unknown"; the same for a run of the timer', async () => {
  const live = { ...show('running'), body: { schemaVersion: 1, runId: RUN, state: 'running', running: running('live') } } as ReadOutcome;
  const silent = { kind: 'timedOut', timeoutMs: 1, read: 'runsShow' } as ReadOutcome;
  for (const [status, record] of [[running('live'), live], [running('live'), silent], [undefined, live], [undefined, show('queued')]] as const) {
    const w = new World();
    await ours(w, RUN_ENTRY);
    w.status = statusWith(status);
    w.answer = () => record;
    w.follower.kick();
    for (const minutes of [1, 31, 75]) {
      w.clock.now = T0 + minutes * 60_000;
      await poll(w);
    }
    assert.deepEqual([w.shown, w.journal.entries().length], [[], 1]);
    w.status = statusWith(undefined);
    w.answer = done;
    await poll(w);
    assert.deepEqual([w.shown.map(({ kind }) => kind), w.journal.entries()], [['run'], []]);
  }
  const hangs = new World();
  await ours(hangs, RUN_ENTRY);
  hangs.follower.kick();
  for (const [minutes, state] of [[31, 'live'], [32, 'wedged']] as const) {
    hangs.clock.now = T0 + minutes * 60_000;
    hangs.status = statusWith(running(state));
    hangs.answer = () => ({ ...live, body: { ...(live as { body: object }).body, running: running(state) } }) as ReadOutcome;
    await poll(hangs);
  }
  assert.deepEqual(hangs.shown.map(({ kind }) => kind), ['ceiling'], 'a run that was alive past the ceiling and then hangs still ends');
  const timer = new World();
  timer.storeRunning = {} as RunningBlock;
  timer.status = statusWith(running('live', { trigger: 'timer' }));
  for (const minutes of [1, 32]) {
    timer.clock.now = T0 + minutes * 60_000;
    await timer.follower.tick();
  }
  timer.answer = done;
  timer.status = statusWith(undefined);
  await timer.follower.tick();
  assert.deepEqual(timer.shown.map(({ kind }) => kind), ['run']);
});

additional('review B4: at the grace, a matching run that is WEDGED is adopted, and one whose block is unknown / unreadable is waited on — never "never ran"', async () => {
  const cases: readonly [Record<string, unknown>, string][] = [
    [running('wedged'), 'run'],
    [{ state: 'unknown', reason: 'the pid cannot be inspected' }, 'unresolved'],
    [{ state: 'unreadable', reason: 'running.json does not parse' }, 'unresolved'],
    [running('live', { runId: undefined }), 'unresolved'],
  ];
  for (const [block, expected] of cases) {
    const w = new World();
    await ours(w, UNRESOLVED);
    w.clock.now = T0 + FOLLOW_POLL.graceMs + 1;
    w.status = statusWith(block);
    w.answer = () => listing([]);
    w.follower.kick();
    await poll(w);
    assert.equal(w.journal.entries()[0]?.kind, expected, JSON.stringify(block));
    assert.deepEqual(w.shown, [], 'nothing decided while a matching run may be in flight');
  }
});

critical('unresolved, after the grace: runs over the window, widened by the clock skew (review B3); ONE match is the run, NONE "never ran", SEVERAL candidates', async () => {
  const lines = (n: number) => Array.from({ length: n }, (_, i) => ({ runId: `20261005T10000${i}Z-${80 + i}`, trigger: 'manual', startedAt: `2026-10-05T10:00:0${i}+00:00`, outcome: 'completed', actions: [{ id: 'A4', status: 'ran', count: 1, freedBytes: 5 }] }));
  const earlier = { ...lines(1)[0], startedAt: '2026-10-05T09:59:50+00:00' };
  const cases: readonly [unknown[], string][] = [[lines(1), 'adopted'], [[], 'neverRan'], [lines(2), 'ambiguous'], [[{ ...lines(1)[0], trigger: 'timer' }], 'neverRan'], [[earlier], 'adopted']];
  for (const [runs, expected] of cases) {
    const w = new World();
    await ours(w, UNRESOLVED);
    w.answer = (request) => (request.read === 'runs' ? listing(runs) : show('done'));
    w.follower.kick();
    await poll(w);
    assert.deepEqual(w.reads, [], 'not before the grace');
    w.clock.now = T0 + FOLLOW_POLL.graceMs + 1;
    await poll(w);
    assert.deepEqual(w.reads[0], { read: 'runs', from: '2026-10-05T09:55:00Z', to: '2026-10-05T10:06:32Z' }, 'both ends widened by 5 minutes');
    const outcome = w.journal.entries()[0]?.kind === 'run' ? 'adopted' : w.shown[0]?.kind;
    assert.equal(outcome, expected, JSON.stringify(runs));
    if (expected === 'ambiguous') {
      assert.ok(w.shown[0]?.kind === 'ambiguous');
      assert.deepEqual(w.shown[0].candidates, ['20261005T100000Z-80', '20261005T100001Z-81']);
    }
  }
});
