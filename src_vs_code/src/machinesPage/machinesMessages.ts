import { machineKeyOf, type MachineKey } from '../servers/machines';

/** The closed set of messages that the Machines page may send. It names a machine by its key and nothing else. */

export type MachinesMessage =
  | { readonly type: 'ready' | 'checkAll' | 'installAll' | 'installChosen' | 'add' }
  | { readonly type: 'check' | 'install' | 'choose'; readonly key: MachineKey };

const BARE: ReadonlySet<unknown> = new Set(['ready', 'checkAll', 'installAll', 'installChosen', 'add']);
const KEYED: ReadonlySet<unknown> = new Set(['check', 'install', 'choose']);

function fits(type: unknown, fields: number, key: MachineKey | undefined): boolean {
  return BARE.has(type) ? fields === 1 : KEYED.has(type) && fields === 2 && key !== undefined;
}

/** The message, or `undefined` for anything else, which starts nothing. */
export function parseMachinesMessage(raw: unknown): MachinesMessage | undefined {
  const { type, key } = Object(raw) as { readonly type?: unknown; readonly key?: unknown };

  return fits(type, Object.keys(Object(raw) as object).length, machineKeyOf(key)) ? (raw as MachinesMessage) : undefined;
}
