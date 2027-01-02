import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

import { ceilingMs, type HostCall } from '../client/ceilings';
import { previewWorstCaseS, worstCasesOf } from '../client/worstCases';
import { FALLBACK_LIMITS, LIMIT_FIELDS, type DaemonLimits } from '../shared/daemonLimits';
import { ROW_IDS } from '../cleanup/rowIds';
import { DEFAULT_NUMBERS, NUMBER_NAMES, NUMBER_SETTINGS, type Numbers } from '../settings/numbers';
import { REPOSITORY_ROOT } from './support/paths';
import { additional } from './support/suites';

/**
 * Every host ceiling is STRICTLY above the daemon's own worst case for its call (`client/worstCases.ts`), with the
 * defaults AND with every setting at its minimum.
 */

const MINIMUMS = Object.fromEntries(NUMBER_NAMES.map((name) => [name, NUMBER_SETTINGS[name].minimum])) as Numbers;

/** Every non-empty selection of the cleanup rows — and A13 alone, *Archive now*'s preview (E10.S1b: no row carries A13). */
function selections(): string[][] {
  const all: string[][] = [];
  for (let mask = 1; mask < 1 << ROW_IDS.length; mask += 1) {
    all.push(ROW_IDS.filter((_id, i) => (mask & (1 << i)) !== 0));
  }
  all.push(['A13'], ['A24']);
  return all;
}

/** Every limit at its contract maximum — the dearest daemon a setting must still sit above. */
/** Every published limit at its CONTRACT maximum (contracts/status-limits.json, mirrored by LIMIT_FIELDS). */
const MAX_LIMITS: DaemonLimits = LIMIT_FIELDS.reduce<DaemonLimits>((limits, field) => ({ ...limits, [field.into]: field.max * field.scale }), FALLBACK_LIMITS);

additional('a look for old build folders may take the longest time that its setting allows, and the grace of the daemon after it', () => {
  const { max } = (JSON.parse(readFileSync(join(REPOSITORY_ROOT, 'contracts', 'config-keys.json'), 'utf8')) as { keys: readonly { name: string; max: number }[] }).keys.find(({ name }) => name === 'buildOutput.scanMaxSeconds') ?? assert.fail();
  assert.ok(ceilingMs(MINIMUMS, { call: 'rootPreview', ids: ['A24'] }) > (max + 60) * 1000);
});

additional('a look at WSL containers may take the longest time of its questions, and at their files the time of a list too', () => {
  const { keys } = JSON.parse(readFileSync(join(REPOSITORY_ROOT, 'contracts', 'config-keys.json'), 'utf8')) as { keys: readonly { name: string; max: number }[] };
  const [question, files] = ['questionTimeoutSeconds', 'listTimeoutSeconds'].map((key) => (keys.find(({ name }) => name === `wslContainers.${key}`) ?? assert.fail()).max) as [number, number];
  for (const id of ['A25', 'A26'] as const) {
    assert.ok(ceilingMs(MINIMUMS, { call: 'rootPreview', ids: [id] }) > (question + 60) * 1000);
  }
  assert.ok(ceilingMs(MINIMUMS, { call: 'rootPreview', ids: ['A27'] }) > (question + files + 120) * 1000);
});

for (const [name, numbers] of [['the defaults', DEFAULT_NUMBERS], ['every setting at its minimum', MINIMUMS]] as const) {
  additional(`#17: with every published limit at its MAXIMUM, each ceiling is still strictly above the daemon's worst case — ${name}`, () => {
    const dear = worstCasesOf(MAX_LIMITS);
    const fixed: readonly [HostCall, number][] = [
      [{ call: 'status' }, dear.status], [{ call: 'windowsStatus' }, dear.windowsStatus], [{ call: 'version' }, dear.version], [{ call: 'rootCheck' }, dear.version], [{ call: 'doctor' }, dear.doctor],
      [{ call: 'preview' }, dear.preview], [{ call: 'runRead' }, dear.runRead], [{ call: 'detach' }, dear.detach], [{ call: 'stop' }, dear.stop],
    ];
    for (const [call, worstS] of fixed) {
      assert.ok(ceilingMs(numbers, call, MAX_LIMITS) > worstS * 1000, `${call.call}: ${ceilingMs(numbers, call, MAX_LIMITS)} ms against ${worstS} s`);
    }
    for (const ids of selections()) {
      assert.ok(ceilingMs(numbers, { call: 'rootPreview', ids }, MAX_LIMITS) > previewWorstCaseS(ids, MAX_LIMITS) * 1000, ids.join(','));
    }
  });
}
