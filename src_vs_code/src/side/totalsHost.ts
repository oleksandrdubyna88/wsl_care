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

interface LastCheck {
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

const NO_TOTALS: Totals = { day: undefined, week: undefined, month: undefined, lastCheck: undefined, wouldFreeBytes: undefined };

interface TotalsOptions {
  readonly read: (request: HistoryRead) => Promise<ReadOutcome>;
  /** What the newest read of the chosen machine ended in. */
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

/** What a finished run changes in a machine's `status`; `undefined` while it does not answer. */
function markOf(status: VerbOutcome | undefined): string | undefined {
  if (status?.kind !== 'answered' || status.answer.verb !== 'status') {
    return undefined;
  }
  const { body } = status.answer;

  return [status.distro, ...RUN_PARTS.map((part) => text(at(body, part), 'runId'))].join('|');
}

/** One machine's totals. Another object under the same key is another machine: an alias can name a new server. */
interface Entry {
  generation: number;
  /** When the newest round began. */
  askedAt: number;
  mark: string | undefined;
  totals: Totals;
  /** The newest ones with an answer in them: a machine that does not answer now shows these. */
  answered: Totals;
}

/** Totals of periods: without a new run they change only because the time goes on. */
const FRESH_MS = 5 * 60_000;

const NO_ENTRY: Readonly<Entry> = { generation: 0, askedAt: 0, mark: undefined, totals: NO_TOTALS, answered: NO_TOTALS };

function hasAnswer({ day, week, month, lastCheck }: Totals): boolean {
  return [day, week, month, lastCheck].some((part) => part !== undefined && part !== 'notRead');
}

/** The totals of each machine. A new round replaces them all at once, and the old ones stay until then. */
export class TotalsHost {
  private entries: ReadonlyMap<string, Entry> = new Map();
  private readonly listeners = new Set<() => void>();

  constructor(private readonly options: TotalsOptions) {}

  view(): Totals {
    const { totals, answered } = this.entries.get(this.options.machine()) ?? NO_ENTRY;

    return markOf(this.options.status()) === undefined ? answered : totals;
  }

  onChange(listener: () => void): () => void {
    this.listeners.add(listener);

    return () => { this.listeners.delete(listener); };
  }

  /** Reads all of it again; only the newest round of a machine counts. Nothing is asked of a daemon that does not answer `status`. */
  async refresh(): Promise<void> {
    const entry = this.entryOf(this.options.machine());
    const generation = ++entry.generation;
    entry.askedAt = this.options.wallNow();
    entry.mark = markOf(this.options.status());
    if (entry.mark === undefined) {
      return;
    }
    const totals = await this.readAll();
    if (entry.generation === generation) {
      entry.totals = totals;
      entry.answered = hasAnswer(totals) ? totals : entry.answered;
      this.tell();
    }
  }

  /** A new status: the totals are read again when a run ended since the last read, or the daemon answers again. */
  async statusChanged(): Promise<void> {
    if (this.options.wanted() && markOf(this.options.status()) !== this.entries.get(this.options.machine())?.mark) {
      await this.refresh();
    }
  }

  /** The machine was just chosen: its totals are read again only when they are old, or a part of them was not read. */
  async chosen(): Promise<void> {
    const { askedAt, totals } = this.entries.get(this.options.machine()) ?? NO_ENTRY;
    if (this.options.wallNow() - askedAt > FRESH_MS || Object.values(totals).includes('notRead')) {
      await this.refresh();
    } else {
      await this.statusChanged();
    }
  }

  /** Forgets every machine for which `known` is false; an answer that is still on its way to one of them is never shown. */
  keep(known: (machine: string) => boolean): void {
    this.entries = new Map([...this.entries].filter(([machine]) => known(machine)));
  }

  private entryOf(machine: string): Entry {
    const entry = this.entries.get(machine) ?? { ...NO_ENTRY };
    this.entries = new Map([...this.entries, [machine, entry]]);

    return entry;
  }

  private tell(): void {
    this.listeners.forEach((listener) => listener());
  }

  /** The machine is chosen when the reads START, so all of them are of one machine. */
  private async readAll(): Promise<Totals> {
    const now = this.options.wallNow();
    const since = (read: 'logs' | 'runs', days: number): Promise<ReadOutcome> => this.options.read({ read, from: utcInstantOf(now - days * DAY_MS), to: utcInstantOf(now) });
    const [day, week, month, runs] = await Promise.all([since('logs', 1), since('logs', 7), since('logs', 30), since('runs', 7)]);

    return { day: totalsOf(day), week: totalsOf(week), month: totalsOf(month), ...pastOf(runs) };
  }
}
