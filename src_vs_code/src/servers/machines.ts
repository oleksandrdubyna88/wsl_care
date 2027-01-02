import type { Answer, StatusAnswer, VerbOutcome } from '../client/outcome';
import { sourceIdOf, type SourceId } from '../client/storeVerbs';
import { failureText } from '../failureText';
import type { ViewLevel } from '../panel/view';
import { age } from '../panel/format';
import type { Snapshot } from '../state/outcomeStore';
import { newestVolumes, withNewest } from '../volumes/newestVolumes';
import type { ServerState } from './serversHost';
import { figures, levelOf, WORDS } from './serversView';

/**
 * The machines that the side panel and the Logs page switch between: this WSL, then each server. A page names one by
 * its KEY, never by its position: the list can change while a page still shows the old one. Pure.
 */

export const THIS_WSL = 'wsl';

export type MachineKey = typeof THIS_WSL | `ssh:${string}`;

export interface Machine {
  readonly key: MachineKey;
  readonly name: string;
  readonly level: ViewLevel;
  /** "warning · RAM 41% · swap 0.0G · disk 70.8 % · 2 min ago", or why there is no reading. */
  readonly line: string;
}

const KEY = /^(?:wsl|ssh:[A-Za-z0-9][A-Za-z0-9._-]{0,63})$/;

/** A key as a page may send it. Whether a machine has that key is the host's question. */
export function machineKeyOf(value: unknown): MachineKey | undefined {
  return typeof value === 'string' && KEY.test(value) ? (value as MachineKey) : undefined;
}

/** A machine that only the log database has: of this PC's own, or of the shared one of several PCs. */
export type RecordKey = `log:${string}` | `shared:${string}`;

/** As `machineKeyOf`, for those. */
export function recordKeyOf(value: unknown): RecordKey | undefined {
  const id = typeof value === 'string' ? /^(?:log|shared):(.*)$/.exec(value)?.[1] : undefined;

  return sourceIdOf(id) === undefined ? undefined : (value as RecordKey);
}

export function recordKey({ id, shared }: { readonly id: SourceId; readonly shared: boolean }): RecordKey {
  return shared ? `shared:${id}` : `log:${id}`;
}

export function serverKey(alias: string): MachineKey {
  return `ssh:${alias}`;
}

function read(answer: StatusAnswer, level: ViewLevel): string {
  return `${WORDS[level]} · ${figures(answer)}`;
}

const WSL_NAME = 'This WSL';

function silentWsl(status: Exclude<VerbOutcome, { kind: 'answered' }> | undefined): Pick<Machine, 'level' | 'line'> {
  return status === undefined ? { level: 'none', line: 'checking…' } : { level: 'unknown', line: failureText(status).label };
}

function spokenWsl(answer: Answer, snapshot: Snapshot): Pick<Machine, 'level' | 'line'> {
  if (answer.verb !== 'status') {
    return { level: 'unknown', line: 'the answer is not a status' };
  }
  const level = levelOf(withNewest(answer.verdicts ?? [], newestVolumes(snapshot)?.verdict));

  return { level, line: read(answer, level) };
}

function wslMachine(snapshot: Snapshot): Machine {
  const { status } = snapshot;
  const words = status?.kind === 'answered' ? spokenWsl(status.answer, snapshot) : silentWsl(status);

  return { key: THIS_WSL, name: WSL_NAME, ...words };
}

function goodLine(state: ServerState, good: NonNullable<ServerState['good']>, now: number): Pick<Machine, 'level' | 'line'> {
  const when = age(Math.max(0, now - good.at) / 1000);
  const level = levelOf(good.read.answer.verdicts ?? [], true);

  return state.failure === undefined
    ? { level, line: `${read(good.read.answer, level)} · ${when}` }
    : { level: 'unknown', line: `not read now: ${state.failure} · last seen ${when}: ${read(good.read.answer, level)}` };
}

function silentLine(state: ServerState): Pick<Machine, 'level' | 'line'> {
  return state.failure === undefined ? { level: 'none', line: 'checking…' } : { level: 'unknown', line: state.failure };
}

function serverMachine(state: ServerState, now: number): Machine {
  return { key: serverKey(state.alias), name: state.alias, ...(state.good === undefined ? silentLine(state) : goodLine(state, state.good, now)) };
}

export function machinesOf(snapshot: Snapshot, servers: readonly ServerState[], now: number): readonly Machine[] {
  return [wslMachine(snapshot), ...servers.map((state) => serverMachine(state, now))];
}
