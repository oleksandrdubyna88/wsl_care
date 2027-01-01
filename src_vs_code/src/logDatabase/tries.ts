import { waitMs } from '../servers/serversHost';

/** What became of the last try of each thing that can fail, and how long to rest after it. */

interface Try {
  readonly failures: number;
  readonly failure: string;
  readonly startedAt: number;
}

/** The first wait after a failure; from the third failure in a row it grows, up to an hour. */
const RETRY_MS = 5 * 60_000;

export class Tries {
  private failed: ReadonlyMap<string, Try> = new Map();

  constructor(private readonly now: () => number, private readonly log: (line: string) => void) {}

  failureOf(key: string): string | undefined {
    return this.failed.get(key)?.failure;
  }

  rested(key: string): boolean {
    const last = this.failed.get(key);

    return last === undefined || this.now() - last.startedAt >= waitMs(RETRY_MS, last.failures);
  }

  worked(key: string): void {
    this.failed = new Map([...this.failed].filter(([other]) => other !== key));
  }

  /** Told to the log when the reason is new, not at every try. */
  failedWith(key: string, name: string, startedAt: number, failure: string): void {
    if (failure !== this.failureOf(key)) {
      this.log(`log database: ${name}: ${failure}`);
    }
    this.failed = new Map([...this.failed, [key, { startedAt, failure, failures: (this.failed.get(key)?.failures ?? 0) + 1 }]]);
  }
}
