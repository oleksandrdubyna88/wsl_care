import assert from 'node:assert/strict';
import { test } from 'node:test';

import { FIELD_MAP, isArriving, SECTIONS } from '../../panel/fieldMap';

test('the field map is well-formed: unique ids, known sections, every section has a row, each arriving row names its epic and why', () => {
  const ids = FIELD_MAP.map((r) => r.id);
  assert.equal(new Set(ids).size, ids.length, 'ids are unique');
  for (const row of FIELD_MAP) {
    assert.ok(SECTIONS.some((s) => s.id === row.section), row.id);
  }
  for (const section of SECTIONS) {
    assert.ok(FIELD_MAP.some((r) => r.section === section.id), `${section.id} has no row`);
  }
  for (const row of FIELD_MAP.filter(isArriving)) {
    assert.match(row.arrives, /^E\d+$/, row.id);
    assert.ok(row.why.length > 0, row.id);
  }
});

test('the Windows volumes row (E19.S1) reads the disk.volumeFree verdict of status, and no "C: free" row arrives any more', () => {
  const row = FIELD_MAP.find((r) => r.id === 'disk.volumes');
  assert.deepEqual(row, { section: 'disk', id: 'disk.volumes', label: 'Windows volumes: worst free', verb: 'status', path: 'verdicts[id=disk.volumeFree]', kind: 'verdict' });
  assert.equal(FIELD_MAP.some((r) => r.id === 'disk.hostC'), false);
});
