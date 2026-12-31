import assert from 'node:assert/strict';

import { rootRequest, rootTimeoutMs, type RootOp } from '../root/rootCall';
import { entryIdsOf, runIdOf, shownProcessOf, volumeNameOf, type EntryIds, type RunId, type ShownProcess, type VolumeName } from '../root/rootIds';
import { bodyOf, stringsAt } from './support/body';
import { REPOSITORY_ROOT } from './support/paths';
import * as fs from 'node:fs';
import * as path from 'node:path';
import { additional, critical } from './support/suites';

/**
 * Each root op's argv, WORD FOR WORD, written out independently of `root/rootCall.ts`, the one module that spells a
 * root argv word.
 */

const TARGET = { wsl: 'C:\\Windows\\System32\\wsl.exe', distro: 'Ubuntu' } as const;
const PREFIX = ['-d', 'Ubuntu', '-u', 'root', '--cd', '/', '--exec', '/opt/wsl-care/bin/wsl-care'];
const RUN = runIdOf('20261004T101500Z-4242') as RunId;

function processes(count: number): ShownProcess[] {
  return Array.from({ length: count }, (_, i) => shownProcessOf(`${12_000 + i}:${36_500 + i}`) as ShownProcess);
}

function names(count: number): VolumeName[] {
  return Array.from({ length: count }, (_, i) => volumeNameOf(`${i.toString(16).padStart(8, '0')}${'cd'.repeat(28)}`) as VolumeName);
}

/** Entry ids, validated by the one road in. */
function entries(...texts: string[]): EntryIds {
  const ids = entryIdsOf(texts);
  assert.ok(ids !== undefined, texts.join(','));
  return ids;
}

const OPS: readonly { readonly op: RootOp; readonly tail: readonly string[] }[] = [
  { op: { op: 'preview', ids: ['A4'] }, tail: ['act', 'A4', '--preview', '--json'] },
  { op: { op: 'preview', ids: ['A5', 'A4', 'A10'] }, tail: ['act', 'A5,A4,A10', '--preview', '--json'] },
  { op: { op: 'confirm', ids: ['A10'], shown: undefined }, tail: ['act', 'A10', '--confirm', '--manual', '--detach', '--json'] },
  { op: { op: 'confirm', ids: ['A5', 'A4'], shown: names(2) }, tail: ['act', 'A5,A4', '--confirm', '--manual', '--detach', '--only', '-', '--json'] },
  { op: { op: 'confirm', ids: ['A21'], shown: undefined, processes: processes(2) }, tail: ['act', 'A21', '--confirm', '--manual', '--detach', '--process', '12000:36500', '--process', '12001:36501', '--json'] },
  { op: { op: 'stop', runId: RUN }, tail: ['act', '--stop', '20261004T101500Z-4242', '--json'] },
  { op: { op: 'fullCheck' }, tail: ['collect', '--detach', '--json'] },
  { op: { op: 'rootCheck' }, tail: ['--version'] },
  { op: { op: 'autoUpdate', on: true }, tail: ['update', 'auto', 'on'] },
  { op: { op: 'autoUpdate', on: false }, tail: ['update', 'auto', 'off'] },
  { op: { op: 'restorePreview', entries: entries('0123456789abcdef') }, tail: ['act', 'A20', '--preview', '--entry', '-', '--json'] },
  { op: { op: 'restoreConfirm', entries: entries('0123456789abcdef') }, tail: ['act', 'A20', '--confirm', '--manual', '--detach', '--entry', '-', '--json'] },
];

for (const { op, tail } of OPS) {
  critical(`root ${op.op} ${'ids' in op ? op.ids.join(',') : ''}: exactly -d <distro> -u root --cd / --exec <daemon> ${tail.join(' ')}`, () => {
    const request = rootRequest(TARGET, op);
    assert.ok(request !== undefined);
    assert.equal(request.file, TARGET.wsl, 'the absolute System32 launcher the client resolved');
    assert.deepEqual(request.args, [...PREFIX, ...tail]);
    assert.equal(request.timeoutMs, rootTimeoutMs(op));
  });
}

critical('S2: every root request takes WSLENV out of the environment — the Windows user\'s variables never steer the root daemon', () => {
  for (const { op } of OPS) {
    assert.deepEqual(rootRequest(TARGET, op)?.withoutEnv, ['WSLENV'], op.op);
  }
});

const FIXTURE = path.join(REPOSITORY_ROOT, 'contracts', 'requests', 'act-a20-entry-stdin.json');

/** The shared request, read where it lives — never copied. */
function fixture(): { readonly stdin: string; readonly preview: string[]; readonly confirm: string[] } {
  const body = bodyOf(JSON.parse(fs.readFileSync(FIXTURE, 'utf8')), 'act-a20-entry-stdin.json');
  const stdin = body.stdin;
  assert.equal(typeof stdin, 'string');
  return { stdin: String(stdin), preview: stringsAt(body, 'preview'), confirm: stringsAt(body, 'confirm') };
}

additional('the shared request, both ops: the argv after the binary and the stdin bytes are EXACTLY the fixture\'s — what the daemon\'s ActEntryStdinTests parse', () => {
  const shared = fixture();
  const selection = entries(...shared.stdin.split('\n').filter((line) => line.length > 0));
  const preview = rootRequest(TARGET, { op: 'restorePreview', entries: selection });
  const confirm = rootRequest(TARGET, { op: 'restoreConfirm', entries: selection });
  assert.deepEqual(preview?.args.slice(PREFIX.length), shared.preview);
  assert.deepEqual(confirm?.args.slice(PREFIX.length), shared.confirm);
  assert.equal(preview?.stdin?.toString('utf8'), shared.stdin);
  assert.equal(confirm?.stdin?.toString('utf8'), shared.stdin);
});
