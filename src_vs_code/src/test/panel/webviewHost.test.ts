import assert from 'node:assert/strict';

import { ROW_IDS } from '../../cleanup/rowIds';
import { parsePageMessage } from '../../panel/messages';
import { panelShell } from '../../panel/panelHtml';
import { critical } from '../support/suites';

/**
 * The webview's host side: a static shell with a strict CSP, and the CLOSED set of messages the host accepts from the
 * page.
 */

const SHELL = { nonce: '0123456789abcdef0123456789abcdef', media: (file: string) => `https://file+.vscode-resource/media/${file}`, kit: (file: string) => `https://file+.vscode-resource/kit/${file}`, page: 'logs' } as const;

function cspOf(html: string): Map<string, string[]> {
  const found = /<meta http-equiv="Content-Security-Policy" content="([^"]*)">/.exec(html);
  assert.ok(found?.[1] !== undefined, 'the shell carries a CSP meta element');
  return new Map(found[1].split(';').map((d) => d.trim()).filter((d) => d.length > 0).map((d) => {
    const [name = '', ...sources] = d.split(/\s+/);
    return [name, sources];
  }));
}

critical('the CSP: default-src none; scripts and styles ONLY by this render\'s nonce; nothing else allowed', () => {
  const csp = cspOf(panelShell(SHELL));
  assert.deepEqual([...csp.keys()].sort(), ['default-src', 'script-src', 'style-src']);
  assert.deepEqual(csp.get('default-src'), ["'none'"]);
  assert.deepEqual(csp.get('script-src'), [`'nonce-${SHELL.nonce}'`]);
  assert.deepEqual(csp.get('style-src'), [`'nonce-${SHELL.nonce}'`]);
});

critical('E6.S3: every other cleanup message is dropped — an id outside the enum, a name, argv, a run id, duplicates, none, extra keys, a bad index', () => {
  const refused: unknown[] = [
    { type: 'clean', rowIds: ['A10'] }, { type: 'clean', rowIds: ['A4 --volume x'] }, { type: 'clean', rowIds: ['a4'] },
    { type: 'clean', rowIds: [] }, { type: 'clean', rowIds: ['A4', 'A4'] }, { type: 'clean', rowIds: 'A4' }, { type: 'clean' },
    { type: 'clean', rowIds: ['A4'], previewToken: 'x' }, { type: 'clean', rowIds: ['A4'], names: ['ab'.repeat(32)] },
    { type: 'cleanSelected', rowIds: [...ROW_IDS, 'A4'] }, { type: 'cleanSelected', rowIds: [7] },
    { type: 'runFullCheck', timer: true }, { type: 'stop', runId: '20000101T000000Z-1' }, { type: 'stop', index: -1 },
    { type: 'stop', index: 1.5 }, { type: 'stop', index: '0' }, { type: 'stop', index: 99 }, { type: 'stop' },
    { type: 'act', ids: ['A4'] }, { type: 'confirm' },
  ];
  for (const raw of refused) {
    assert.equal(parsePageMessage(raw), undefined, JSON.stringify(raw));
  }
});
