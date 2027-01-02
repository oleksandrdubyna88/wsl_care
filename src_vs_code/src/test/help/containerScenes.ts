import type { LookRequest } from '../../cleanup/lookAndClean';
import { answerOf, tickedFirst, type PickList } from '../../cleanup/pickList';
import { tickedParts, wholeList, wslcModal } from '../../cleanup/wslcParts';
import { wslcView, type WslcFacts, type WslcView } from '../../cleanup/wslcView';
import { shownKeyOf } from '../../root/rootIds';
import type { HeldPreview, PreviewedAction, TickList } from '../../root/rootOutcome';
import { escaped, question } from './stage';

/** The cleanups of WSL containers on the Settings page, with invented containers, images and volumes. */

const GB = 1e9;
const key = (n: number) => shownKeyOf(String(n).repeat(64)) ?? (() => { throw new Error(String(n)); })();
const at = (day: string): string => `${day}T09:00:00+00:00`;

function held(id: 'A25' | 'A26' | 'A27', action: Partial<PreviewedAction>, ticks?: Partial<TickList>): HeldPreview {
  return {
    target: { kind: 'default' }, distro: 'Ubuntu', ids: [id], a4: undefined, takenAtMs: 0, productVersion: undefined,
    actions: [{ id, status: 'previewed', items: (action.details ?? []).map(({ name }) => name), available: true, count: 2, bytes: undefined, reason: '', what: '', basis: '', details: [], ...action }],
    ...(ticks === undefined ? {} : { ticks: { images: [], files: [], volumes: [], truncated: false, ...ticks } }),
  };
}

const PARTS = [
  { id: 'A25', held: held('A25', { details: [{ name: 'shop-old', bytes: undefined, note: 'last used 2026-11-02' }, { name: 'mail-trial', bytes: undefined, note: 'last used 2026-10-20' }] }) },
  { id: 'A26', held: held('A26', {}, { images: [
    { key: key(1), name: 'example/trainer:2', bytes: 11.4 * GB, lastKnownUse: at('2026-10-12'), watched: true },
    { key: key(2), name: 'example/search:1', bytes: 3.1 * GB, lastKnownUse: at('2026-11-20'), watched: false },
  ] }) },
  { id: 'A27', held: held('A27', {}, {
    volumes: [{ name: 'models', known: true, warning: '' }, { name: 'cache', known: false, warning: 'A container opened volume cache read-only on 2026-12-01. Files that were read then kept their old dates. Delete only files that you know you do not need.' }],
    files: [
      { key: key(3), volume: 'models', path: 'hub/old-model/weights.bin', bytes: 24.6 * GB, lastRecordedRead: at('2026-09-30') },
      { key: key(4), volume: 'models', path: 'hub/trial/weights.bin', bytes: 9.8 * GB, lastRecordedRead: at('2026-10-08') },
      { key: key(5), volume: 'cache', path: 'packages/big.tar', bytes: 2.2 * GB, lastRecordedRead: at('2026-11-01') },
    ],
  }) },
] as const;

const REQUEST: LookRequest = { shown: {}, distro: 'Ubuntu', target: { kind: 'default' } };
const LIST = wholeList(PARTS);

/** What stands below the settings of WSL containers. */
export function containers(facts: Partial<WslcFacts> = {}): WslcView {
  const idle = { kind: 'idle' } as const;

  return wslcView({ distro: 'Ubuntu', looks: { A25: idle, A26: idle, A27: idle }, all: idle, running: undefined, entries: [], blocked: '', lasts: {}, now: Date.parse('2027-01-15T11:10:00Z'), ...facts });
}

/** VS Code's list, drawn here: the page does not draw it. */
function drawn(list: PickList): string {
  const ticked = tickedFirst(list);
  const box = (id: string): string => `<span style="display:inline-block;width:12px;height:12px;border:1px solid #888;margin-right:8px;text-align:center;line-height:12px;font-size:11px;${ticked.has(id) ? 'background:#0e639c;color:#fff' : ''}">${ticked.has(id) ? '✓' : ''}</span>`;
  const rows = list.rows.map((row) => {
    if (row.kind === 'heading') {
      return `<div style="border-top:1px solid #444;color:#9d9d9d;font-size:11px;padding:4px 8px 0">${escaped(row.label)}</div>`;
    }
    const beside = row.kind === 'line' ? `<span style="color:#9d9d9d;margin-left:8px">${escaped(row.description)}</span>` : '';
    const below = row.detail === undefined ? '' : `<div style="color:#9d9d9d;font-size:11px;margin-left:22px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis">${escaped(row.detail)}</div>`;

    return `<div style="padding:2px 8px">${box(row.id)}${escaped(row.label)}${beside}${below}</div>`;
  });

  return `<div style="background:#222226;color:#ccc;border:1px solid #454545;border-radius:6px;padding:8px;width:700px;margin:0 auto;font-size:13px"><div style="text-align:center;padding:2px 0 6px">${escaped(list.title)}</div><div style="border:1px solid #0e639c;color:#9d9d9d;padding:3px 6px;margin-bottom:6px">${escaped(list.placeholder)}</div>${rows.join('')}</div>`;
}

export function listOfContainers(): string {
  return drawn(LIST);
}

/** The question after the list. */
export function askedContainers(): string {
  const { message, detail, confirm } = wslcModal(tickedParts(PARTS, answerOf(LIST, tickedFirst(LIST))), REQUEST);

  return question(message, detail, [confirm, 'Cancel']);
}
