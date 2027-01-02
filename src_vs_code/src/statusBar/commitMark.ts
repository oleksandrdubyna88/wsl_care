import type { Verdict } from '../client/outcome';
import type { VerdictReading } from '../readings/newestReading';
import { safeText } from '../text/safeText';
import { readWhen, type VolumeBarMark } from './volumeMark';

/**
 * The status bar's mark of the commit charge of Windows (#358), for the time when WSL gives no list of verdicts: it is stopped, it failed,
 * or its daemon is too old. With a list `host.commit` colours the bar like the other checks of memory. Pure.
 */

const LEVEL: Readonly<Record<Verdict['level'], VolumeBarMark['level']>> = { ok: 'none', unknown: 'none', warn: 'warn', critical: 'critical' };

const VALUE_MAX = 200;

function markOf({ verdict: { id, level, value = '' }, raw }: VerdictReading): VolumeBarMark {
  return { text: LEVEL[level] === 'none' ? '' : ' · Windows: low memory', level: LEVEL[level], lines: [`${id}: ${level} — ${safeText(value, VALUE_MAX)}, read ${readWhen(raw)}`] };
}

/** A mark without a text changes nothing (`withMark`). */
export function commitMarkOf(reading: VerdictReading | undefined): VolumeBarMark {
  return reading === undefined ? { text: '', level: 'none', lines: [] } : markOf(reading);
}
