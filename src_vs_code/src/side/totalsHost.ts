import type { ReadOutcome, VerbOutcome } from '../client/outcome';
import type { HistoryRead } from '../client/verbs';
import { at } from '../panel/jsonPath';
import { list, num, text, type Json } from '../panel/read';
import { DAY_MS, utcInstantOf } from '../shared/instants';

/**
 * What the side panel says about the past: the runs, the cleanups and the bytes freed of a day, a week and a month, and the last
 * check. Every total is the daemon's own (`logs`): `freedBytes` counts what real cleanups freed, whatever the dry-run switch is
 * now. The totals leave the would-free bytes of dry runs out, because many dry runs count the same bytes many times; only the
 * newest run of the timer gives its own (`wouldFreeBytes`), as what a cleanup can free now.
 */

export interface PeriodTotals {
  readonly runs: number;
  readonly cleanups: number;
  readonly freedBytes: number;
}

/** `undefined` while it was not asked; `'notRead'` when the daemon did not answer it. */
export type Known<T> = T | 'notRead' | undefined;

export interface LastCheck {
  readonly startedAt: string;
  readonly trigger: string;
  readonly outcome: string;
}

export interface Totals {
  readonly day: Known<PeriodTotals>;
  readonly week: Known<PeriodTotals>;
  readonly month: Known<PeriodTotals>;
  /** The newest full run of the week; `'none'` when there was none. */
  readonly lastCheck: Known<LastCheck | 'none'>;
  /** What the newest run of the timer would have freed, when it was a dry run. */
  readonly wouldFreeBytes: number | undefined;
}

export const NO_TOTALS: Totals = { day: undefined, week: undefined, month: undefined, lastCheck: undefined, wouldFreeBytes: undefined };

export interface TotalsOptions {
  readonly read: (request: HistoryRead) => Promise<ReadOutcome>;
  readonly status: () => VerbOutcome | undefined;
  /** Which machine `read` and `status` speak for: the totals of another one are never shown. */
  readonly machine: () => string;
  /** Whether somebody looks at the panel: a changed status asks nothing for a hidden one. */
  readonly wanted: () => boolean;
  readonly wallNow: () => number;
}

/** The answer's body — unless the daemon says that it could not read its history: then no figure is a fact. */
function bodyOf(outcome: ReadOutcome): Json | undefined {
  return outcome.kind === 'read' && text(outcome.body, 'problem', '') === '' ? outcome.body : undefined;
}

function totalsOf(outcome: ReadOutcome): PeriodTotals | 'notRead' {
  const body = bodyOf(outcome);
  const [runs, cleanups, freedBytes] = [num(at(body, 'runs'), 'total'), num(at(body, 'runs'), 'withCleanup'), num(body, 'freedBytes')];
  const known = [runs, cleanups, freedBytes].filter((n) => n !== undefined);

  return known.length === 3 ? { runs: known[0] as number, cleanups: known[1] as number, freedBytes: known[2] as number } : 'notRead';
}

function newest(runs: readonly Json[]): Json | undefined {
  return [...runs].sort((a, b) => text(b, 'startedAt').localeCompare(text(a, 'startedAt')))[0];
}

function lastCheckOf(runs: readonly Json[]): LastCheck | 'none' {
  const run = newest(runs.filter((r) => r.kind === 'collect'));

  return run === undefined ? 'none' : { startedAt: text(run, 'startedAt'), trigger: text(run, 'trigger'), outcome: text(run, 'outcome') };
}

function wouldFreeOf(runs: readonly Json[]): number | undefined {
  const run = newest(runs.filter((r) => r.trigger === 'timer'));

  return run?.dryRun === true ? num(run, 'wouldFreeBytes') : undefined;
}

function pastOf(outcome: ReadOutcome): Pick<Totals, 'lastCheck' | 'wouldFreeBytes'> {
  const body = bodyOf(outcome);
  const runs = list(body, 'runs');

  return body === undefined ? { lastCheck: 'notRead', wouldFreeBytes: undefined } : { lastCheck: lastCheckOf(runs), wouldFreeBytes: wouldFreeOf(runs) };
}

/** Where `status` names the run that a part is from: the last cleanup, and the parts that a full run measures. A server has no Windows clock. */
const RUN_PARTS: readonly string[] = ['lastCleanup', 'slow.windowsClock', 'slow.containerStats', 'folders'];

/** What a finished run changes in a machine's `status`. */
function markOf(machine: string, status: VerbOutcome | undefined): string | undefined {
  if (status?.kind !== 'answered' || status.answer.verb !== 'status') {
    return undefined;
  }
  const { body } = status.answer;

  return [machine, status.distro, ...RUN_PARTS.map((part) => text(at(body, part), 'runId'))].join('|');
}

export class TotalsHost {
  private totals: Totals = NO_TOTALS;
  private generation = 0;
  private mark: string | undefined;
  private of: string | undefined;
  private readonly listeners = new Set<() => void>();

  constructor(private readonly options: TotalsOptions) {}

  view(): Totals {
    return this.of === this.options.machine() ? this.totals : NO_TOTALS;
  }

  onChange(listener: () => void): () => void {
    this.listeners.add(listener);

    return () => { this.listeners.delete(listener); };
  }

  /**
   * Reads all of it again; each answer shows when it comes, and only the newest round's do. Nothing is asked of a daemon that does
   * not answer `status`.
   */
  async refresh(): Promise<void> {
    const [generation, machine] = [++this.generation, this.options.machine()];
    this.mark = markOf(machine, this.options.status());
    this.totals = this.mark === undefined ? NO_TOTALS : this.view();
    this.of = machine;
    this.tell();
    if (this.mark !== undefined) {
      await this.readAll((part) => { this.put(generation, part); });
    }
  }

  /** A new status: the totals are read again when a run ended since the last read. */
  async statusChanged(): Promise<void> {
    if (this.options.wanted() && markOf(this.options.machine(), this.options.status()) !== this.mark) {
      await this.refresh();
    }
  }

  private put(generation: number, part: Partial<Totals>): void {
    if (generation === this.generation) {
      this.totals = { ...this.totals, ...part };
      this.tell();
    }
  }

  private tell(): void {
    this.listeners.forEach((listener) => listener());
  }

  private async readAll(put: (part: Partial<Totals>) => void): Promise<void> {
    const now = this.options.wallNow();
    const since = (read: 'logs' | 'runs', days: number): Promise<ReadOutcome> => this.options.read({ read, from: utcInstantOf(now - days * DAY_MS), to: utcInstantOf(now) });
    await Promise.all([
      since('logs', 1).then((read) => { put({ day: totalsOf(read) }); }),
      since('logs', 7).then((read) => { put({ week: totalsOf(read) }); }),
      since('logs', 30).then((read) => { put({ month: totalsOf(read) }); }),
      since('runs', 7).then((read) => { put(pastOf(read)); }),
    ]);
  }
}
