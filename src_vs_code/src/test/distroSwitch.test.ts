import assert from 'node:assert/strict';

import type { VerbOutcome } from '../client/outcome';
import { VERBS, type Verb } from '../client/verbs';
import { WslCareClient } from '../client/WslCareClient';
import { Poller, type Timers } from '../poll/poller';
import type { ProcessResult } from '../process/runner';
import { OutcomeStore, type PanelVerb } from '../state/outcomeStore';
import { TEST_ENV } from './support/fakeWorld';
import { answered, headBody, NO_DISTRO_LIST } from './support/outcomes';
import { golden } from './support/paths';
import { daemonArgv, exited, exitedUtf16, LIST_QUIET, LIST_RUNNING, recordingRunner, type Scripted } from './support/recordingRunner';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import { critical } from './support/suites';

/**
 * Switching `wslCare.distro` while a call for the previous distribution is in flight: what the panel and the bar hold
 * is about the distribution the setting names NOW.
 */

interface Deferred<T> {
  readonly promise: Promise<T>;
  resolve(value: T): void;
}

function deferred<T>(): Deferred<T> {
  let resolve: (value: T) => void = () => undefined;
  const promise = new Promise<T>((r) => { resolve = r; });

  return { promise, resolve };
}

const NEVER: Timers = { every: () => () => undefined };

/** The poller asks only the three panel verbs; `version` reaching a fake here is a test defect, so it throws. */
function asPanelVerb(verb: Verb): PanelVerb {
  if (verb === 'version') {
    throw new Error('the poller never asks --version');
  }

  return verb;
}

function distroOf(outcome: VerbOutcome | undefined): string {
  return outcome !== undefined && outcome.kind === 'answered' ? outcome.distro : `not answered: ${JSON.stringify(outcome)}`;
}

/** WSL lists and runs both distributions; every daemon verb answers at once, except Ubuntu's `preview`, held. */
function heldUbuntuPreview(): { script: Record<string, Scripted>; held: Deferred<ProcessResult>; asked: Deferred<void> } {
  const held = deferred<ProcessResult>();
  const asked = deferred<void>();
  const status = JSON.stringify({ ...golden('head', 'status'), productVersion: '0.1.0' });
  const script: Record<string, Scripted> = {
    [LIST_QUIET]: exitedUtf16(0, 'Ubuntu\r\nDebian\r\n'),
    [LIST_RUNNING]: exitedUtf16(0, 'Ubuntu\r\nDebian\r\n'),
  };
  for (const distro of ['Ubuntu', 'Debian']) {
    script[daemonArgv(distro, VERBS.status)] = exited(0, status);
    script[daemonArgv(distro, VERBS.doctor)] = exited(0, JSON.stringify(golden('head', 'doctor')));
    script[daemonArgv(distro, VERBS.version)] = exited(0, '0.1.0\n');
    script[daemonArgv(distro, VERBS.preview)] = exited(0, JSON.stringify(golden('head', 'preview')));
  }
  script[daemonArgv('Ubuntu', VERBS.preview)] = () => { asked.resolve(); return held.promise; };

  return { script, held, asked };
}

critical('a preview asked for another distribution is not joined to the one still in flight for the previous one', async () => {
  const { script, held, asked } = heldUbuntuPreview();
  let distro = 'Ubuntu';
  const rec = recordingRunner(script);
  const client = new WslCareClient({ runner: rec.runner, platform: 'win32', env: TEST_ENV, distroSetting: () => distro });

  const first = client.run('preview', DEFAULT_TARGET);
  await asked.promise;
  distro = 'Debian';
  const second = client.run('preview', DEFAULT_TARGET);
  held.resolve(exited(0, JSON.stringify(golden('head', 'preview'))));

  assert.equal(distroOf(await first), 'Ubuntu');
  assert.equal(distroOf(await second), 'Debian', 'the call for Debian must reach Debian, not share the Ubuntu call in flight');
  assert.ok(rec.argvs().includes(daemonArgv('Debian', VERBS.preview)), `Debian's preview was never asked: ${rec.argvs().join(' | ')}`);
});

/** A poller whose `run` answers as the distribution named at the moment of the call; Ubuntu's `preview` is held. */
function pollerWorld(): { poller: Poller; store: OutcomeStore; held: Deferred<VerbOutcome>; asked: Promise<void>; setDistro(d: string): void } {
  const held = deferred<VerbOutcome>();
  const asked = deferred<void>();
  let distro = 'Ubuntu';
  const store = new OutcomeStore();
  const run = (verb: Verb): Promise<VerbOutcome> => {
    const panelVerb = asPanelVerb(verb);
    if (distro === 'Ubuntu' && verb === 'preview') {
      asked.resolve();
      return held.promise;
    }

    return Promise.resolve(answered(panelVerb, headBody(panelVerb), distro));
  };
  const options = { listDistros: NO_DISTRO_LIST, run, store, focused: () => true, refreshSeconds: () => undefined, timers: NEVER, target: () => distro };

  return { poller: new Poller(options), store, held, asked: asked.promise, setDistro: (d) => { distro = d; } };
}

critical('a late answer for the previous distribution never overwrites what the new one answered', async () => {
  const w = pollerWorld();
  void w.poller.refreshPanel();
  await w.asked;
  w.setDistro('Debian');
  await w.poller.refreshPanel();
  assert.equal(distroOf(w.store.snapshot().preview), 'Debian');

  w.held.resolve(answered('preview', headBody('preview'), 'Ubuntu'));
  await w.poller.settled();

  assert.equal(distroOf(w.store.snapshot().preview), 'Debian', 'Ubuntu\'s late preview replaced Debian\'s');
});
