import type { JsonObject } from '../client/outcome';
import { shownKeyOf, type ShownKey, type TickedId } from './rootIds';
import type { RootFailure, ShownFile, ShownImage, ShownVolume, TickList } from './rootOutcome';

/**
 * The lists of A26 (images) and A27 (files of volumes) that a person ticks, read as untrusted input. One entry that can not be read, or one
 * without its key in `shown`, refuses the whole list: what is offered must be exactly what a confirm can name.
 */

const NONE: TickList = { images: [], files: [], volumes: [], truncated: false };

function isObject(value: unknown): value is JsonObject {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function isText(value: unknown): value is string {
  return typeof value === 'string';
}

function isBytes(value: unknown): value is number {
  return typeof value === 'number' && Number.isSafeInteger(value) && value >= 0;
}

function isDate(value: unknown): value is string {
  return isText(value) && Number.isFinite(Date.parse(value));
}

/** The fields of an entry, or `undefined` when one of them is not what it must be. */
function fields<T>(raw: unknown, checks: { readonly [K in keyof T]: (value: unknown) => boolean }): T | undefined {
  const names = Object.keys(checks) as (keyof T & string)[];

  return isObject(raw) && names.every((name) => checks[name](raw[name])) ? (Object.fromEntries(names.map((name) => [name, raw[name]])) as T) : undefined;
}

const isKey = (value: unknown): value is ShownKey => shownKeyOf(value) !== undefined;

function imageOf(raw: unknown): ShownImage | undefined {
  return fields<ShownImage>(raw, { key: isKey, name: isText, bytes: isBytes, lastKnownUse: isDate, watched: (value) => typeof value === 'boolean' });
}

function fileOf(raw: unknown): ShownFile | undefined {
  return fields<ShownFile>(raw, { key: isKey, volume: isText, path: isText, bytes: isBytes, lastRecordedRead: isDate });
}

/** A word that this version does not know is no "known". */
function volumeOf(raw: unknown): ShownVolume | undefined {
  const read = fields<{ name: string; reads: string; warning: string }>(raw, { name: isText, reads: isText, warning: isText });

  return read === undefined ? undefined : { name: read.name, known: read.reads === 'known', warning: read.warning };
}

/** Every entry, or `undefined` when one can not be read. */
function all<T>(raw: unknown, of: (value: unknown) => T | undefined): readonly T[] | undefined {
  const read = Array.isArray(raw) ? raw.map(of) : [undefined];

  return read.includes(undefined) ? undefined : (read as T[]);
}

function imagesOf(raw: JsonObject): TickList | undefined {
  const images = all(raw.images, imageOf);

  return images === undefined ? undefined : { ...NONE, images, truncated: raw.truncated === true };
}

function filesOf(raw: JsonObject): TickList | undefined {
  const [files, volumes] = [all(raw.files, fileOf), all(raw.volumes, volumeOf)];
  if (files === undefined || volumes === undefined) {
    return undefined;
  }
  const named = new Set(volumes.map(({ name }) => name));

  return files.every(({ volume }) => named.has(volume)) ? { ...NONE, files, volumes, truncated: raw.truncated === true } : undefined;
}

const LISTS: { readonly [K in TickedId]: { readonly field: string; readonly of: (raw: JsonObject) => TickList | undefined } } = {
  A26: { field: 'images', of: imagesOf },
  A27: { field: 'volumeFiles', of: filesOf },
};

export function keysOf({ images, files }: TickList): readonly ShownKey[] {
  return [...images, ...files].map(({ key }) => key);
}

function sameKeys(shown: unknown, keys: readonly ShownKey[]): boolean {
  return Array.isArray(shown) && shown.length === keys.length && new Set(keys).size === keys.length && keys.every((key, i) => shown[i] === key);
}

const INVALID: RootFailure = { kind: 'shownListInvalid', reason: 'its list of what may go could not be read, or it is not the list that a confirm can name' };

/** What may be ticked; `undefined` when the preview names nothing (it was refused, or there is nothing). */
export function tickList(id: TickedId, action: JsonObject | undefined, cap: number): TickList | undefined | RootFailure {
  const raw = action?.[LISTS[id].field];

  return isObject(raw) ? whole(LISTS[id].of(raw), action?.shown, cap) : undefined;
}

function whole(list: TickList | undefined, shown: unknown, cap: number): TickList | RootFailure {
  return list !== undefined && keysOf(list).length <= cap && sameKeys(shown, keysOf(list)) ? list : INVALID;
}

/** The ticked keys as a confirm may carry them: some, each once, and each out of the list that was shown. */
export function tickedOf(list: TickList | undefined, ticked: readonly string[]): readonly ShownKey[] | RootFailure {
  const offered = list === undefined ? [] : keysOf(list).filter((key) => ticked.includes(key));

  return offered.length > 0 && offered.length === ticked.length ? offered : { kind: 'shownListInvalid', reason: 'what was ticked is not in the list that was shown, or nothing was ticked' };
}
