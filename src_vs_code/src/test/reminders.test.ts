import assert from 'node:assert/strict';

import type { VerbOutcome } from '../client/outcome';
import { parseDaemonVersion } from '../client/handshake';
import { buildPanelView } from '../panel/viewModel';
import { RemindersHost, type RemindersOptions } from '../reminders/remindersHost';
import { barView } from '../statusBar/statusBarModel';
import { answered, headBody } from './support/outcomes';
import { critical } from './support/suites';

/** The person learns that the daemon is old and that dry run cleans nothing; both were silent for 68 days (#216). */

function withDaemon(version: string): VerbOutcome {
  return { ...answered('status', headBody('status')), daemonVersion: parseDaemonVersion(version) } as VerbOutcome;
}

function host(version: string, runs: readonly object[], seen = new Map<string, unknown>()): { host: RemindersHost; offers: string[]; updates: number[]; seen: Map<string, unknown> } {
  const offers: string[] = [];
  const updates: number[] = [];
  const options: RemindersOptions = {
    read: () => Promise.resolve({ kind: 'read', read: 'runs', distro: 'Ubuntu', body: { runs } }),
    status: () => withDaemon(version),
    wallNow: () => Date.parse('2026-12-31T10:00:00Z'),
    seen: { get: (key) => seen.get(key), update: (key, value) => { seen.set(key, value); return Promise.resolve(); } },
    offer: (old) => { offers.push(old.installed); return Promise.resolve(true); },
    update: () => { updates.push(1); },
  };

  return { host: new RemindersHost(options), offers, updates, seen };
}

critical('an old daemon is told in the panel with an update button, and in one notification that a reload does not repeat', async () => {
  const first = host('0.1.2+abc', []);
  await Promise.all([first.host.statusChanged(), first.host.statusChanged()]);
  const reloaded = host('0.1.2', [], first.seen);
  await reloaded.host.statusChanged();
  assert.deepEqual([first.offers, first.updates.length, reloaded.offers], [['0.1.2'], 1, []]);
  await host('0.5.0', [], first.seen).host.statusChanged();
  const back = host('0.1.2', [], first.seen);
  await back.host.statusChanged();
  assert.deepEqual(back.offers, [], 'a switch between two distributions does not tell again');
  assert.match(barView(withDaemon('0.1.2')).text, /update daemon$/);
  const view = buildPanelView({ status: withDaemon('0.1.2'), preview: undefined, doctor: undefined, checking: false }, undefined, undefined, undefined, undefined, undefined, undefined, undefined, { reminders: first.host.view(), servers: [] });
  assert.match(view.reminders[0]?.text ?? '', /0\.1\.2 is installed/);
  assert.ok(view.actions.some((a) => a.id === 'installDaemon'));
  assert.deepEqual(host('99.0.0', []).host.view(), [], 'a newer daemon is not old');
});

critical('dry run is told from the newest run of the timer, and not after a real run', async () => {
  const dry = { trigger: 'timer', startedAt: '2026-12-31T04:00:00Z', dryRun: true, wouldFreeBytes: 5_200_000_000 };
  const on = host('99.0.0', [{ ...dry, startedAt: '2026-12-30T04:00:00Z', dryRun: false }, dry]);
  await on.host.refresh();
  assert.match(on.host.view()[0]?.text ?? '', /cleaned nothing.*5\.2 GB.*first 7 days/);
  const off = host('99.0.0', [dry, { ...dry, startedAt: '2026-12-31T08:00:00Z', dryRun: false }]);
  await off.host.refresh();
  assert.deepEqual(off.host.view(), []);
});
