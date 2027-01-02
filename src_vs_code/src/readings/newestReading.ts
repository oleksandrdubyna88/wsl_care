import type { StatusAnswer, Verdict, VerbOutcome } from '../client/outcome';
import { at } from '../panel/jsonPath';
import { isJson, num, type Json } from '../panel/read';

/**
 * The newer of two readings of one check (#239, #358). Two programs read some things of Windows: the daemon in WSL at each full check, and
 * the Windows program every few minutes. This is the only place that chooses between them; each check adds a {@link ReadingRule}. Pure.
 *
 * One reading is shown whole. Two readings are never mixed: the mix would need a level and an age that no daemon said.
 */

export interface VerdictReading {
  readonly verdict: Verdict;
  /** The same verdict as the daemon wrote it, with its `basis`. */
  readonly raw: Json;
  /** How old the reading was when the daemon answered. */
  readonly ageSeconds: number | undefined;
}

export interface Dated<R> {
  readonly reading: R;
  /** When it was read, on this extension's own clock. */
  readonly readAtMs: number;
}

/** What one check adds to the choice. */
export interface ReadingRule<R extends VerdictReading> {
  readonly id: string;
  readonly of: (base: VerdictReading, body: StatusAnswer['body']) => R;
  /** Whether anything was measured: a read that failed is no reading. */
  readonly measured: (reading: R) => boolean;
  /** The newer reading could not read what the older one warns about: a failed read takes no warning away. */
  readonly losesWarning: (newer: R, older: R) => boolean;
}

/** What the two sides said, each with the time when it was received. */
export interface Sides<R> {
  readonly status: VerbOutcome | undefined;
  readonly statusAtMs?: number | undefined;
  readonly windowsStatus?: VerbOutcome | undefined;
  readonly windowsStatusAtMs?: number | undefined;
  /** What the Windows program measured before its newest answer. */
  readonly kept: Dated<R> | undefined;
}

function readingIn<R extends VerdictReading>(rule: ReadingRule<R>, { verdicts = [], body }: StatusAnswer): R | undefined {
  const verdict = verdicts.find((v) => v.id === rule.id);
  const raw = at(body, `verdicts[id=${rule.id}]`);

  return verdict === undefined || !isJson(raw) ? undefined : rule.of({ verdict, raw, ageSeconds: num(raw.basis, 'ageSeconds') }, body);
}

function readingOf<R extends VerdictReading>(rule: ReadingRule<R>, outcome: VerbOutcome | undefined): R | undefined {
  return outcome?.kind === 'answered' && outcome.answer.verb === 'status' ? readingIn(rule, outcome.answer) : undefined;
}

/** What was measured and says how old it is. */
function measuredIn<R extends VerdictReading>(rule: ReadingRule<R>, outcome: VerbOutcome | undefined): R | undefined {
  const reading = readingOf(rule, outcome);

  return reading !== undefined && rule.measured(reading) ? reading : undefined;
}

/**
 * Each side says how OLD its reading was when it answered. Windows and WSL have two clocks, and the clock of WSL can be wrong after a
 * sleep, so the instants that the daemons write are not compared.
 */
function dated<R extends VerdictReading>(rule: ReadingRule<R>, outcome: VerbOutcome | undefined, receivedAtMs = 0): Dated<R> | undefined {
  const reading = measuredIn(rule, outcome);

  return reading?.ageSeconds === undefined ? undefined : { reading, readAtMs: receivedAtMs - reading.ageSeconds * 1000 };
}

/** A kept reading with its age at the newest answer of either side; the daemon said how old it was when it was new. */
function aged<R extends VerdictReading>({ reading, readAtMs }: Dated<R>, { statusAtMs = 0, windowsStatusAtMs = 0 }: Sides<R>): Dated<R> {
  const ageSeconds = Math.round((Math.max(statusAtMs, windowsStatusAtMs) - readAtMs) / 1000);
  const { raw } = reading;

  return { reading: { ...reading, ageSeconds, raw: { ...raw, basis: { ...(isJson(raw.basis) ? raw.basis : {}), ageSeconds } } }, readAtMs };
}

/** The last thing that the Windows program measured. One read that failed does not bring the older reading of WSL back (#358). */
export function datedOfWindows<R extends VerdictReading>(rule: ReadingRule<R>, sides: Sides<R>): Dated<R> | undefined {
  return dated(rule, sides.windowsStatus, sides.windowsStatusAtMs) ?? (sides.kept && aged(sides.kept, sides));
}

function chosen<R extends VerdictReading>(rule: ReadingRule<R>, newer: Dated<R>, older: Dated<R>): Dated<R> {
  return rule.losesWarning(newer.reading, older.reading) ? older : newer;
}

/** The reading that the views show, with its time; nothing when no side measured anything and said when. Of two equally old ones Windows' own. */
export function datedReading<R extends VerdictReading>(rule: ReadingRule<R>, sides: Sides<R>): Dated<R> | undefined {
  const candidates = [datedOfWindows(rule, sides), dated(rule, sides.status, sides.statusAtMs)].filter((one) => one !== undefined);
  const [newer, older = newer] = candidates.sort((a, b) => b.readAtMs - a.readAtMs);

  return newer === undefined || older === undefined ? undefined : chosen(rule, newer, older);
}

/** The reading that the views show; without a usable one what WSL said, if it said anything. */
export function newestReading<R extends VerdictReading>(rule: ReadingRule<R>, sides: Sides<R>): R | undefined {
  return datedReading(rule, sides)?.reading ?? readingOf(rule, sides.status);
}
