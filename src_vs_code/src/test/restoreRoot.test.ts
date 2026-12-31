import assert from 'node:assert/strict';

import { CleanupController, type CleanupClient } from '../root/cleanupController';
import { answered, headBody } from './support/outcomes';
import { goldenFile } from './support/paths';
import { exited, recordingRunner, type Scripted } from './support/recordingRunner';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import { critical } from './support/suites';

/**
 * *Restore* through the root road: A20's preview and its detached confirm, the entry ids on stdin.
 */

const ROOT = '-d Ubuntu -u root --cd / --exec /opt/wsl-care/bin/wsl-care';
const RUN = '20000101T000000Z-1';
const ENTRY = '0123456789abcdef';
const OTHER = 'fedcba9876543210';
const PREVIEW_A20 = `${ROOT} act A20 --preview --entry - --json`;
const CONFIRM_A20 = `${ROOT} act A20 --confirm --manual --detach --entry - --json`;

/** `act A20 --preview --entry - --json` as the daemon answers it: the act envelope of the A4 golden, A20's own line inside. */
function previewText(): string {
  return JSON.stringify({ ...goldenFile('act-a4-preview.json'), actions: [goldenFile('act-a20-preview-action.json')] });
}

function handOff(): string {
  return JSON.stringify({ schemaVersion: 1, result: 'accepted', kind: 'act', runId: RUN, unit: `wsl-care-act@${RUN}.service`, productVersion: '0.1.0' });
}

function controller(script: Readonly<Record<string, Scripted>>): { controller: CleanupController; runner: ReturnType<typeof recordingRunner> } {
  const runner = recordingRunner({ [`${ROOT} --version`]: exited(0, '0.1.0\n'), ...script });
  const client: CleanupClient = { rootTarget: () => Promise.resolve({ wsl: 'C:\\Windows\\System32\\wsl.exe', distro: 'Ubuntu' }), run: () => Promise.resolve(answered('status', headBody('status'))) };
  let now = 1_000_000;

  return { controller: new CleanupController({ client, runner: runner.runner, now: () => now, sleep: (ms) => { now += ms; return Promise.resolve(); } }), runner };
}

critical('the preview pipes the page\'s ids; the CONFIRM pipes the ids the preview SHOWED — never the selection it was asked for', async () => {
  const c = controller({ [PREVIEW_A20]: exited(0, previewText()), [CONFIRM_A20]: exited(0, handOff()) });
  const outcome = await c.controller.previewRestore([ENTRY, OTHER], DEFAULT_TARGET);
  assert.ok(outcome.kind === 'previewed', JSON.stringify(outcome).slice(0, 200));
  assert.deepEqual(outcome.preview.restore?.names, [ENTRY], 'the daemon showed one of the two (the other is no longer restorable)');
  assert.equal((await c.controller.confirm(outcome.preview)).kind, 'accepted');
  const stdins = c.runner.requests.filter((r) => r.stdin !== undefined).map((r) => r.stdin?.toString('utf8'));
  assert.deepEqual(stdins, [`${ENTRY}\n${OTHER}\n`, `${ENTRY}\n`]);
  assert.ok(c.runner.requests.every((r) => r.args.every((a) => a !== ENTRY && a !== OTHER)), 'no id travels as argv');
});
