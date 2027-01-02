import { taskOf, type LastRun, type SchedulerRead, type TaskRead } from '../scheduler/schedulerAnswer';

/**
 * After a start the page asks Task Scheduler again until the run has ended: first soon, then more and more seldom, and never longer than the
 * ceiling. It only reads. A page that is closed ends it.
 */

const SLOWEST_MS = 60_000;

export interface FollowDeps {
  readonly read: () => Promise<SchedulerRead>;
  readonly sleep: (ms: number) => Promise<void>;
  readonly nowUtcMs: () => number;
  /** `wslCare.cleanup.followPollSeconds`, in milliseconds. */
  readonly pollMs: () => number;
  /** `wslCare.cleanup.followCeilingMinutes`, in milliseconds. */
  readonly ceilingMs: () => number;
}

function beganSince(last: LastRun, sinceUtcMs: number): boolean {
  return last.kind === 'ran' && Date.parse(last.utc) >= Math.floor(sinceUtcMs / 1000) * 1000;
}

/**
 * Whether the run that was asked for at `sinceUtcMs` is over. Task Scheduler names whole seconds, cut. No answer, or a last run that is older
 * than the press, means: not yet.
 */
export function hasEnded(read: SchedulerRead, sinceUtcMs: number): boolean {
  const row: TaskRead = read.kind === 'read' ? taskOf(read, 'cleanup') : { kind: 'unreadable', reason: read.reason };

  return row.kind === 'present' ? !row.running && beganSince(row.lastRun, sinceUtcMs) : row.kind === 'absent';
}

export class RunFollow {
  /** Each start makes the older one stop. */
  private turn = 0;
  private active = false;

  constructor(private readonly deps: FollowDeps) {}

  get running(): boolean {
    return this.active;
  }

  stop(): void {
    this.turn += 1;
    this.active = false;
  }

  /** `sinceUtcMs`: the press, or 0 for a run that this page only found at work. */
  async start(sinceUtcMs: number): Promise<void> {
    this.stop();
    const { turn } = this;
    this.active = true;
    try {
      await this.untilEnded(turn, sinceUtcMs);
    } finally {
      this.active = this.turn === turn ? false : this.active;
    }
  }

  private async untilEnded(turn: number, sinceUtcMs: number): Promise<void> {
    const { sleep, read, nowUtcMs, pollMs, ceilingMs } = this.deps;
    const end = nowUtcMs() + ceilingMs();
    for (let wait = pollMs(); nowUtcMs() < end; wait = Math.min(SLOWEST_MS, wait * 2)) {
      await sleep(Math.min(wait, end - nowUtcMs()));
      if (this.turn !== turn || hasEnded(await read(), sinceUtcMs)) {
        return;
      }
    }
  }
}
