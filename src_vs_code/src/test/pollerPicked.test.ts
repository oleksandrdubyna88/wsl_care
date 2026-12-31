import assert from 'node:assert/strict';

import type { Failure, VerbOutcome } from '../client/outcome';
import type { Verb } from '../client/verbs';
import { type RunOptions } from '../client/WslCareClient';
import { Poller } from '../poll/poller';
import { OutcomeStore, type PanelVerb } from '../state/outcomeStore';
import { type DistroList, type DistroTarget } from '../wsl/distroTarget';
import { distroListOf } from '../wsl/distroList';
import { listed } from './support/distroNames';
import { ManualClock } from './support/manualClock';
import { answered, headBody } from './support/outcomes';
import { verboseTable } from './support/recordingRunner';
import { additional } from './support/suites';

/**
 * The poller stores every outcome under the distribution its read was started FOR, so two distributions' answers
 * cannot land in one slot.
 */

const DEBIAN = listed('Debian');

interface Call {
  readonly target: string;
  readonly verb: Verb;
  readonly options: RunOptions;
}

interface Deferred<T> {
  readonly promise: Promise<T>;
  resolve(value: T): void;
}

function deferred<T>(): Deferred<T> {
  let resolve: (value: T) => void = () => undefined;
  const promise = new Promise<T>((r) => { resolve = r; });

  return { promise, resolve };
}

function panelVerb(verb: Verb): PanelVerb {
  if (verb === 'version') {
    throw new Error('the poller never asks --version');
  }

  return verb;
}

function label(target: DistroTarget): string {
  return target.kind === 'picked' ? target.distro : 'default';
}

function distroOf(outcome: VerbOutcome | undefined): string {
  return outcome !== undefined && outcome.kind === 'answered' ? outcome.distro : `not answered: ${JSON.stringify(outcome)}`;
}

/** What `listDistros()` answers when WSL reports `names` (Ubuntu the default), all running. */
function listOf(...names: string[]): DistroList {
  return distroListOf(verboseTable(names.map((name) => ({ name, running: true })), names[0]), names);
}

interface World {
  readonly poller: Poller;
  readonly store: OutcomeStore;
  readonly clock: ManualClock;
  readonly calls: Call[];
  setting: string;
  /** What the next `listDistros()` answers. */
  list: DistroList | Failure;
  /** Overrides the answer of one call: `<target> <verb>`. */
  readonly answers: Map<string, () => Promise<VerbOutcome>>;
}

/** A poller over a `run` that answers as the distribution its TARGET names (the default being Ubuntu), recording every call. */
function world(): World {
  const clock = new ManualClock();
  const store = new OutcomeStore();
  const calls: Call[] = [];
  const answers = new Map<string, () => Promise<VerbOutcome>>();
  const w = { setting: '', list: listOf('Ubuntu', 'Debian') as DistroList | Failure };
  const run = (verb: Verb, target: DistroTarget, options: RunOptions = {}): Promise<VerbOutcome> => {
    calls.push({ target: label(target), verb, options });
    const scripted = answers.get(`${label(target)} ${verb}`);

    return scripted !== undefined ? scripted() : Promise.resolve(answered(panelVerb(verb), headBody(panelVerb(verb)), target.kind === 'picked' ? target.distro : 'Ubuntu'));
  };
  const poller = new Poller({ run, listDistros: () => Promise.resolve(w.list), store, focused: () => true, refreshSeconds: () => undefined, timers: clock, target: () => w.setting });

  return Object.assign(w, { poller, store, clock, calls, answers });
}

/** The poller has been told what WSL lists, as every pick follows a `listDistros()`. */
async function listedWorld(): Promise<World> {
  const w = world();
  await w.poller.listDistros();

  return w;
}

additional('Ubuntu\'s preview resolving AFTER Debian\'s lands in Ubuntu\'s slot — the two never mix', async () => {
  const w = await listedWorld();
  const ubuntuPreview = deferred<VerbOutcome>();
  w.answers.set('default preview', () => ubuntuPreview.promise);
  const panel = w.poller.refreshPanel();
  await w.poller.readPicked(DEBIAN);
  assert.equal(distroOf(w.store.snapshotOf(DEBIAN).preview), 'Debian');
  ubuntuPreview.resolve(answered('preview', headBody('preview'), 'Ubuntu'));
  await panel;
  assert.equal(distroOf(w.store.snapshot().preview), 'Ubuntu');
  assert.equal(distroOf(w.store.snapshotOf(DEBIAN).preview), 'Debian', 'Ubuntu\'s late answer did not reach Debian\'s slot');
});
