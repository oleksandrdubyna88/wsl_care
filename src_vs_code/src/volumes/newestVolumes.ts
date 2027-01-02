import { at } from '../panel/jsonPath';
import { list, num, text, type Json } from '../panel/read';
import type { ReadingRule, VerdictReading } from '../readings/newestReading';

/** What the volumes of Windows add to the choice of the newer reading (#239, `readings/newestReading.ts`): a reading is about several volumes. Pure. */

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

export interface VolumesReading extends VerdictReading {
  readonly lettered: readonly LetteredVolume[];
}

/** A listed volume exactly as the contract says (a capital letter, a known level, a rule text), or nothing for an entry that is not. */
function volumeOf(entry: Json): LetteredVolume[] {
  const [letter, level, judgedBy] = ['letter', 'level', 'judgedBy'].map((key) => text(entry, key, '')) as [string, string, string];
  const wellFormed = LETTER.test(letter) && LEVELS.includes(level) && judgedBy !== '';

  return wellFormed ? [{ letter, sizeBytes: num(entry, 'sizeBytes'), freeBytes: num(entry, 'freeBytes'), freePercent: num(entry, 'freePercent'), level, judged: !judgedBy.startsWith(NOT_JUDGED) }] : [];
}

/** Whether a volume was measured. One empty card reader makes the verdict `unknown`, and the other volumes still count. */
function measured({ verdict, lettered }: VolumesReading): boolean {
  return lettered.length > 0 ? lettered.some((volume) => volume.judged) : verdict.level !== 'unknown';
}

function isFull(volume: LetteredVolume): boolean {
  return volume.judged && volume.level === 'critical';
}

/** The newer reading could not read a volume that the older one found full. */
function losesWarning(newer: VolumesReading, older: VolumesReading): boolean {
  const full = older.lettered.filter(isFull).map((volume) => volume.letter);

  return newer.verdict.level !== 'critical' && newer.lettered.some((volume) => volume.freeBytes === undefined && full.includes(volume.letter));
}

export const VOLUMES: ReadingRule<VolumesReading> = { id: 'disk.volumeFree', of: (base, body) => ({ ...base, lettered: list(at(body, 'disk'), 'lettered').flatMap(volumeOf) }), measured, losesWarning };
