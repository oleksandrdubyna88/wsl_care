import type { JsonObject } from '../client/outcome';
import { isJson, list } from '../panel/read';
import { sourceIdOf, type SourceId } from '../client/storeVerbs';

/** The daemon's `store status` as the page reads it: a machine without a right id is left out, a count that is missing is 0, a time that is missing is not known. Pure. */

export interface StoredMachine {
  readonly id: SourceId;
  readonly name: string;
  /** Windows itself, and not a distribution or a server. */
  readonly windows: boolean;
  readonly runs: number;
  readonly withoutDetail: number;
  readonly conflicts: number;
  /** Times in which it may have deleted runs before they were collected. */
  readonly gaps: number;
  readonly first: number | undefined;
  /** From when on its runs were collected. */
  readonly since: number | undefined;
  readonly collected: number | undefined;
}

/** A machine as the shared folder lists it. Its counts are not told there. */
export type SharedMachine = Pick<StoredMachine, 'id' | 'name' | 'windows' | 'since' | 'collected'>;

export interface SharingPc {
  readonly name: string;
  readonly problem: string | undefined;
  readonly machines: readonly SharedMachine[];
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
    id, name: textOf(source.name) ?? id, windows: source.side === 'windows', runs: countOf(source.runs), withoutDetail: countOf(source.withoutDetail), conflicts: countOf(source.conflicts),
    gaps: list(source.gaps).length, first: instantOf(source.first), since: instantOf(source.since), collected: instantOf(source.collected),
  }];
}

function newest(times: readonly (number | undefined)[]): number | undefined {
  const known = times.filter((at) => at !== undefined);

  return known.length === 0 ? undefined : Math.max(...known);
}

function pcOf(pc: JsonObject): SharingPc {
  const machines = list(pc.sources).filter(isJson).flatMap(machineOf);

  return {
    name: textOf(pc.name) ?? 'a PC without a name', problem: textOf(pc.problem), machines, collected: newest(machines.map(({ collected }) => collected)),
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
