import type { JsonObject } from '../client/outcome';
import { sourceIdOf, type SourceId } from '../client/storeVerbs';
import type { CollectorView, MachineLog } from '../logDatabase/collector';
import { isJson, list, num, text, type Json } from '../panel/read';
import { machineKeyOf, THIS_WSL, type MachineKey } from '../servers/machines';

/** Which runs of the log database (#285) belong to which machine of the Logs page, and the machines that only the database has. Pure. */

/** A machine that only the database has: of this PC's own, or of the shared one of several PCs. */
export type RecordKey = `log:${string}` | `shared:${string}`;

export interface Recorded {
  readonly id: SourceId;
  /** Its runs are in the shared database, because another PC collects it. */
  readonly shared: boolean;
  readonly name: string;
  /** When its last complete collection ended, and its oldest run, as the wall clock's milliseconds. */
  readonly collected: number | undefined;
  readonly first: number | undefined;
  /** Runs that came with two different records. */
  readonly conflicts: number;
  /** Found by the name alone: the machine did not say yet who it is. */
  readonly byName: boolean;
}

interface Source extends Recorded {
  readonly windows: boolean;
}

/** The key as a page may send it. Whether there is such a machine is the host's question. */
export function recordKeyOf(value: unknown): RecordKey | undefined {
  const id = typeof value === 'string' ? /^(?:log|shared):(.*)$/.exec(value)?.[1] : undefined;

  return sourceIdOf(id) === undefined ? undefined : (value as RecordKey);
}

export function recordKey({ id, shared }: Pick<Recorded, 'id' | 'shared'>): RecordKey {
  return shared ? `shared:${id}` : `log:${id}`;
}

function instant(value: Json, key: string): number | undefined {
  const at = Date.parse(text(value, key, ''));

  return Number.isNaN(at) ? undefined : at;
}

function sourceOf(source: Json, shared: boolean): Source | undefined {
  const id = sourceIdOf(source.id);

  return id === undefined ? undefined : {
    id, shared, name: text(source, 'name'), collected: instant(source, 'collected'), first: instant(source, 'first'), conflicts: num(source, 'conflicts') ?? 0, byName: false, windows: text(source, 'side', '') === 'windows',
  };
}

function ownSources(body: JsonObject | undefined): readonly Source[] {
  return list(body, 'sources').flatMap((source) => sourceOf(source, false) ?? []);
}

function newestFirst(one: Source, other: Source): number {
  return (other.collected ?? 0) - (one.collected ?? 0);
}

/** A distribution that did not answer yet is listed without its name. */
function hasName({ machine }: MachineLog, { name, windows }: Source): boolean {
  return !windows && (name === machine.name || (machine.key === THIS_WSL && name.startsWith(`${machine.name} (`)));
}

interface Link {
  readonly log: MachineLog;
  readonly source: Source | undefined;
}

/** By the id that the machine told. A copied machine has the id of another one, and those runs are not its own. */
function byId(log: MachineLog, sources: readonly Source[]): Link {
  const { status } = log.machine;
  const id = log.role.kind !== 'copy' && isJson(status?.source) ? sourceIdOf(status.source.id) : undefined;

  return { log, source: sources.find((source) => source.id === id) };
}

/** Each listed machine with its runs. Windows is no button of its own there, so it is not among them. */
function links({ machines, database }: CollectorView): readonly Link[] {
  const sources = ownSources(database);
  const told = machines.filter(({ machine }) => machineKeyOf(machine.key) !== undefined).map((log) => byId(log, sources));
  const free = sources.filter((source) => !told.some((link) => link.source === source)).sort(newestFirst);

  return told.map((link) => {
    const named = link.log.machine.status === undefined ? free.find((source) => hasName(link.log, source)) : undefined;

    return named === undefined ? link : { ...link, source: { ...named, byName: true } };
  });
}

/** The collected runs of a listed machine. */
export function recordedOf(key: MachineKey, view: CollectorView): Recorded | undefined {
  return links(view).find(({ log }) => log.machine.key === key)?.source;
}

/** The listed machine whose runs the database has under this id. */
export function listedFor(id: SourceId, view: CollectorView): MachineKey | undefined {
  return machineKeyOf(links(view).find(({ source }) => source?.id === id)?.log.machine.key);
}

/** The machines of the other PCs; one that several of them collect is named after the PC that reads well and collected it last. */
function sharedSources(body: JsonObject | undefined): readonly Source[] {
  const share = isJson(body?.share) ? body.share : {};
  const others = list(share, 'pcs').filter((pc) => text(pc, 'id', '') !== text(share, 'pc', ''));
  const good = (pc: Json): number => (text(pc, 'problem', '') === '' ? 0 : 1);
  const all = others.flatMap((pc) => list(pc, 'sources').flatMap((raw) => {
    const source = sourceOf(raw, true);

    return source === undefined ? [] : [{ rank: good(pc), source: { ...source, name: `${source.name} (${text(pc, 'name')})` } }];
  })).sort((a, b) => a.rank - b.rank || newestFirst(a.source, b.source));

  return all.map(({ source }) => source).filter((source, i, sources) => sources.findIndex(({ id }) => id === source.id) === i).sort((a, b) => a.name.localeCompare(b.name));
}

/** What only the database has: Windows, machines that left the setting, and the machines of other PCs that this PC has no runs of. */
export function onlyRecorded(view: CollectorView): readonly Recorded[] {
  const own = ownSources(view.database);
  const listed = new Set(links(view).map(({ source }) => source?.id));

  return [...own.filter(({ id }) => !listed.has(id)), ...sharedSources(view.database).filter(({ id }) => !own.some((source) => source.id === id))];
}
