import type { JsonObject } from '../client/outcome';
import { isJson, list } from '../panel/read';
import { sourceIdOf, type SourceId } from '../client/storeVerbs';

/** The daemon's `store status` as the page reads it: a machine without a right id is left out, a count that is missing is 0, a time that is missing is not known. Pure. */

export interface StoredMachine {
  readonly id: SourceId;
  readonly name: string;
  readonly runs: number;
  readonly withoutDetail: number;
  readonly conflicts: number;
  /** Times in which it may have deleted runs before they were collected. */
  readonly gaps: number;
  readonly first: number | undefined;
  readonly collected: number | undefined;
}

export interface SharingPc {
  readonly name: string;
  readonly problem: string | undefined;
  readonly machines: readonly string[];
  readonly collected: number | undefined;
}

export interface SharedFolder {
  readonly folder: string;
  readonly copied: number | undefined;
}

export interface StoreStatus {
  readonly file: string;
  readonly exists: boolean;
  readonly bytes: number;
  readonly old: readonly string[];
  readonly machines: readonly StoredMachine[];
  readonly share: SharedFolder | undefined;
  /** The other PCs of the shared database, also after the sharing ended here. */
  readonly others: readonly SharingPc[];
}

function textOf(value: unknown): string | undefined {
  return typeof value === 'string' ? value : undefined;
}

function textsOf(value: unknown): readonly string[] {
  return Array.isArray(value) ? value.filter((one) => typeof one === 'string') : [];
}

function countOf(value: unknown): number {
  return typeof value === 'number' && Number.isFinite(value) ? value : 0;
}

function instantOf(value: unknown): number | undefined {
  const at = Date.parse(textOf(value) ?? '');

  return Number.isNaN(at) ? undefined : at;
}

function machineOf(source: JsonObject): readonly StoredMachine[] {
  const id = sourceIdOf(source.id);

  return id === undefined ? [] : [{
    id, name: textOf(source.name) ?? id, runs: countOf(source.runs), withoutDetail: countOf(source.withoutDetail), conflicts: countOf(source.conflicts),
    gaps: list(source.gaps).length, first: instantOf(source.first), collected: instantOf(source.collected),
  }];
}

function newest(times: readonly (number | undefined)[]): number | undefined {
  const known = times.filter((at) => at !== undefined);

  return known.length === 0 ? undefined : Math.max(...known);
}

function pcOf(pc: JsonObject): SharingPc {
  const sources = list(pc.sources).filter(isJson);

  return {
    name: textOf(pc.name) ?? 'a PC without a name', problem: textOf(pc.problem), machines: sources.map((source) => textOf(source.name) ?? '?'), collected: newest(sources.map((source) => instantOf(source.collected))),
  };
}

function sharedFolder(share: JsonObject): SharedFolder | undefined {
  const folder = textOf(share.folder);

  return folder === undefined ? undefined : { folder, copied: instantOf(share.copied) };
}

/** Without an answer it is the status of a database that is not there. */
export function storeStatusOf(body: JsonObject = {}): StoreStatus {
  const share = isJson(body.share) ? body.share : {};

  return {
    file: textOf(body.file) ?? '', exists: body.exists === true, bytes: countOf(body.bytes), old: textsOf(body.old),
    machines: list(body.sources).filter(isJson).flatMap(machineOf),
    share: sharedFolder(share),
    others: list(share.pcs).filter(isJson).filter((pc) => pc.id !== share.pc).map(pcOf),
  };
}
