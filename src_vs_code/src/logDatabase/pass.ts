import { checkedBody } from '../client/handshake';
import type { JsonObject } from '../client/outcome';
import type { Exported } from '../client/runExport';
import { sourceIdOf, type SourceId } from '../client/storeVerbs';
import { isJson } from '../panel/read';
import type { StoreClient, StoreFailure } from './storeClient';

/**
 * One pass over one machine: page by page from the machine into the log database, until the machine has no more. A pass that is cut
 * loses nothing: each page that was stored stays, and the next pass asks for the rest.
 */

export interface PassParts {
  readonly id: SourceId;
  readonly name: string;
  readonly exportRuns: (request: Buffer) => Promise<Exported>;
  readonly store: Pick<StoreClient, 'request' | 'add'>;
}

/** Far more than 90 days of runs have: a machine that always has more must not keep the others waiting. */
const MAX_PAGES = 200;

/** A failure of this machine alone. */
function refused(reason: string): StoreFailure {
  return { kind: 'refused', reason };
}

/** Whose runs a page holds; `undefined` also for one that is no page. */
function ownerOf(page: Buffer): SourceId | undefined {
  const checked = checkedBody(page.toString('utf8'));

  return 'body' in checked && isJson(checked.body.source) ? sourceIdOf(checked.body.source.id) : undefined;
}

type Next = { readonly request: JsonObject | undefined } | StoreFailure;

async function stored({ name, store }: PassParts, page: Buffer): Promise<Next> {
  const added = await store.add(page, name);

  return 'body' in added ? { request: isJson(added.body.next) ? added.body.next : undefined } : added;
}

async function onePage(parts: PassParts, request: JsonObject): Promise<Next> {
  const exported = await parts.exportRuns(Buffer.from(JSON.stringify(request), 'utf8'));
  if (!('page' in exported)) {
    return refused(exported.reason);
  }

  // The request left out what the database has under the asked id, so the page is not whole for another one.
  return ownerOf(exported.page) === parts.id ? stored(parts, exported.page) : refused('its answer is not about the machine that was asked: its id changed since its last status');
}

async function pagesFrom(parts: PassParts, request: JsonObject, left: number): Promise<StoreFailure | undefined> {
  if (left === 0) {
    return refused(`it still had more after ${MAX_PAGES} pages`);
  }
  const next = await onePage(parts, request);
  if ('reason' in next) {
    return next;
  }

  return next.request === undefined ? undefined : pagesFrom(parts, next.request, left - 1);
}

/** Why the pass failed, or `undefined` when the machine has no more. */
export async function collectOne(parts: PassParts): Promise<StoreFailure | undefined> {
  const first = await parts.store.request(parts.id).catch((error: unknown): StoreFailure => refused(String(error)));

  return 'body' in first ? pagesFrom(parts, first.body, MAX_PAGES).catch((error: unknown) => refused(`it ended with a defect: ${String(error)}`)) : first;
}
