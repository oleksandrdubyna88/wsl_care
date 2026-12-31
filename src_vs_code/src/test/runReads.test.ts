import assert from 'node:assert/strict';

import { RUN_READ_NAMES, RUN_READ_TIMEOUT_MS, runReadTail, type RunRead } from '../client/verbs';
import { WslCareClient } from '../client/WslCareClient';
import { TEST_ENV } from './support/fakeWorld';
import { exitedUtf16, LIST_QUIET, LIST_RUNNING, LIST_VERBOSE, recordingRunner, verboseTable, type Scripted } from './support/recordingRunner';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import { critical } from './support/suites';

/**
 * The run reads: each tail built from typed parts, and a value checked BEFORE anything starts.
 */

const RUN = '20000101T000000Z-1';
const FROM = '2026-10-05T10:00:00Z';
const TO = '2026-10-05T10:05:00Z';

function wsl(running: boolean): Record<string, Scripted> {
  return {
    [LIST_QUIET]: exitedUtf16(0, 'Ubuntu\r\n'),
    [LIST_VERBOSE]: exitedUtf16(0, verboseTable([{ name: 'Ubuntu', running }], 'Ubuntu')),
    [LIST_RUNNING]: exitedUtf16(0, running ? 'Ubuntu\r\n' : ''),
  };
}

function client(script: Record<string, Scripted>): { c: WslCareClient; rec: ReturnType<typeof recordingRunner> } {
  const rec = recordingRunner(script);
  return { c: new WslCareClient({ runner: rec.runner, platform: 'win32', env: TEST_ENV, distroSetting: () => '' }), rec };
}

const HISTORY_READS = { runsShow: { read: 'runsShow', runId: RUN }, runs: { read: 'runs', from: FROM, to: TO }, logs: { read: 'logs', from: FROM, to: TO } } as const;
const ARCHIVE_READS = { archiveStatus: { read: 'archiveStatus' }, archivePreview: { read: 'archivePreview' }, archiveCheckBase: { read: 'archiveCheckBase', path: 'V:\\a' }, archiveList: { read: 'archiveList' }, configGet: { read: 'configGet' } } as const;

critical('every run read\'s tail is built from its typed parts, and each has a stated ceiling', () => {
  const reads: { readonly [K in RunRead['read']]: RunRead } = { ...HISTORY_READS, ...ARCHIVE_READS };
  assert.deepEqual(RUN_READ_NAMES.map((name) => runReadTail(reads[name])), [['runs', 'show', RUN, '--json'], ['runs', '--from', FROM, '--to', TO, '--json'], ['logs', '--from', FROM, '--to', TO, '--json'], ['archive', 'status', '--json'], ['archive', 'preview', '--json'], ['archive', 'check-base', 'V:\\a', '--json'], ['archive', 'list', '--json'], ['config', 'get', '--json']]);
  for (const name of RUN_READ_NAMES) {
    assert.ok(RUN_READ_TIMEOUT_MS[name] > 0, name);
  }
});

critical('a value the daemon would never write is refused BEFORE anything starts — run ids, instants, an argv word smuggled in', async () => {
  const refused: readonly RunRead[] = [
    { read: 'runsShow', runId: '20000101T000000Z-01' },
    { read: 'runsShow', runId: `${RUN} --json` },
    { read: 'runsShow', runId: '-u' },
    { read: 'runs', from: '2026-10-05', to: TO },
    { read: 'runs', from: FROM, to: '2026-10-05T10:05:00+02:00' },
    { read: 'runs', from: '--period', to: 'today' },
    { read: 'runs', from: TO, to: FROM },
    { read: 'logs', from: '2026-10-05', to: '2026-10-06' },
    { read: 'logs', from: FROM, to: `${TO} --detail` },
    { read: 'logs', from: TO, to: FROM },
  ];
  for (const request of refused) {
    const { c, rec } = client(wsl(true));
    const outcome = await c.read(request, DEFAULT_TARGET);
    assert.equal(outcome.kind, 'readRefused', JSON.stringify(request));
    assert.deepEqual(rec.argvs(), [], `nothing started for ${JSON.stringify(request)}`);
  }
});
