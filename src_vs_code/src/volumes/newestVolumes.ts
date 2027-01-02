import type { StatusAnswer, Verdict, VerbOutcome } from '../client/outcome';
import { at } from '../panel/jsonPath';
import { isJson, list, num, text, type Json } from '../panel/read';
import type { Snapshot } from '../state/outcomeStore';

/**
 * The newest reading of the Windows volumes (#239). Two programs read them: the daemon in WSL at each full check, and the Windows program
 * every few minutes. Every view of `disk.volumeFree` takes its verdict from here, so no two of them can show different readings. Pure.
 *
 * One reading is shown whole. Volumes of two readings are never mixed: the mix would need a level and an age that no daemon said.
 */

export const VOLUME_FREE = 'disk.volumeFree';
const LETTER = /^[A-Z]$/;
const LEVELS: readonly string[] = ['ok', 'warn', 'critical', 'unknown'];
const NOT_JUDGED = 'not judged';

/** One entry of `status.disk.lettered` as the daemon writes it: a figure that was not read is ABSENT (never 0). */
export interface LetteredVolume {
  readonly letter: string;
  readonly sizeBytes: number | undefined;
  readonly freeBytes: number | undefined;
  readonly freePercent: number | undefined;
  readonly level: string;
  /** Whether it took part in the verdict. */
  readonly judged: boolean;
}

export interface VolumesReading {
  readonly verdict: Verdict;
  /** The same verdict as the daemon wrote it, with its `basis`. */
  readonly raw: Json;
  /** How old the reading was when the daemon answered. */
  readonly ageSeconds: number | undefined;
  readonly lettered: readonly LetteredVolume[];
}

/** A listed volume exactly as the contract says (a capital letter, a known level, a rule text), or nothing for an entry that is not. */
function volumeOf(entry: Json): LetteredVolume[] {
  const [letter, level, judgedBy] = ['letter', 'level', 'judgedBy'].map((key) => text(entry, key, '')) as [string, string, string];
  const wellFormed = LETTER.test(letter) && LEVELS.includes(level) && judgedBy !== '';

  return wellFormed ? [{ letter, sizeBytes: num(entry, 'sizeBytes'), freeBytes: num(entry, 'freeBytes'), freePercent: num(entry, 'freePercent'), level, judged: !judgedBy.startsWith(NOT_JUDGED) }] : [];
}

function volumesIn({ verdicts = [], body }: StatusAnswer): VolumesReading | undefined {
  const verdict = verdicts.find((v) => v.id === VOLUME_FREE);
  const raw = at(body, `verdicts[id=${VOLUME_FREE}]`);

  return verdict === undefined || !isJson(raw) ? undefined : { verdict, raw, ageSeconds: num(raw.basis, 'ageSeconds'), lettered: list(at(body, 'disk'), 'lettered').flatMap(volumeOf) };
}

function readingOf(outcome: VerbOutcome | undefined): VolumesReading | undefined {
  return outcome?.kind === 'answered' && outcome.answer.verb === 'status' ? volumesIn(outcome.answer) : undefined;
}

export interface DatedVolumes {
  readonly reading: VolumesReading;
  /** When the volumes were read, on this extension's own clock. */
  readonly readAtMs: number;
}

/** Whether a volume was measured. One empty card reader makes the verdict `unknown`, and the other volumes still count. */
function measured({ verdict, lettered }: VolumesReading): boolean {
  return lettered.length > 0 ? lettered.some((volume) => volume.judged) : verdict.level !== 'unknown';
}

/**
 * Each side says how OLD its reading was when it answered. Windows and WSL have two clocks, and the clock of WSL can be wrong after a
 * sleep, so the instants that the daemons write are not compared.
 */
function dated(outcome: VerbOutcome | undefined, receivedAtMs = 0): readonly DatedVolumes[] {
  const reading = readingOf(outcome);

  return reading?.ageSeconds === undefined ? [] : [{ reading, readAtMs: receivedAtMs - reading.ageSeconds * 1000 }];
}

function isFull(volume: LetteredVolume): boolean {
  return volume.judged && volume.level === 'critical';
}

/** The newer reading could not read a volume that the older one found full: a failed read takes no warning away. */
function losesWarning(newer: VolumesReading, older: VolumesReading): boolean {
  const full = older.lettered.filter(isFull).map((volume) => volume.letter);

  return newer.verdict.level !== 'critical' && newer.lettered.some((volume) => volume.freeBytes === undefined && full.includes(volume.letter));
}

function chosen(newer: DatedVolumes, older: DatedVolumes): DatedVolumes {
  return losesWarning(newer.reading, older.reading) ? older : newer;
}

/** The reading that the views show, with its time; nothing when no side measured a volume and said when. Of two equally old ones Windows' own. */
export function datedVolumes({ status, statusAtMs, windowsStatus, windowsStatusAtMs }: Snapshot): DatedVolumes | undefined {
  const candidates = [...dated(windowsStatus, windowsStatusAtMs), ...dated(status, statusAtMs)].filter(({ reading }) => measured(reading));
  const [newer, older = newer] = candidates.sort((a, b) => b.readAtMs - a.readAtMs);

  return newer === undefined || older === undefined ? undefined : chosen(newer, older);
}

/** The reading that the views show; without a usable one what WSL said, if it said anything. */
export function newestVolumes(snapshot: Snapshot): VolumesReading | undefined {
  return datedVolumes(snapshot)?.reading ?? readingOf(snapshot.status);
}

/** The verdicts of an answer, with the newest reading of the volumes in its place. */
export function withNewest<T extends { readonly id?: unknown }>(verdicts: readonly T[], newest: T | undefined): readonly T[] {
  return newest === undefined ? verdicts : verdicts.map((verdict) => (verdict.id === VOLUME_FREE ? newest : verdict));
}
