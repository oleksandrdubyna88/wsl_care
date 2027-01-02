import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { MIN_DAEMON_FOR_ACTIONS } from '../client/handshake';
import type { ProcessResult } from '../process/runner';
import { CleanupController, type CleanupClient } from '../root/cleanupController';
import type { HeldPreview } from '../root/rootOutcome';
import { answered, headBody, setAt, type Body } from './support/outcomes';
import { GOLDEN_ROOT, goldenFile } from './support/paths';
import { exited, recordingRunner, type Scripted } from './support/recordingRunner';
import { relayKeys, relayPreviewBody } from './support/relayBodies';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import { additional, critical } from './support/suites';

/**
 * The host-side cleanup controller over a recording runner that starts nothing: every ROOT call is asserted by its
 * exact argv and stdin, and a refused op by having started NOTHING.
 */

const TARGET = { wsl: 'C:\\Windows\\System32\\wsl.exe', distro: 'Ubuntu' } as const;
const ROOT = ['-d', 'Ubuntu', '-u', 'root', '--cd', '/', '--exec', '/opt/wsl-care/bin/wsl-care'];
const RUN_ID = '20000101T000000Z-1';

function argv(...tail: string[]): string {
  return [...ROOT, ...tail].join(' ');
}

const ROOT_CHECK = argv('--version');
const PREVIEW_A4 = argv('act', 'A4', '--preview', '--json');
const CONFIRM_A4 = argv('act', 'A4', '--confirm', '--manual', '--detach', '--only', '-', '--json');

function goldenText(name: string): string {
  return fs.readFileSync(path.join(GOLDEN_ROOT, 'head', name), 'utf8');
}

function previewBody(): Body {
  return JSON.parse(goldenText('act-a4-preview.json')) as Body;
}

function a4Of(body: Body): Body {
  return ((body.actions as Body[]).find((a) => a.id === 'A4') as Body);
}

function handOff(): string {
  return JSON.stringify({ schemaVersion: 1, result: 'accepted', kind: 'act', runId: RUN_ID, unit: `wsl-care-act@${RUN_ID}.service`, productVersion: '0.1.0' });
}

interface World {
  readonly controller: CleanupController;
  readonly runner: ReturnType<typeof recordingRunner>;
}

interface WorldInput {
  readonly script?: Readonly<Record<string, Scripted>>;
  readonly status?: Body;
}

function world(input: WorldInput = {}): World {
  const runner = recordingRunner({ [ROOT_CHECK]: exited(0, '0.1.0\n'), ...input.script });
  const client: CleanupClient = {
    rootTarget: () => Promise.resolve(TARGET),
    run: () => Promise.resolve(answered('status', input.status ?? headBody('status'))),
  };
  let now = 1_000_000;
  const controller = new CleanupController({ client, runner: runner.runner, now: () => now, sleep: (ms) => { now += ms; return Promise.resolve(); } });

  return { controller, runner };
}

async function heldA4(w: World): Promise<HeldPreview> {
  const outcome = await w.controller.preview(['A4'], DEFAULT_TARGET);
  assert.equal(outcome.kind, 'previewed', JSON.stringify(outcome).slice(0, 400));
  assert.ok(outcome.kind === 'previewed');
  return outcome.preview;
}

critical('an id outside the compiled registry, or none at all, is refused before any root call', async () => {
  for (const ids of [['A99'], ['--timer'], ['A4,A5'], []]) {
    const w = world();
    const outcome = await w.controller.preview(ids, DEFAULT_TARGET);
    assert.equal(outcome.kind, 'idsRefused', JSON.stringify(ids));
    assert.deepEqual(w.runner.argvs(), [], JSON.stringify(ids));
  }
});

critical('capabilities are the AUTHORITY: a daemon without them shows "Update daemon" naming the minimum, and starts NO root call', async () => {
  const status = setAt(headBody('status'), 'capabilities', ['running.block', 'runs.show']);
  setAt(status, 'productVersion', '0.1.0');
  const w = world({ status });
  const outcome = await w.controller.preview(['A4'], DEFAULT_TARGET);
  assert.deepEqual(outcome, { kind: 'actionsUnavailable', version: '0.1.0', minimum: MIN_DAEMON_FOR_ACTIONS, missing: ['act.shownList'] });
  assert.deepEqual(w.runner.argvs(), []);
});

critical('a confirm pipes EXACTLY the held preview\'s names on stdin — all 387 — and answers accepted with the run id', async () => {
  const w = world({ script: { [PREVIEW_A4]: exited(0, goldenText('act-a4-preview.json')), [CONFIRM_A4]: exited(0, handOff()) } });
  const preview = await heldA4(w);
  const outcome = await w.controller.confirm(preview);
  assert.deepEqual(outcome, { kind: 'accepted', runId: RUN_ID, unit: `wsl-care-act@${RUN_ID}.service`, productVersion: '0.1.0' });
  const confirm = w.runner.requests.at(-1);
  assert.equal(confirm?.args.join(' '), CONFIRM_A4);
  assert.equal(confirm?.stdin?.toString('utf8'), `${(a4Of(previewBody()).shown as string[]).join('\n')}\n`);
});

critical('a preview whose shown list holds a name that is not 64 hex digits is refused — never a partial list', async () => {
  const body = previewBody();
  (a4Of(body).shown as string[])[5] = 'ab'.repeat(31) + '-u';
  const w = world({ script: { [PREVIEW_A4]: exited(0, JSON.stringify(body)) } });
  const outcome = await w.controller.preview(['A4'], DEFAULT_TARGET);
  assert.equal(outcome.kind, 'shownListInvalid');
});

additional('an A4 preview that carries no shown list cannot be confirmed: refused, nothing started', async () => {
  const body = previewBody();
  delete a4Of(body).shown;
  const w = world({ script: { [PREVIEW_A4]: exited(0, JSON.stringify(body)) } });
  const preview = await heldA4(w);
  assert.equal(preview.a4, undefined);
  assert.equal((await w.controller.confirm(preview)).kind, 'shownListInvalid');
  assert.deepEqual(w.runner.argvs(), [ROOT_CHECK, PREVIEW_A4]);
});

critical('a confirm in another distribution than the preview\'s is refused', async () => {
  let target: typeof TARGET | { wsl: string; distro: string } = TARGET;
  const runner = recordingRunner({ [ROOT_CHECK]: exited(0, '0.1.0\n'), [PREVIEW_A4]: exited(0, goldenText('act-a4-preview.json')) });
  const controller = new CleanupController({
    client: { rootTarget: () => Promise.resolve(target), run: () => Promise.resolve(answered('status', headBody('status'))) },
    runner: runner.runner, now: () => 0, sleep: () => Promise.resolve(),
  });
  const held = await controller.preview(['A4'], DEFAULT_TARGET);
  assert.ok(held.kind === 'previewed');
  target = { wsl: TARGET.wsl, distro: 'Ubuntu-24.04' };
  assert.deepEqual(await controller.confirm(held.preview), { kind: 'distroChanged', previewed: 'Ubuntu', now: 'Ubuntu-24.04' });
});

const FULL_CHECK = argv('collect', '--detach', '--json');
const TIMED_OUT: ProcessResult = { kind: 'timedOut', timeoutMs: 90_000, treeEnded: false, stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) };

critical('M2: with no run id, the TIMER\'s run in flight is not adopted — reported unknown, naming the other run', async () => {
  const running = { state: 'live', runId: '20000101T000000Z-99', actions: ['collect'], trigger: 'timer', reason: 'run 20000101T000000Z-99 is live' };
  const w = world({ status: setAt(headBody('status'), 'running', running), script: { [FULL_CHECK]: TIMED_OUT } });
  const outcome = await w.controller.runFullCheck(DEFAULT_TARGET);
  assert.equal(outcome.kind, 'outcomeUnknown', JSON.stringify(outcome));
  assert.ok(outcome.kind === 'outcomeUnknown');
  assert.equal(outcome.runId, undefined);
  assert.equal(outcome.otherRun?.runId, '20000101T000000Z-99');
});

for (const code of [70, 130, 137, 143, 3, 4]) {
  critical(`M1: a detach that exited ${code} may have written its request — outcome UNKNOWN, followed, never a failure`, async () => {
    const w = world({ script: { [FULL_CHECK]: exited(code, '', 'wsl-care: cut off\n') } });
    const outcome = await w.controller.runFullCheck(DEFAULT_TARGET);
    assert.equal(outcome.kind, 'outcomeUnknown', JSON.stringify(outcome));
    assert.ok(outcome.kind === 'outcomeUnknown');
    assert.match(outcome.reason, new RegExp(`exited ${code}`));
    assert.notEqual(outcome.followed, undefined);
  });
}

critical('M4: a preview whose confirm went out cannot be confirmed again', async () => {
  const w = world({ script: { [PREVIEW_A4]: exited(0, goldenText('act-a4-preview.json')), [CONFIRM_A4]: exited(0, handOff()) } });
  const preview = await heldA4(w);
  assert.equal((await w.controller.confirm(preview)).kind, 'accepted');
  assert.deepEqual(await w.controller.confirm(preview), { kind: 'previewNotHeld' });
  assert.equal(w.runner.argvs().filter((a) => a === CONFIRM_A4).length, 1);
});

/** The preview of A26 or A27 as the daemon's golden file has it. */
function wslcPreview(id: 'A26' | 'A27', change: Body = {}): string {
  return JSON.stringify({ ...goldenFile('act-a4-preview.json'), actions: [{ ...goldenFile(`act-${id.toLowerCase()}-preview-action.json`), ...change }] });
}

critical('images and files of WSL containers: the confirm pipes exactly the ticked keys, and only keys that the preview showed', async () => {
  for (const id of ['A26', 'A27'] as const) {
    const [preview, confirm] = [argv('act', id, '--preview', '--json'), argv('act', id, '--confirm', '--manual', '--detach', '--only', '-', '--json')];
    const w = world({ script: { [preview]: exited(0, wslcPreview(id)), [confirm]: exited(0, handOff()) } });
    const outcome = await w.controller.preview([id], DEFAULT_TARGET);
    assert.ok(outcome.kind === 'previewed', JSON.stringify(outcome));
    const [first = '', , third = ''] = goldenFile(`act-${id.toLowerCase()}-preview-action.json`).shown as string[];
    for (const ticked of [[], ['f'.repeat(64)], [first, 'f'.repeat(64)], [first, first]]) {
      assert.equal((await w.controller.confirm(outcome.preview, ticked)).kind, 'shownListInvalid', JSON.stringify(ticked));
    }
    assert.equal(w.runner.argvs().filter((args) => args === confirm).length, 0);
    assert.equal((await w.controller.confirm(outcome.preview, [third, first])).kind, 'accepted');
    assert.deepEqual([w.runner.argvs().at(-1), String(w.runner.requests.at(-1)?.stdin)], [confirm, `${first}\n${third}\n`]);
  }
});

critical('a list of WSL containers that can not be read whole, or that is not the one a confirm can name, is refused', async () => {
  const files = goldenFile('act-a27-preview-action.json');
  const images = goldenFile('act-a26-preview-action.json').images as { images: Body[] };
  const cases: readonly ['A26' | 'A27', Body][] = [
    ['A27', { shown: (files.shown as string[]).slice(1) }],
    ['A27', { volumeFiles: { ...(files.volumeFiles as Body), volumes: [] } }],
    ['A26', { images: { ...images, images: images.images.map((image) => ({ ...image, bytes: '1' })) } }],
    ['A26', { images: { ...images, images: images.images.map((image) => ({ ...image, lastKnownUse: 'long ago' })) } }],
  ];
  for (const [id, change] of cases) {
    const w = world({ script: { [argv('act', id, '--preview', '--json')]: exited(0, wslcPreview(id, change)) } });
    assert.equal((await w.controller.preview([id], DEFAULT_TARGET)).kind, 'shownListInvalid', JSON.stringify(Object.keys(change)));
  }
});

const PREVIEW_A21 = argv('act', 'A21', '--preview', '--json');

function relayScript(keys: readonly string[]): Readonly<Record<string, Scripted>> {
  return { [PREVIEW_A21]: exited(0, JSON.stringify(relayPreviewBody(keys))) };
}

critical('S7b.2b: the confirm carries exactly the held processes as --process pairs, detached, never stdin', async () => {
  const keys = relayKeys(2);
  const confirm = argv('act', 'A21', '--confirm', '--manual', '--detach', '--process', keys[0] ?? '', '--process', keys[1] ?? '', '--json');
  const w = world({ script: { ...relayScript(keys), [confirm]: exited(0, handOff()) } });
  const outcome = await w.controller.preview(['A21'], DEFAULT_TARGET);
  assert.ok(outcome.kind === 'previewed');
  const handed = await w.controller.confirm(outcome.preview);
  assert.equal(handed.kind, 'accepted', JSON.stringify(handed).slice(0, 300));
  assert.equal(w.runner.argvs().at(-1), confirm);
  assert.equal(w.runner.requests.at(-1)?.stdin, undefined);
});
