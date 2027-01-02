import { sourceIdOf, type SourceId } from '../client/storeVerbs';
import type { CollectorView, MachineLog } from '../logDatabase/collector';
import type { LogKey, LogMachine } from '../logDatabase/logMachines';
import { storeStatusOf, type SharedMachine, type SharingPc, type StoredMachine } from '../logDatabase/storeStatus';
import { isJson } from '../panel/read';
import { THIS_WSL, WINDOWS_KEY } from '../servers/machines';

/** Which runs of the log database (#285) belong to which machine of the Logs page, and the machines that only the database has. Pure. */

export interface Recorded {
  readonly id: SourceId;
  /** Its runs are in the shared database, because another PC collects it. */
  readonly shared: boolean;
  readonly name: string;
  /** Windows itself, and not a distribution or a server. */
  readonly windows: boolean;
  /** When its last complete collection ended, and its oldest run, as the wall clock's milliseconds. Of a machine of another PC only the start of the collection is known. */
  readonly collected: number | undefined;
  readonly first: number | undefined;
  /** Runs that came with two different records. */
  readonly conflicts: number;
  /** Found by the name alone: the machine did not say yet who it is. */
  readonly byName: boolean;
}

function sourceOf({ id, name, windows, since, collected }: SharedMachine): Recorded {
  return { id, name, windows, collected, shared: false, first: since, conflicts: 0, byName: false };
}

function ownSources(machines: readonly StoredMachine[]): readonly Recorded[] {
  return machines.map((machine) => ({ ...sourceOf(machine), first: machine.first, conflicts: machine.conflicts }));
}

function newestFirst(one: Recorded, other: Recorded): number {
  return (other.collected ?? 0) - (one.collected ?? 0);
}

/** A distribution that did not answer yet is listed without its name. */
function isNamed({ key, name }: LogMachine, recorded: string): boolean {
  return recorded === name || (key === THIS_WSL && recorded.startsWith(`${name} (`));
}

/** Windows is known by its side, because a server can have that name too. */
function hasName({ machine }: MachineLog, { name, windows }: Recorded): boolean {
  return machine.key === WINDOWS_KEY ? windows : !windows && isNamed(machine, name);
}

interface Link {
  readonly log: MachineLog;
  readonly source: Recorded | undefined;
}

/** By the id that the machine told. A copied machine has the id of another one, and those runs are not its own. */
function byId(log: MachineLog, sources: readonly Recorded[]): Link {
  const { status } = log.machine;
  const id = log.role.kind !== 'copy' && isJson(status?.source) ? sourceIdOf(status.source.id) : undefined;

  return { log, source: sources.find((source) => source.id === id) };
}

/** Windows that was set up again has a new id. While it does not tell it, nobody knows which of two is the one of now. */
function candidates({ log }: Link, free: readonly Recorded[]): readonly Recorded[] {
  const named = free.filter((one) => hasName(log, one));

  return log.machine.key === WINDOWS_KEY && named.length > 1 ? [] : named;
}

/** By the name, while a machine did not tell its id. Two that did not and have one name: nobody knows whose runs those are. */
function byName(link: Link, silent: readonly Link[], free: readonly Recorded[]): Link {
  const source = candidates(link, free).find((one) => silent.filter(({ log }) => hasName(log, one)).length === 1);

  return source === undefined ? link : { ...link, source: { ...source, byName: true } };
}

/** Each listed machine with its runs; Windows is one of them. */
function links({ machines, database }: CollectorView): readonly Link[] {
  const sources = ownSources(storeStatusOf(database).machines);
  const told = machines.map((log) => byId(log, sources));
  const free = sources.filter((source) => !told.some((link) => link.source === source)).sort(newestFirst);
  const silent = told.filter(({ log }) => log.machine.status === undefined);

  return told.map((link) => (silent.includes(link) ? byName(link, silent, free) : link));
}

/** The collected runs of a listed machine. */
export function recordedOf(key: LogKey, view: CollectorView): Recorded | undefined {
  return links(view).find(({ log }) => log.machine.key === key)?.source;
}

/** The listed machine whose runs the database has under this id. */
export function listedFor(id: SourceId, view: CollectorView): LogKey | undefined {
  return links(view).find(({ source }) => source?.id === id)?.log.machine.key;
}

/** The shared database has the runs of a machine from every PC that collected it, so the one that began first says how far back they go. */
function firstOf(id: SourceId, sources: readonly Recorded[]): number | undefined {
  const known = sources.filter((source) => source.id === id).flatMap(({ first }) => first ?? []);

  return known.length === 0 ? undefined : Math.min(...known);
}

/** The machines of the other PCs; one that several of them collect is named after the PC that reads well and collected it last. */
function sharedSources(others: readonly SharingPc[]): readonly Recorded[] {
  const all = others.flatMap(({ name, problem, machines }) => machines.map((machine) => ({
    damaged: problem === undefined ? 0 : 1, source: { ...sourceOf(machine), shared: true, name: `${machine.name} (${name})` },
  }))).sort((a, b) => a.damaged - b.damaged || newestFirst(a.source, b.source));

  const sources = all.map(({ source }) => source);

  // The last one of an id stays in a Map, so the best goes in last.
  return [...new Map([...sources].reverse().map((source) => [source.id, { ...source, first: firstOf(source.id, sources) }])).values()].sort((a, b) => a.name.localeCompare(b.name));
}

/** What only the database has: machines that left the setting, a former id of Windows, and the machines of other PCs that this PC has no runs of. */
export function onlyRecorded(view: CollectorView): readonly Recorded[] {
  const { machines, others } = storeStatusOf(view.database);
  const own = ownSources(machines);
  const ownIds = new Set(own.map(({ id }) => id));
  const listed = new Set(links(view).map(({ source }) => source?.id));

  return [...own.filter(({ id }) => !listed.has(id)), ...sharedSources(others).filter(({ id }) => !ownIds.has(id))];
}
