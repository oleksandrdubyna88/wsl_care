import { LOOK_MS } from '../servers/serversHost';
import type { StoreAnswer, StoreClient } from './storeClient';
import type { SharedFolder } from './storeStatus';
import { Tries } from './tries';

/**
 * Copies this PC's part of the log database to the shared folder (#285), by itself: while the window has the focus and the last copy is
 * old enough. Apart from the collector, because a folder on a network can hang for minutes and no collection may wait for it.
 */

export interface CopierOptions {
  readonly store: Pick<StoreClient, 'copy'>;
  /** The shared folder as the newest `store status` names it; `undefined` while there is none. */
  readonly share: () => SharedFolder | undefined;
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
  private held = false;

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

  /** Runs a change of the folder: no copy starts by itself meanwhile, and what failed with the old folder says nothing about the new one. */
  async changing(change: () => Promise<StoreAnswer>): Promise<StoreAnswer> {
    this.held = true;
    const answer = await change().finally(() => { this.held = false; });
    if ('body' in answer) {
      this.tries.worked(COPY);
      this.tell();
    }

    return answer;
  }

  private mayLook(): boolean {
    return this.isIdle() && this.options.focused() && this.tries.rested(COPY);
  }

  private isIdle(): boolean {
    return !this.disposed && !this.held && this.running === undefined;
  }

  private isDue(): boolean {
    const copyMs = this.options.copyMs();

    return copyMs > 0 && this.isBehind(this.options.share(), copyMs);
  }

  /** After a failure the time of the last copy says nothing: the part may have arrived and the shared database not. */
  private isBehind(share: SharedFolder | undefined, copyMs: number): boolean {
    return share !== undefined && (this.tries.failureOf(COPY) !== undefined || this.isOld(this.options.wallNow() - (share.copied ?? Infinity), copyMs));
  }

  /** An age below zero says that the clock was set back: then it is not known. Without a copy there is none. */
  private isOld(age: number, copyMs: number): boolean {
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
      this.arrived(answer.body.notReplaced);
    } else if (answer.kind !== 'busy') {
      this.tries.failedWith(COPY, COPY, answer.reason);
    }
  }

  /** This PC's part is in the folder; the database that other programs read there can still be the one before. */
  private arrived(notReplaced: unknown): void {
    if (typeof notReplaced === 'string') {
      this.tries.failedWith(COPY, COPY, `the shared database in the folder is still the one before: ${notReplaced}`);
    } else {
      this.tries.worked(COPY);
    }
  }

  private tell(): void {
    this.listeners.forEach((listener) => listener());
  }
}
