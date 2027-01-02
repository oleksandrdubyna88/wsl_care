import type { StatusAnswer, VerbOutcome, Verdict } from '../client/outcome';
import { at } from '../panel/jsonPath';
import { safeText } from '../panel/format';
import { list, num } from '../panel/read';
import { bodyOfPreview } from '../panel/timerRows';
import { findingsOf, ofServer } from '../servers/serversView';
import { sizeText } from '../text/format';
import type { SideFigure } from './sideView';
import type { Totals } from './totalsHost';

/**
 * The figures of the side panel, ten at most, from the last `status` of the chosen machine. Every machine has the same eight in the
 * same order; what only this PC has stands apart, in the last section. A figure that was not answered says so. Pure.
 */

const NOT_READ = 'not read';
/** Nobody knows it yet, and it is asked. */
export const ASKING = '…';

type Figure = Omit<SideFigure, 'id' | 'label'>;

interface Source {
  readonly verdicts: readonly Verdict[];
  readonly body: unknown;
  readonly preview: unknown;
  readonly totals: Totals;
}

function verdict(source: Source, id: string, show: (value: string) => string = (value) => value): Figure {
  const found = source.verdicts.find((v) => v.id === id && v.value !== undefined && v.value !== '');

  return found === undefined ? { value: NOT_READ, level: 'unknown' } : { value: safeText(show(String(found.value))), level: found.level };
}

/** "some avg10 0.35, avg60 0.79" as the share of the last minute that programs waited. */
function waiting(value: string): string {
  const share = /avg60 (\d+(?:\.\d+)?)/.exec(value)?.[1];

  return share === undefined ? value : `${Number(share).toFixed(1)} %, last minute`;
}

/** All the Windows volumes in ONE figure: those that are not ok, else the system volume's free space. */
function volumes(source: Source): Figure {
  const all = verdict(source, 'disk.volumeFree', (value) => value.split('; ').filter((part) => !part.endsWith('— ok')).join('; '));

  return all.value === '' ? { ...verdict(source, 'disk.hostFree'), level: 'ok' } : all;
}

function containers(source: Source): Figure {
  const count = num(at(source.body, 'vm.containers'), 'count');

  return count === undefined ? { value: NOT_READ, level: 'unknown' } : { value: String(count), level: 'none' };
}

/** The preview's sum over the rows that the timer may clean; `undefined` when one of them has no figure, for a part is not the sum. */
function previewed(preview: unknown): number | undefined {
  const sizes = list(preview, 'rows').filter((row) => row.auto === true && row.available !== false).map((row) => num(row, 'reclaimableBytes'));
  const known = sizes.filter((bytes) => bytes !== undefined);

  return sizes.length === 0 || known.length < sizes.length ? undefined : known.reduce((sum, bytes) => sum + bytes, 0);
}

/** What the timer may clean now: its last dry run's figure (it counts every action), else the preview's. */
function canFree(source: Source): Figure {
  const bytes = source.totals.wouldFreeBytes ?? previewed(source.preview);

  return bytes === undefined ? { value: NOT_READ, level: 'unknown' } : { value: sizeText(bytes), level: 'none' };
}

const SHOWN: ReadonlySet<string> = new Set(['memory.available', 'memory.swap', 'pressure.cpu', 'disk.root', 'disk.volumeFree', 'disk.hostFree', 'disk.vhdxGap', 'kernel.oomKills', 'gpu.adapters']);
const NAMED = 3;

function others(source: Source): Figure {
  const found = findingsOf(source.verdicts.filter((v) => !SHOWN.has(v.id)));
  const names = found.slice(0, NAMED).map((v) => v.id).join(', ');
  const [worst] = found;

  return worst === undefined ? { value: 'none', level: 'ok' } : { value: safeText(`${found.length}: ${names}${found.length > NAMED ? ' …' : ''}`), level: worst.level };
}

interface FigureRow {
  readonly id: string;
  readonly label: string;
  readonly of: (source: Source) => Figure;
}

const FIGURES: readonly FigureRow[] = [
  { id: 'memory', label: 'Memory available', of: (s) => verdict(s, 'memory.available') },
  { id: 'swap', label: 'Swap used', of: (s) => verdict(s, 'memory.swap') },
  { id: 'cpu', label: 'Waiting for CPU', of: (s) => verdict(s, 'pressure.cpu', waiting) },
  { id: 'disk', label: 'Disk used', of: (s) => verdict(s, 'disk.root') },
  { id: 'oom', label: 'Programs killed for memory', of: (s) => verdict(s, 'kernel.oomKills') },
  { id: 'containers', label: 'Containers running', of: containers },
  { id: 'canFree', label: 'A cleanup can free', of: canFree },
  { id: 'others', label: 'Other findings', of: others },
];

const OF_THIS_PC: readonly FigureRow[] = [
  { id: 'volumes', label: 'Windows disks', of: volumes },
  { id: 'vhdx', label: 'Empty space in the virtual disk', of: (s) => verdict(s, 'disk.vhdxGap', (value) => value.replace(/^.* = /, '')) },
];

/** What the figures are read from: the last answers of the chosen machine, and why there is none. */
export interface FigureInput {
  readonly server: boolean;
  readonly status: StatusAnswer | undefined;
  readonly preview: VerbOutcome | undefined;
  readonly totals: Totals;
  /** The newest read failed: a figure that nobody has is not on its way. */
  readonly failed: boolean;
}

/** The rows are always there, also before the first answer, so nothing below them moves when it comes. */
function rowsOf(rows: readonly FigureRow[], input: FigureInput): readonly SideFigure[] {
  const { server, status, preview, totals, failed } = input;
  if (status === undefined) {
    return rows.map(({ id, label }) => ({ id, label, value: failed ? NOT_READ : ASKING, level: 'unknown' }));
  }
  const verdicts = status.verdicts ?? [];
  const source: Source = { verdicts: server ? ofServer(verdicts) : verdicts, body: status.body, preview: bodyOfPreview(preview), totals };

  return rows.map(({ id, label, of }) => ({ id, label, ...of(source) }));
}

export function figuresOf(input: FigureInput): readonly SideFigure[] {
  return rowsOf(FIGURES, input);
}

/** What only this PC has; none for a server. */
export function figuresOfThisPc(input: FigureInput): readonly SideFigure[] {
  return input.server ? [] : rowsOf(OF_THIS_PC, input);
}
