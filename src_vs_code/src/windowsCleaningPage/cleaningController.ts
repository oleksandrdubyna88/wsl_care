import type { LastRun } from '../scheduler/schedulerAnswer';
import { taskOf } from '../scheduler/schedulerAnswer';
import type { SchedulerHost } from '../scheduler/schedulerHost';
import type { WindowsCareClient } from '../client/WindowsCareClient';
import { mayHaveRecord, readCleanupRecord, type CleanupRecordRead } from '../windowsTasks/cleanupRecord';
import type { CleanupReads } from '../windowsTasks/cleanupReads';
import type { TasksHost } from '../windowsTasks/tasksHost';
import type { TasksOp, TasksOutcome } from '../windowsTasks/tasksOutcome';
import { parseCleaningMessage, type CleaningMessage } from './cleaningMessages';
import type { CleaningView } from './cleaningView';
import { buildCleaningView } from './cleaningViewModel';
import { RunFollow, type FollowDeps } from './runFollow';

/**
 * The host side of the page "Cleaning on Windows". It reads (Task Scheduler, the staged copy, the settings, the record of the last run) and it
 * starts the three flows of `windowsTasks/`, which ask the person themselves. The page deletes nothing, and no message of it names a file.
 */

export interface CleaningOptions extends Omit<FollowDeps, 'read'> {
  readonly tasks: Pick<TasksHost, 'state' | 'held' | 'refresh' | 'run' | 'onChange'>;
  readonly scheduler: Pick<SchedulerHost, 'current' | 'refresh'>;
  readonly reads: Pick<CleanupReads, 'settings' | 'look' | 'readSettings' | 'lookNow' | 'onChange'>;
  readonly client: Pick<WindowsCareClient, 'read' | 'exe'>;
  readonly openSettings: () => void;
  /** Opens Logs on the runs of Windows. */
  readonly openRuns: () => void;
  readonly post: (view: CleaningView) => void;
}

interface Known {
  /** The start of the run that Task Scheduler names. */
  readonly utc: string | undefined;
  readonly read: CleanupRecordRead | undefined;
}

const NOTHING: Known = { utc: undefined, read: undefined };

type Ran = Extract<LastRun, { kind: 'ran' }>;

function recordable(ran: Ran): Ran | undefined {
  return mayHaveRecord(ran) ? ran : undefined;
}

/** When the run was asked for, if the flow started one. */
function startedAt(outcome: TasksOutcome | undefined): number | undefined {
  return outcome?.kind === 'done' && outcome.done.op === 'run' ? outcome.done.atUtcMs : undefined;
}

export class CleaningController {
  private open = false;
  private known: Known = NOTHING;
  private readonly follow: RunFollow;
  private readonly stops: readonly (() => void)[];
  private readonly handlers: { readonly [K in CleaningMessage]: () => Promise<void> | void } = {
    ready: () => this.opened(),
    refresh: () => this.refresh(),
    settings: () => { this.options.openSettings(); },
    runs: () => { this.options.openRuns(); },
    look: () => this.pressed('look', async () => { await this.options.reads.lookNow(); }),
    install: () => this.pressed('install', () => this.flow({ kind: 'install', task: 'cleanup' })),
    run: () => this.pressed('run', () => this.flow({ kind: 'run', task: 'cleanup' })),
    remove: () => this.pressed('remove', () => this.flow({ kind: 'removeOne', task: 'cleanup' })),
  };

  constructor(private readonly options: CleaningOptions) {
    this.follow = new RunFollow({ ...options, read: async () => { await options.scheduler.refresh(); return options.scheduler.current(); } });
    this.stops = [options.tasks.onChange(() => { this.changed(); }), options.reads.onChange(() => { this.changed(); })];
  }

  dispose(): void {
    this.closed();
    this.stops.forEach((stop) => { stop(); });
  }

  view(): CleaningView {
    const { tasks, reads, client } = this.options;
    const { tasks: rows, copy } = tasks.state();
    const program = client.exe();

    return buildCleaningView({
      row: rows.cleanup, copy, lastRun: this.lastRun(), record: this.record(), settings: reads.settings(), look: reads.look(), held: tasks.held(),
      program: typeof program === 'string' ? program : undefined, now: this.options.nowUtcMs(),
    });
  }

  async receive(raw: unknown): Promise<void> {
    const type = parseCleaningMessage(raw);
    if (type !== undefined) {
      await this.handlers[type]();
    }
  }

  /** Reads everything again except the look, which only the person asks for. */
  async refresh(): Promise<void> {
    const { scheduler, tasks, reads } = this.options;
    this.known = this.known.read?.kind === 'found' ? this.known : NOTHING;
    await Promise.all([scheduler.refresh(), tasks.refresh(), reads.readSettings()]);
    this.changed();
  }

  closed(): void {
    this.open = false;
    this.follow.stop();
  }

  private async opened(): Promise<void> {
    this.open = true;
    this.options.post(this.view());
    await this.refresh();
  }

  /** Only a button that the page shows as free starts something. */
  private async pressed(id: CleaningView['buttons'][number]['id'], work: () => Promise<void>): Promise<void> {
    if (this.view().buttons.some((button) => button.id === id && button.enabled)) {
      await work();
    }
  }

  private async flow(op: TasksOp): Promise<void> {
    const outcome = await this.options.tasks.run(op);
    await this.refresh();
    const atUtcMs = startedAt(outcome);
    if (this.open && atUtcMs !== undefined) {
      await this.follow.start(atUtcMs);
    }
  }

  private changed(): void {
    if (!this.open) {
      return;
    }
    this.readRecord();
    this.followFound();
    this.options.post(this.view());
  }

  /** A run that the page finds at work, started by Windows or by another window, is followed too. */
  private followFound(): void {
    if (!this.follow.running && this.works()) {
      void this.follow.start(0).catch(() => undefined);
    }
  }

  private lastRun(): LastRun | undefined {
    const read = this.options.scheduler.current();
    const row = read.kind === 'read' ? taskOf(read, 'cleanup') : undefined;

    return row?.kind === 'present' ? row.lastRun : undefined;
  }

  /** The last run when it is over and may have left a record. */
  private overRun(): Ran | undefined {
    const last = this.lastRun();

    return last?.kind === 'ran' && !this.works() ? recordable(last) : undefined;
  }

  private record(): CleanupRecordRead | undefined {
    const { utc, read } = this.known;

    return this.overRun()?.utc === utc ? read : undefined;
  }

  private works(): boolean {
    return this.options.tasks.state().tasks.cleanup.kind === 'running';
  }

  /** One read for each run that Task Scheduler names, after its end. */
  private readRecord(): void {
    const last = this.overRun();
    if (last !== undefined && this.known.utc !== last.utc) {
      this.known = { utc: last.utc, read: undefined };
      void this.recordRead(last);
    }
  }

  private async recordRead(last: Ran): Promise<void> {
    const asked = this.known;
    const read = await readCleanupRecord(this.options.client, last, this.options.nowUtcMs()).catch((error: unknown): CleanupRecordRead => ({ kind: 'unreadable', reason: String(error) }));
    if (this.known === asked) {
      this.known = { utc: last.utc, read };
      this.changed();
    }
  }
}
