import { LOOK_MS } from '../servers/serversHost';
import type { StoreAnswer, StoreClient } from './storeClient';
import { Tries } from './tries';

/**
 * Copies this PC's part of the log database to the shared folder (#285), by itself: while the window has the focus and the last copy is
 * old enough. Apart from the collector, because a folder on a network can hang for minutes and no collection may wait for it.
 */

export interface ShareState {
  readonly folder: string;
  /** When the last whole copy was done, as the wall clock's milliseconds. */
  readonly copied: number | undefined;
}

export interface CopierOptions {
  readonly store: Pick<StoreClient, 'copy'>;
  /** The shared folder as the newest `store status` names it; `undefined` while there is none. */
  readonly share: () => ShareState | undefined;
  /** Reads the status again. */
  readonly refresh: () => Promise<void>;
  readonly focused: () => boolean;
  /** The monotonic clock. */
  readonly now: () => number;
  readonly wallNow: () => number;
  /** How old the last copy may get; 0: only the button copies. */
  readonly copyMs: () => number;
  readonly every: (ms: number, run: () => void) => () => void;
  readonly log: (line: string) => void;
}

const COPY = 'the copy to the shared folder';

export class Copier {
  private readonly tries: Tries;
  private running: Promise<StoreAnswer> | undefined;
  private readonly listeners = new Set<() => void>();
  private stopLooking: () => void = () => undefined;
  private disposed = false;

  constructor(private readonly options: CopierOptions) {
    this.tries = new Tries(options.now, options.log);
  }

  start(): void {
    this.stopLooking = this.options.every(LOOK_MS, () => { void this.look(); });
  }

  view(): { readonly copying: boolean; readonly failure: string | undefined } {
    return { copying: this.running !== undefined, failure: this.tries.failureOf(COPY) };
  }

  onChange(listener: () => void): () => void {
    this.listeners.add(listener);

    return () => { this.listeners.delete(listener); };
  }

  dispose(): void {
    this.disposed = true;
    this.stopLooking();
    this.listeners.clear();
  }

  async look(): Promise<void> {
    if (this.mayLook() && this.isDue()) {
      await this.copy();
    }
  }

  /** Copies now; while a copy runs it is that one. */
  copy(): Promise<StoreAnswer> {
    this.running ??= this.copyOnce().finally(() => { this.running = undefined; this.tell(); });
    this.tell();

    return this.running;
  }

  /** Another folder, or none: what failed before says nothing about it. */
  forget(): void {
    this.tries.worked(COPY);
    this.tell();
  }

  private mayLook(): boolean {
    return !this.disposed && this.running === undefined && this.options.focused() && this.tries.rested(COPY);
  }

  /** An age below zero says that the clock was set back: then it is not known. */
  private isDue(): boolean {
    const [share, copyMs] = [this.options.share(), this.options.copyMs()];
    if (share === undefined || copyMs === 0) {
      return false;
    }
    const age = share.copied === undefined ? -1 : this.options.wallNow() - share.copied;

    return age < 0 || age >= copyMs;
  }

  private async copyOnce(): Promise<StoreAnswer> {
    const answer = await this.options.store.copy().catch((error: unknown): StoreAnswer => ({ kind: 'unusable', reason: String(error) }));
    this.ended(answer);
    await this.options.refresh();

    return answer;
  }

  /** Another window that copies is no failure: the next status has its time. */
  private ended(answer: StoreAnswer): void {
    if ('body' in answer) {
      this.tries.worked(COPY);
    } else if (answer.kind !== 'busy') {
      this.tries.failedWith(COPY, COPY, answer.reason);
    }
  }

  private tell(): void {
    this.listeners.forEach((listener) => listener());
  }
}
