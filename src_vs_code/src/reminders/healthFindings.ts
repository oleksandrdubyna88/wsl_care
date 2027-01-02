import type { StatusAnswer, Verdict, VerbOutcome } from '../client/outcome';
import { age } from '../panel/format';
import { list, num } from '../panel/read';
import { worstVolumes } from '../side/figures';
import type { Snapshot } from '../state/outcomeStore';
import { datedNewest, TWICE_READ } from '../readings/newest';
import type { Dated, VerdictReading } from '../readings/newestReading';

/** What the newest answers say about each check, and WHEN it was measured (#221). A check that was not read says nothing here. Pure. */

export type Bad = 'warn' | 'critical';

export interface Finding {
  readonly id: string;
  readonly level: 'ok' | Bad;
  /** When the figure was measured, on the wall clock of this PC. */
  readonly measuredAt: number;
  /** The daemon's own words. */
  readonly text: string;
}

export interface Now {
  /** The wall clock: what is compared over a reload. */
  readonly wall: number;
  /** The clock of the store's receipt times. */
  readonly store: number;
}

/** From this age on the message says how old the figure is: a full check measures some of them every 4 hours. */
const OLD_SECONDS = 600;

const STATE: Readonly<Record<Finding['level'], string>> = { ok: 'is ok', warn: 'has a warning', critical: 'is critical' };

function textOf({ id, level }: Pick<Finding, 'id' | 'level'>, words: readonly (string | undefined)[], ageSeconds: number): string {
  const said = [...words.filter((part) => part !== undefined && part !== ''), ...(ageSeconds < OLD_SECONDS ? [] : [`Measured ${age(ageSeconds)}`])];

  return [`AI OS Care: ${id} ${STATE[level]}`, said.join('. ')].filter((part) => part !== '').join(': ');
}

function findingOf({ id, level }: Verdict, words: readonly (string | undefined)[], measuredAt: number, now: Now): readonly Finding[] {
  return level === 'unknown' ? [] : [{ id, level, measuredAt, text: textOf({ id, level }, words, (now.wall - measuredAt) / 1000) }];
}

/** An instant of the store's clock on the wall clock; never in the future. */
function onWall(storeMs: number, now: Now): number {
  return now.wall - Math.max(0, now.store - storeMs);
}

function ofReading(dated: Dated<VerdictReading> | undefined, wordsOf: (verdict: Verdict) => readonly (string | undefined)[], now: Now): readonly Finding[] {
  return dated === undefined ? [] : findingOf(dated.reading.verdict, wordsOf(dated.reading.verdict), onWall(dated.readAtMs, now), now);
}

const words = ({ value, reason }: Verdict): readonly (string | undefined)[] => [value, reason];

/** How old each verdict was when the daemon answered: a full check measures some of them, and every answer until the next one repeats them. */
function agesOf(body: unknown): ReadonlyMap<unknown, number | undefined> {
  return new Map(list(body, 'verdicts').map(({ id, basis }) => [id, num(basis, 'ageSeconds')]));
}

function ofAnswer({ verdicts = [], body }: Pick<StatusAnswer, 'verdicts' | 'body'>, receivedAt: number, now: Now): readonly Finding[] {
  const ages = agesOf(body);

  return verdicts.filter(({ id }) => !TWICE_READ.has(id)).flatMap((verdict) => findingOf(verdict, words(verdict), onWall(receivedAt - (ages.get(verdict.id) ?? 0) * 1000, now), now));
}

const NO_ANSWER = { verdicts: [], body: {} };

function answerOf(status: VerbOutcome | undefined): StatusAnswer | undefined {
  return status?.kind === 'answered' && status.answer.verb === 'status' ? status.answer : undefined;
}

/**
 * The Windows volumes and the commit charge come from the newer of their two readings, like in every view, so they are there while WSL is
 * stopped. All other checks are the daemon's in WSL.
 */
export function findingsOf(snapshot: Snapshot, now: Now): readonly Finding[] {
  const { status, statusAtMs = now.store } = snapshot;
  const { volumes, commit } = datedNewest(snapshot);

  return [...ofAnswer(answerOf(status) ?? NO_ANSWER, statusAtMs, now), ...ofReading(volumes, ({ value = '' }) => [worstVolumes(value)], now), ...ofReading(commit, words, now)];
}
