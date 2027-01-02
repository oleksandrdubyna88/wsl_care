import assert from 'node:assert/strict';

import { parseArchiveMessage } from '../../archivePage/archiveMessages';
import { additional } from '../support/suites';

/**
 * The CLOSED set of messages the Archive page may send the host: exact keys, exact value shapes. A month and an entry
 * are INDEXES; no id, path or name ever comes from the page.
 */

additional('an id, a path, a month name or an extra field from the page is no message — dropped before the host does anything', () => {
  const bad: readonly unknown[] = [
    { type: 'expandMonth', index: 0, generation: 1, month: '2000/01' },
    { type: 'expandMonth', month: '2000/01', generation: 1 },
    { type: 'expandMonth', agent: 'claude-code', index: 0, generation: 1 },
    { type: 'expandMonth', index: 0, generation: 1, entryId: '0123456789abcdef' },
    // E10.S2b: an id never comes from the page — not to select, not to restore
    { type: 'toggleEntry', entryId: '0123456789abcdef', generation: 1 },
    { type: 'toggleEntry', index: 0, generation: 1, entryId: '0123456789abcdef' },
    { type: 'restore', entryIds: ['0123456789abcdef'] },
    { type: 'restore', ids: '0123456789abcdef\n' },
    { type: 'clearSelection', index: 0 },
    { type: 'selectMonth', index: 0, generation: 1, month: '2000/01' },
    // an index message without the generation of the view it came from (the S2a own review's #8)
    { type: 'expandMonth', index: 0 },
    { type: 'toggleEntry', index: 0 },
    { type: 'selectMonth', index: 0 },
    { type: 'toggleEntry', index: 0, generation: -1 },
    { type: 'toggleEntry', index: 0, generation: '1' },
    { type: 'toggleEntry', index: 0, generation: 1.5 },
    { type: 'side' },
    { type: 'side', side: 'Ubuntu' },
    { type: 'side', side: 'windows', path: 'C:\\x' },
    { type: 'showPaths', key: 'projects/p/s1.jsonl' },
    { type: 'refresh', argv: ['archive', 'list', '--restorable'] },
    { type: 'ready', extra: true },
    // indexes that cannot name a month of a list
    { type: 'expandMonth', index: -1, generation: 1 },
    { type: 'expandMonth', index: 1.5, generation: 1 },
    { type: 'expandMonth', index: '0', generation: 1 },
    { type: 'expandMonth', index: Number.NaN, generation: 1 },
    { type: 'collapseMonth', index: Number.POSITIVE_INFINITY, generation: 1 },
    { type: 'toggleEntry', index: -1, generation: 1 },
    { type: 'expandMonth' },
    { type: 'rendered', blocks: -1 },
    // types outside the set, and prototype names
    { type: 'restoreAll' },
    { type: 'selectAll' },
    { type: 'today' },
    { type: 'constructor' },
    { type: '__proto__' },
    { type: 'toString' },
    { type: 'hasOwnProperty', index: 0 },
    'refresh',
    null,
    undefined,
    [],
    [{ type: 'refresh' }],
  ];
  for (const message of bad) {
    assert.equal(parseArchiveMessage(message), undefined, JSON.stringify(message));
  }
});
