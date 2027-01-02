import type { StatusAnswer, Verdict } from '../client/outcome';
import { sourceIdOf, type SourceId } from '../client/storeVerbs';
import type { ViewLevel } from '../panel/view';
import { age } from '../panel/format';
import { withNewest, type VolumesReading } from '../volumes/newestVolumes';
import type { ServerState } from './serversHost';
import { levelOf } from './serversView';

/**
 * The machines that the side panel and the Logs page switch between: this WSL, then each server. A page names one by
 * its KEY, never by its position: the list can change while a page still shows the old one. Pure.
 */

export const THIS_WSL = 'wsl';

export type MachineKey = typeof THIS_WSL | `ssh:${string}`;

/** Windows itself: a machine of the log database and of the Logs page's history. It is no {@link MachineKey}: the side panel, the cleanups and the settings never act on it. */
export const WINDOWS_KEY = 'windows';

export interface Machine {
  readonly key: MachineKey;
  readonly name: string;
  readonly kind: 'this PC' | 'server';
  readonly level: ViewLevel;
  /** What happens with it now and how old its figures are: "Read 4 min ago". */
  readonly line: string;
}

/** What is known of one machine. */
export interface Reading {
  /** The last `status` that it answered, and when, on the monotonic clock. */
  readonly last: { readonly answer: StatusAnswer; readonly at: number } | undefined;
  /** Why its newest read has no answer, in a word or two; `''` after a good one. */
  readonly failure: string;
  /** It is asked now. */
  readonly reading: boolean;
}

/** Nothing is known yet. */
export const NOT_READ: Reading = { last: undefined, failure: '', reading: false };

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

export const WSL_NAME = 'This WSL';

export const WINDOWS_NAME = 'Windows';

/** As `age`, where "just now" does not fit the sentence. */
function figuresFrom(last: Reading['last'], now: number): string {
  const seconds = last === undefined ? 0 : Math.max(0, now - last.at) / 1000;

  return last === undefined ? 'No figures yet' : `Figures from ${seconds < 60 ? 'a moment ago' : age(seconds)}`;
}

/** What holds the figures back or renews them; `''` while the newest read is good and nothing is asked. */
function happening({ last, failure, reading }: Reading): string {
  if (!reading) {
    return failure;
  }

  return last === undefined && failure === '' ? 'First reading now' : 'Reading now';
}

/** One short line, so nothing below it moves. */
function lineOf(reading: Reading, now: number): string {
  const words = happening(reading);
  if (words !== '') {
    return `${words}. ${figuresFrom(reading.last, now)}`;
  }

  return reading.last === undefined ? 'Not read yet' : `Read ${age(Math.max(0, now - reading.last.at) / 1000)}`;
}

/** The last answer is the state now only while the newest read is good; `none` is a machine that is not read. */
function levelNow({ last, failure }: Reading, levelIn: (verdicts: readonly Verdict[]) => ViewLevel): ViewLevel {
  return last === undefined || failure !== '' ? 'none' : levelIn(last.answer.verdicts ?? []);
}

export function readingOf({ good, failure, reading }: ServerState): Reading {
  return { last: good && { answer: good.read.answer, at: good.at }, failure: failure === undefined ? '' : 'No answer', reading };
}

/** `wsl` is what is known of this WSL (`side/lastAnswers.ts`), `volumes` the newest reading of the Windows volumes, which Windows itself can have made. */
export function machinesOf(wsl: Reading, volumes: VolumesReading | undefined, servers: readonly ServerState[], now: number): readonly Machine[] {
  const [ofWsl, ofAServer] = [(verdicts: readonly Verdict[]) => levelOf(withNewest(verdicts, volumes?.verdict)), (verdicts: readonly Verdict[]) => levelOf(verdicts, true)];

  return [
    { key: THIS_WSL, name: WSL_NAME, kind: 'this PC', level: levelNow(wsl, ofWsl), line: lineOf(wsl, now) },
    ...servers.map((state): Machine => ({ key: serverKey(state.alias), name: state.alias, kind: 'server', level: levelNow(readingOf(state), ofAServer), line: lineOf(readingOf(state), now) })),
  ];
}
