import type { StatusAnswer, VerbOutcome, Verdict } from '../client/outcome';
import { at } from '../panel/jsonPath';
import { safeText } from '../panel/format';
import { list, num } from '../panel/read';
import { bodyOfPreview } from '../panel/timerRows';
import { findingsOf, ofServer } from '../servers/serversView';
import { sizeText } from '../text/format';
import type { SideFigure } from './sideView';
import type { Totals } from './totalsHost';
import { withNewest, type Newest } from '../readings/newest';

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

function verdict(source: Pick<Source, 'verdicts'>, id: string, show: (value: string) => string = (value) => value): Figure {
  const found = source.verdicts.find((v) => v.id === id && v.value !== undefined && v.value !== '');

  return found === undefined ? { value: NOT_READ, level: 'unknown' } : { value: safeText(show(String(found.value))), level: found.level };
}

/** "some avg10 0.35, avg60 0.79" as the share of the last minute that programs waited. */
function waiting(value: string): string {
  const share = /avg60 (\d+(?:\.\d+)?)/.exec(value)?.[1];

  return share === undefined ? value : `${Number(share).toFixed(1)} %, last minute`;
}

const OK = ' — ok';

/** Those that are not ok, else the fullest one, which the daemon names first. */
export function worstVolumes(value: string): string {
  const all = value.split('; ');
  const named = all.filter((part) => !part.endsWith(OK));

  return named.length > 0 ? named.join('; ') : all.slice(0, 1).join('').slice(0, -OK.length);
}

/** All the Windows volumes in ONE figure. */
function volumes(source: Source): Figure {
  return verdict(source, 'disk.volumeFree', worstVolumes);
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

/** Without an answer of WSL only what Windows found is a finding: "none" would speak for the checks that nobody read. */
function windowsIsShort({ newest }: FigureInput): boolean {
  return findingsOf([newest?.commit?.verdict].filter((found) => found !== undefined)).length > 0;
}

interface FigureRow {
  readonly id: string;
  readonly label: string;
  readonly of: (source: Source) => Figure;
  /** Windows reads it too, so it can be known without an answer of this WSL. */
  readonly known?: (input: FigureInput) => boolean;
}

const FIGURES: readonly FigureRow[] = [
  { id: 'memory', label: 'Memory available', of: (s) => verdict(s, 'memory.available') },
  { id: 'swap', label: 'Swap used', of: (s) => verdict(s, 'memory.swap') },
  { id: 'cpu', label: 'Waiting for CPU', of: (s) => verdict(s, 'pressure.cpu', waiting) },
  { id: 'disk', label: 'Disk used', of: (s) => verdict(s, 'disk.root') },
  { id: 'oom', label: 'Programs killed for memory', of: (s) => verdict(s, 'kernel.oomKills') },
  { id: 'containers', label: 'Containers running', of: containers },
  { id: 'canFree', label: 'A cleanup can free', of: canFree },
  { id: 'others', label: 'Other findings', of: others, known: windowsIsShort },
];

const OF_THIS_PC: readonly FigureRow[] = [
  { id: 'volumes', label: 'Windows disks', of: volumes, known: (input) => input.newest?.volumes !== undefined },
  { id: 'vhdx', label: 'Empty space in the virtual disk', of: (s) => verdict(s, 'disk.vhdxGap', (value) => value.replace(/^.* = /, '')) },
];

/** What the figures are read from: the last answers of the chosen machine, and why there is none. */
export interface FigureInput {
  readonly server: boolean;
  readonly status: StatusAnswer | undefined;
  /** The newest readings of Windows. Windows itself can have made them, so they are there also without an answer of this WSL; none for a server. */
  readonly newest: Newest | undefined;
  readonly preview: VerbOutcome | undefined;
  readonly totals: Totals;
  /** The newest read failed: a figure that nobody has is not on its way. */
  readonly failed: boolean;
}

function verdictsOf({ server, status, newest }: FigureInput): readonly Verdict[] {
  const verdicts = status?.verdicts ?? [];

  return server ? ofServer(verdicts) : withNewest(verdicts, newest);
}

function sourceOf(input: FigureInput): Source {
  const { status, preview, totals } = input;

  return { verdicts: verdictsOf(input), body: status?.body, preview: bodyOfPreview(preview), totals };
}

/** The rows are always there, also before the first answer, so nothing below them moves when it comes. */
function rowsOf(rows: readonly FigureRow[], input: FigureInput): readonly SideFigure[] {
  const source = sourceOf(input);
  const nothing: Figure = { value: input.failed ? NOT_READ : ASKING, level: 'unknown' };
  const isKnown = ({ known }: FigureRow): boolean => input.status !== undefined || known?.(input) === true;

  return rows.map((row) => ({ id: row.id, label: row.label, ...(isKnown(row) ? row.of(source) : nothing) }));
}

export function figuresOf(input: FigureInput): readonly SideFigure[] {
  return rowsOf(FIGURES, input);
}

/** What only this PC has; none for a server. */
export function figuresOfThisPc(input: FigureInput): readonly SideFigure[] {
  return input.server ? [] : rowsOf(OF_THIS_PC, input);
}
