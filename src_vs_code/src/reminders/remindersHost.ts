import type { ReadOutcome, VerbOutcome } from '../client/outcome';
import type { HistoryRead } from '../client/verbs';
import { DAY_MS, utcInstantOf } from '../shared/instants';
import { dryRunText, oldDaemonOf, remindersOf, type OldDaemon, type Reminder } from './reminders';

/**
 * The reminders' host: it reads the last week's runs once per panel refresh, and tells about an old daemon ONE time for each
 * pair of versions. The panel keeps the line until the daemon is updated.
 */

/** The two calls of `vscode.Memento` it needs. */
export interface SeenStore {
  get(key: string): unknown;
  update(key: string, value: unknown): Thenable<void>;
}

export interface RemindersOptions {
  readonly read: (request: HistoryRead) => Promise<ReadOutcome>;
  readonly status: () => VerbOutcome | undefined;
  readonly wallNow: () => number;
  readonly seen: SeenStore;
  /** The notification; `true` when the person chose *Update*. */
  readonly offer: (old: OldDaemon) => Promise<boolean>;
  readonly update: () => void;
}

export const SEEN_KEY = 'wslCare.oldDaemonTold';

const WINDOW_DAYS = 7;

/** Pairs of versions remembered as told: more than one, because each distribution may have its own daemon. */
const PAIRS_KEPT = 20;

export class RemindersHost {
  private dryRun: string | undefined;
  private told: readonly string[] = [];
  private readonly listeners = new Set<() => void>();

  constructor(private readonly options: RemindersOptions) {}

  view(): readonly Reminder[] {
    return remindersOf(oldDaemonOf(this.options.status()), this.dryRun);
  }

  /** What the panel shows and follows. */
  panelPart(): { readonly reminders: () => readonly Reminder[]; readonly onRemindersChange: (listener: () => void) => () => void } {
    return { reminders: () => this.view(), onRemindersChange: (listener) => this.onChange(listener) };
  }

  onChange(listener: () => void): () => void {
    this.listeners.add(listener);

    return () => { this.listeners.delete(listener); };
  }

  /** Reads the runs. A read that failed leaves no old sentence behind: the setting may have changed. */
  async refresh(): Promise<void> {
    this.dryRun = undefined;
    this.dryRun = this.options.status()?.kind === 'answered' ? await this.readDryRun() : undefined;
    this.listeners.forEach((listener) => listener());
  }

  private async readDryRun(): Promise<string | undefined> {
    const now = this.options.wallNow();
    const outcome = await this.options.read({ read: 'runs', from: utcInstantOf(now - WINDOW_DAYS * DAY_MS), to: utcInstantOf(now) });

    return outcome.kind === 'read' ? dryRunText(outcome.body) : undefined;
  }

  /** Called on every new status: one notification for each pair of versions, also after a reload. */
  async statusChanged(): Promise<void> {
    const old = oldDaemonOf(this.options.status());
    if (old !== undefined && this.isNews(`${old.installed}>${old.available}`)) {
      await this.tell(old);
    }
  }

  /** Whether this pair was not told yet. It is marked as told at once, so two statuses in a row tell it one time. */
  private isNews(pair: string): boolean {
    const stored = this.options.seen.get(SEEN_KEY);
    const known = [...new Set([...this.told, ...(Array.isArray(stored) ? stored.filter((p) => typeof p === 'string') : [])])];
    this.told = [...known.filter((p) => p !== pair), pair].slice(-PAIRS_KEPT);

    return !known.includes(pair);
  }

  private async tell(old: OldDaemon): Promise<void> {
    await this.options.seen.update(SEEN_KEY, this.told);
    if (await this.options.offer(old)) {
      this.options.update();
    }
  }
}
