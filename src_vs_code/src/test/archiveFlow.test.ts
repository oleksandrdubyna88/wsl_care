import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { chooseArchiveFolder, STOP_LABEL, stopArchiving, USE_FOLDER_LABEL, type ArchiveFlowDeps } from '../archive/archiveFlow';
import { newArchiveRecorder, recordingArchiveUi, type ArchiveRecorder } from '../archive/archiveRecorder';
import type { ReadOutcome } from '../client/outcome';
import type { RunRead } from '../client/verbs';
import type { ProcessRequest } from '../process/runner';
import { DEFAULT_NUMBERS } from '../settings/numbers';
import { FALLBACK_LIMITS } from '../shared/daemonLimits';
import { GOLDEN_ROOT } from './support/paths';
import { exited } from './support/recordingRunner';
import { critical } from './support/suites';

/**
 * The archive's two flows over a recorded UI and a scripted runner: pick → the daemon judges → a refusal writes
 * NOTHING → only the modal's confirm writes, in the daemon's own spelling.
 */

function golden(name: string): Record<string, unknown> {
  return JSON.parse(fs.readFileSync(path.join(GOLDEN_ROOT, 'head', name), 'utf8')) as Record<string, unknown>;
}

const TARGET = { wsl: 'C:\\Windows\\System32\\wsl.exe', distro: 'Ubuntu' };

interface World {
  readonly deps: ArchiveFlowDeps;
  readonly recorder: ArchiveRecorder;
  readonly reads: RunRead[];
  readonly writes: ProcessRequest[];
  readonly busy: string[];
}

function world(): World {
  const recorder = newArchiveRecorder();
  const reads: RunRead[] = [];
  const writes: ProcessRequest[] = [];
  const busy: string[] = [];
  const read = (request: RunRead): Promise<ReadOutcome> => {
    reads.push(request);
    return Promise.resolve({ kind: 'read', read: request.read, distro: 'Ubuntu', body: golden('archive-check-base.json') });
  };
  const deps: ArchiveFlowDeps = {
    ui: recordingArchiveUi(recorder), read, target: () => Promise.resolve(TARGET),
    runner: (request) => { writes.push(request); return Promise.resolve(exited(0, 'archive.baseFolder = x (user)\n')); },
    numbers: () => DEFAULT_NUMBERS, limits: () => FALLBACK_LIMITS, busy: (text) => busy.push(text),
  };

  return { deps, recorder, reads, writes, busy };
}

const CONFIG_SET = ['-d', 'Ubuntu', '--cd', '/', '--exec', '/opt/wsl-care/bin/wsl-care', 'config', 'set', 'archive.baseFolder'];

critical('choose: pick → check-base of the picked folder → the modal → Use this folder writes the DAEMON\'s spelling of it', async () => {
  const w = world();
  w.recorder.picked = 'v:\\ai-archive';
  w.recorder.answer = true;
  assert.equal(await chooseArchiveFolder(w.deps), 'written');
  assert.deepEqual(w.reads, [{ read: 'archiveCheckBase', path: 'V:\\ai-archive' }], 'asked as Windows spells it (upper-case drive)');
  assert.equal(w.recorder.modals.length, 1);
  assert.equal(w.recorder.modals[0]?.confirm, USE_FOLDER_LABEL);
  assert.match(w.recorder.modals[0]?.message ?? '', /V:\\ai-archive/);
  assert.match(w.recorder.modals[0]?.detail ?? '', /will write to \/mnt\/v\/ai-archive/);
  assert.match(w.recorder.modals[0]?.detail ?? '', /Warning: the Windows profile is unknown/);
  assert.deepEqual(w.writes.map((r) => r.args), [[...CONFIG_SET, '/mnt/v/ai-archive']]);
  assert.equal(w.recorder.notices.at(-1)?.level, 'info');
  assert.deepEqual(w.busy, ['Checking the folder…', '', 'Writing the archive setting…', '']);
});

critical('choose: another distribution than the page showed, or than the one that judged the folder, is never written', async () => {
  const w = world();
  w.recorder.picked = 'V:\\ai-archive';
  w.recorder.answer = true;
  assert.equal(await chooseArchiveFolder(w.deps, 'Debian'), 'refused');
  assert.equal(await chooseArchiveFolder({ ...w.deps, target: () => Promise.resolve({ ...TARGET, distro: 'Debian' }) }), 'failed');
  assert.deepEqual(w.writes, []);
});

critical('stop: its modal, then the EMPTY value — and a declined modal writes nothing', async () => {
  const declined = world();
  assert.equal(await stopArchiving(declined.deps), 'cancelled');
  assert.deepEqual(declined.writes, []);
  assert.equal(declined.recorder.modals[0]?.confirm, STOP_LABEL);
  const w = world();
  w.recorder.answer = true;
  assert.equal(await stopArchiving(w.deps), 'written');
  assert.deepEqual(w.writes.map((r) => r.args), [[...CONFIG_SET, '']]);
  assert.match(w.recorder.notices.at(-1)?.sentence ?? '', /^Archiving stopped/);
});
