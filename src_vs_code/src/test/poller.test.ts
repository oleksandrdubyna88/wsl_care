import assert from 'node:assert/strict';

import type { VerbOutcome } from '../client/outcome';
import { WINDOWS_SIDE } from '../client/windowsStatus';
import type { Verb } from '../client/verbs';
import type { RunOptions } from '../client/WslCareClient';
import { DEFAULT_REFRESH_SECONDS, effectiveSeconds, Poller } from '../poll/poller';
import { OutcomeStore } from '../state/outcomeStore';
import { ManualClock } from './support/manualClock';
import { answered, failed, headBody, NO_DISTRO_LIST, windowsBody } from './support/outcomes';
import { additional, critical } from './support/suites';

/**
 * The polling policy over a MANUAL clock: only the focused window polls, and only `status`.
 */

interface World {
  readonly poller: Poller;
  readonly store: OutcomeStore;
  readonly clock: ManualClock;
  readonly calls: { verb: Verb; options: RunOptions }[];
  focused: boolean;
  seconds: unknown;
}

function world(): World {
  const clock = new ManualClock();
  const store = new OutcomeStore();
  const calls: { verb: Verb; options: RunOptions }[] = [];
  const w: { focused: boolean; seconds: unknown } = { focused: true, seconds: undefined };
  const poller = new Poller({
    listDistros: NO_DISTRO_LIST,
    run: (verb, _target, options = {}) => { calls.push({ verb, options }); return Promise.resolve(okAnswer(verb)); },
    store,
    focused: () => w.focused,
    refreshSeconds: () => w.seconds,
    timers: clock,
    target: () => '',
  });
  return Object.assign(w, { poller, store, clock, calls });
}

function okAnswer(verb: Verb): VerbOutcome {
  return verb === 'version' ? failed(verb, { kind: 'interrupted' }) : answered(verb, headBody(verb));
}

function verbs(w: World): Verb[] {
  return w.calls.map((c) => c.verb);
}

critical('while focused, ONLY status is asked, once per interval', async () => {
  const w = world();
  w.poller.start();
  w.clock.advance(DEFAULT_REFRESH_SECONDS * 1000 * 3);
  await w.poller.settled();
  assert.deepEqual(verbs(w), ['status', 'status', 'status', 'status']);
  assert.ok(w.calls.every((c) => c.options.startIfStopped !== true), 'a poll never starts the VM');
});

additional('losing focus stops the interval; regaining it asks once at once and re-arms', async () => {
  const w = world();
  w.poller.start();
  await w.poller.settled();
  w.focused = false;
  w.poller.focusChanged(false);
  assert.deepEqual(w.clock.armed(), []);
  w.clock.advance(3_600_000);
  await w.poller.settled();
  assert.deepEqual(verbs(w), ['status']);
  w.focused = true;
  w.poller.focusChanged(true);
  await w.poller.settled();
  assert.deepEqual(verbs(w), ['status', 'status']);
  assert.deepEqual(w.clock.armed(), [DEFAULT_REFRESH_SECONDS * 1000]);
});

additional('a huge interval is clamped to one day — above 2^31-1 ms setInterval overflows and fires every millisecond', () => {
  const overflowing = Math.floor((2 ** 31) / 1000) + 1;
  assert.equal(effectiveSeconds(overflowing), 86_400);
  assert.equal(effectiveSeconds(1e12), 86_400);
  assert.equal(effectiveSeconds(86_400), 86_400);
  assert.equal(effectiveSeconds(Number.POSITIVE_INFINITY), DEFAULT_REFRESH_SECONDS, 'not a finite number: the default');
  const w = world();
  w.seconds = overflowing;
  w.poller.start();
  assert.deepEqual(w.clock.armed(), [86_400_000]);
  assert.ok((w.clock.armed()[0] ?? 0) <= 2 ** 31 - 1, 'what setInterval is handed stays within its 32-bit delay');
});

const WINDOWS_DISTRO = WINDOWS_SIDE;

/** The Windows reading as the bundled client hands it. */
function windowsAnswer(): VerbOutcome {
  return answered('status', windowsBody(), WINDOWS_DISTRO);
}

interface WindowsWorld extends World {
  /** Every ask in the order it was made: `status` (the distro's) and `windowsStatus`. */
  readonly order: string[];
  usable: boolean;
}

function windowsWorld(distro: (verb: Verb) => VerbOutcome = okAnswer, windows: () => Promise<VerbOutcome> = () => Promise.resolve(windowsAnswer())): WindowsWorld {
  const clock = new ManualClock();
  const store = new OutcomeStore();
  const calls: { verb: Verb; options: RunOptions }[] = [];
  const order: string[] = [];
  const w: { focused: boolean; seconds: unknown; usable: boolean } = { focused: true, seconds: undefined, usable: true };
  const poller = new Poller({
    listDistros: NO_DISTRO_LIST,
    run: (verb, _target, options = {}) => { calls.push({ verb, options }); order.push(verb); return Promise.resolve(distro(verb)); },
    store,
    focused: () => w.focused,
    refreshSeconds: () => w.seconds,
    timers: clock,
    target: () => '',
    windows: { usable: () => w.usable, status: () => { order.push('windowsStatus'); return windows(); } },
  });
  return Object.assign(w, { poller, store, clock, calls, order });
}

/** A Windows read the test finishes by hand — the exe that is still running. */
function heldWindows(): { windows: () => Promise<VerbOutcome>; starts: () => number; finish: (outcome: VerbOutcome) => void } {
  let starts = 0;
  let release: (outcome: VerbOutcome) => void = () => undefined;
  const held = new Promise<VerbOutcome>((resolve) => { release = resolve; });

  return { windows: () => { starts += 1; return held; }, starts: () => starts, finish: (outcome) => release(outcome) };
}

additional('a second tick while the windows read runs shares it — one start, one store write', async () => {
  const held = heldWindows();
  const w = windowsWorld(okAnswer, held.windows);
  const writes: unknown[] = [];
  w.store.onChange((snapshot) => { if (snapshot.windowsStatus !== undefined && writes.at(-1) !== snapshot.windowsStatus) { writes.push(snapshot.windowsStatus); } });
  w.poller.start();
  await Promise.resolve();
  w.clock.advance(DEFAULT_REFRESH_SECONDS * 1000);
  void w.poller.refreshPanel();
  await Promise.resolve();
  assert.equal(held.starts(), 1, 'a tick, an interval tick and a Refresh during the running read join it');
  held.finish(windowsAnswer());
  await w.poller.settled();
  assert.equal(held.starts(), 1);
  assert.equal(writes.length, 1, 'ONE store write — an older answer can never land after a newer one');
  w.clock.advance(DEFAULT_REFRESH_SECONDS * 1000);
  await w.poller.settled();
  assert.equal(held.starts(), 2, 'once it has ended, the next tick starts a read of its own');
});

critical('the end of a poll is told when BOTH sides have answered, and only for a poll', async () => {
  const held = heldWindows();
  const w = windowsWorld(okAnswer, held.windows);
  const seen: (string | undefined)[] = [];
  w.poller.onPolled(() => { const { status, windowsStatus } = w.store.snapshot(); seen.push(`${status?.kind} ${windowsStatus?.kind}`); });
  w.poller.start();
  await new Promise((resolve) => { setImmediate(resolve); });
  assert.equal(w.store.snapshot().status?.kind, 'answered');
  assert.deepEqual(seen, [], 'Windows still reads');
  held.finish(windowsAnswer());
  await w.poller.settled();
  assert.deepEqual(seen, ['answered answered']);
  await w.poller.refreshPanel();
  w.focused = false;
  await w.poller.tick();
  assert.equal(seen.length, 1);
});
