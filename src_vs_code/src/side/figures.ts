import type { StatusAnswer, Verdict } from '../client/outcome';
import { at } from '../panel/jsonPath';
import { safeText } from '../panel/format';
import { list, num, text } from '../panel/read';
import { findingsOf, ofServer } from '../servers/serversView';
import type { Snapshot } from '../state/outcomeStore';
import { sizeText } from '../text/format';
import type { SideFigure } from './sideView';
import type { Totals } from './totalsHost';

/** The figures of the side panel, ten at most, from the chosen machine's newest `status`. A figure that was not answered says so. Pure. */

const NOT_READ = 'not read';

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

  return share === undefined ? value : `${Number(share).toFixed(1)} % of the last minute`;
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

const SHOWN: ReadonlySet<string> = new Set(['memory.available', 'memory.swap', 'pressure.cpu', 'disk.root', 'disk.volumeFree', 'disk.hostFree', 'disk.vhdxGap', 'kernel.oomKills']);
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
  /** The label on a server; `''` for a figure that only a WSL distribution has. */
  readonly server?: string;
  readonly of: (source: Source) => Figure;
}

const FIGURES: readonly FigureRow[] = [
  { id: 'memory', label: 'Memory available', of: (s) => verdict(s, 'memory.available') },
  { id: 'swap', label: 'Swap used', of: (s) => verdict(s, 'memory.swap') },
  { id: 'cpu', label: 'Waiting for CPU', of: (s) => verdict(s, 'pressure.cpu', waiting) },
  { id: 'disk', label: 'WSL disk used', server: 'Disk used', of: (s) => verdict(s, 'disk.root') },
  { id: 'volumes', label: 'Windows disks', server: '', of: volumes },
  { id: 'vhdx', label: 'Empty space in the virtual disk', server: '', of: (s) => verdict(s, 'disk.vhdxGap', (value) => value.replace(/^.* = /, '')) },
  { id: 'oom', label: 'Programs killed for memory', of: (s) => verdict(s, 'kernel.oomKills') },
  { id: 'containers', label: 'Containers running', of: containers },
  { id: 'canFree', label: 'A cleanup can free', of: canFree },
  { id: 'others', label: 'Other findings', of: others },
];

function previewBody(snapshot: Snapshot): unknown {
  const { preview } = snapshot;

  return preview?.kind === 'answered' && preview.answer.verb === 'preview' ? preview.answer.body : undefined;
}

/** The rows a button may clean and the timer may clean too, by the daemon's own `auto`. */
export function timerRows(snapshot: Snapshot): ReadonlySet<string> {
  return new Set(list(previewBody(snapshot), 'rows').filter((row) => row.auto === true).map((row) => text(row, 'id')));
}

function labelled(server: boolean): readonly FigureRow[] {
  return server ? FIGURES.map((row) => ({ ...row, label: row.server ?? row.label })).filter((row) => row.label !== '') : FIGURES;
}

export function figuresOf(answer: StatusAnswer | undefined, snapshot: Snapshot, totals: Totals, server: boolean): readonly SideFigure[] {
  if (answer === undefined) {
    return [];
  }
  const verdicts = answer.verdicts ?? [];
  const source: Source = { verdicts: server ? ofServer(verdicts) : verdicts, body: answer.body, preview: previewBody(snapshot), totals };

  return labelled(server).map(({ id, label, of }) => ({ id, label, ...of(source) }));
}
