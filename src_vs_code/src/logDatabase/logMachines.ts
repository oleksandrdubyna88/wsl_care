import type { JsonObject } from '../client/outcome';
import { sourceIdOf, type SourceId } from '../client/storeVerbs';
import { isJson, list } from '../panel/read';
import { THIS_WSL, type MachineKey } from '../servers/machines';

/** Which machines the log database takes runs from, and why it takes none from the others. Pure. */

export type LogKey = MachineKey | 'windows';

export interface LogMachine {
  readonly key: LogKey;
  readonly name: string;
  /** The body of its newest good `status`; `undefined` while there is none. */
  readonly status: JsonObject | undefined;
  /** Why the newest `status` failed. */
  readonly failure: string | undefined;
}

export type LogRole =
  | { readonly kind: 'collect'; readonly id: SourceId }
  /** Its newest `status` failed, or there was none yet. */
  | { readonly kind: 'silent' }
  /** A daemon before 0.11.0: it cannot export. */
  | { readonly kind: 'tooOld' }
  /** Nothing was recorded there yet. */
  | { readonly kind: 'empty' }
  /** Another name of a machine that is collected already. */
  | { readonly kind: 'same'; readonly as: string }
  /** A copied machine that still has the id of the original: its runs would be mixed with the other's. */
  | { readonly kind: 'copy'; readonly of: string };

/** A machine as the database knows it. */
export interface KnownSource {
  readonly id: SourceId;
  readonly name: string;
  readonly bootId: string | undefined;
  /** When its last complete collection ended, as the wall clock's milliseconds. */
  readonly collected: number | undefined;
}

interface Identity {
  readonly id: SourceId;
  readonly bootId: string | undefined;
}

interface Around {
  readonly earlier: readonly LogMachine[];
  readonly machines: readonly LogMachine[];
  readonly known: readonly KnownSource[];
}

function textOf(value: unknown): string | undefined {
  return typeof value === 'string' ? value : undefined;
}

function instantOf(value: unknown): number | undefined {
  const at = Date.parse(textOf(value) ?? '');

  return Number.isNaN(at) ? undefined : at;
}

/** The machines of a `store status` answer. */
export function knownSources(body: JsonObject): readonly KnownSource[] {
  return list(body.sources).filter(isJson).flatMap((source) => {
    const id = sourceIdOf(source.id);

    return id === undefined ? [] : [{ id, name: textOf(source.name) ?? '', bootId: textOf(source.bootId), collected: instantOf(source.collected) }];
  });
}

function identityOf(status: JsonObject): Identity | 'tooOld' | 'empty' {
  const { source } = status;
  if (!isJson(source)) {
    return 'tooOld';
  }
  const id = sourceIdOf(source.id);

  return id === undefined ? 'empty' : { id, bootId: textOf(source.bootId) };
}

/** Windows names no boot, and one id without two boots to compare is one machine. */
function otherBoot(one: string | undefined, other: string | undefined): boolean {
  return one !== undefined && other !== undefined && one !== other;
}

/** A distribution that did not answer yet is listed without its name. */
function isNamed({ key, name }: LogMachine, known: string): boolean {
  return name === known || (key === THIS_WSL && known.startsWith(`${name} (`));
}

function isNamedIn(known: readonly KnownSource[], machine: LogMachine, { id }: Identity): boolean {
  return known.some((source) => source.id === id && isNamed(machine, source.name));
}

/** Another machine with this id, as its newest good status told. */
function isOther(one: Identity, other: Identity): boolean {
  return one.id === other.id && otherBoot(one.bootId, other.bootId);
}

/** Whether the machine that the database knows under this id still has it, as far as it told. */
function mayHave({ status }: LogMachine, identity: Identity): boolean {
  const has = status === undefined ? identity : identityOf(status);

  return has === identity || (typeof has === 'object' && isOther(has, identity));
}

/** The machine of the list whose runs the database has under this id: this one, another one wherever it stands, or nobody. */
function ownerOf(machine: LogMachine, identity: Identity, { machines, known }: Around): LogMachine | undefined {
  const source = known.find((one) => one.id === identity.id);
  const named = source === undefined ? [] : [machine, ...machines].filter((one) => isNamed(one, source.name));

  return named.find((one) => one === machine || (source !== undefined && isOther(source, identity) && mayHave(one, identity)));
}

/** What another machine of the same id makes of this one; nothing when it is the same machine under a name that fails now. */
function twin({ bootId }: Identity, { name, failure }: LogMachine, other: Identity): LogRole | undefined {
  if (otherBoot(other.bootId, bootId)) {
    return { kind: 'copy', of: name };
  }

  return failure === undefined ? { kind: 'same', as: name } : undefined;
}

function besides(identity: Identity, machine: LogMachine): LogRole | undefined {
  const other = machine.status === undefined ? 'empty' : identityOf(machine.status);

  return typeof other === 'object' && other.id === identity.id ? twin(identity, machine, other) : undefined;
}

/** The other machines of this id. The owner stays the owner, also when its copy stands before it. */
function amongTwins(machine: LogMachine, identity: Identity, { earlier, known }: Around): LogRole {
  const owned = isNamedIn(known, machine, identity);
  const [first] = earlier.flatMap((other) => besides(identity, other) ?? []).filter(({ kind }) => !owned || kind === 'same');

  return first ?? { kind: 'collect', id: identity.id };
}

function roleOf(machine: LogMachine, status: JsonObject, around: Around): LogRole {
  const identity = identityOf(status);
  if (typeof identity === 'string') {
    return { kind: identity };
  }
  const owner = ownerOf(machine, identity, around) ?? machine;

  return owner === machine ? amongTwins(machine, identity, around) : { kind: 'copy', of: owner.name };
}

/** What each machine is for the database, in the order of the list. */
export function rolesOf(machines: readonly LogMachine[], known: readonly KnownSource[]): ReadonlyMap<LogKey, LogRole> {
  return new Map(machines.map((machine, i) => [
    machine.key, machine.status === undefined || machine.failure !== undefined ? { kind: 'silent' } : roleOf(machine, machine.status, { earlier: machines.slice(0, i), machines, known }),
  ]));
}
