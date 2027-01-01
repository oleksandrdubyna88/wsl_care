import type { JsonObject } from '../client/outcome';
import type { Exported } from '../client/runExport';
import type { SourceId } from '../client/storeVerbs';
import { LOOK_MS } from '../servers/serversHost';
import { knownSources, rolesOf, type KnownSource, type LogKey, type LogMachine, type LogRole } from './logMachines';
import { collectOne } from './pass';
import type { StoreClient, StoreFailure } from './storeClient';
import { Tries } from './tries';

/**
 * Brings the run logs of every machine into the log database (#285), by itself: while the window has the focus, each machine again
 * when its last collection is old enough. The DATABASE says when that was, so a second window does not repeat what is done; only a
 * change of windows in the middle of a pass can leave two at work, and the database takes each run once. One machine
 * at a time, because the database takes one writer.
 */

export interface CollectorOptions {
  readonly machines: () => readonly LogMachine[];
  readonly exportRuns: (key: LogKey, request: Buffer) => Promise<Exported>;
  readonly store: Pick<StoreClient, 'problem' | 'status' | 'request' | 'add'>;
  readonly focused: () => boolean;
  /** The monotonic clock. */
  readonly now: () => number;
  readonly wallNow: () => number;
  readonly collectMs: () => number;
  readonly every: (ms: number, run: () => void) => () => void;
  readonly log: (line: string) => void;
}

export interface MachineLog {
  readonly machine: LogMachine;
  readonly role: LogRole;
  readonly collecting: boolean;
  readonly failure: string | undefined;
}

export interface CollectorView {
  readonly machines: readonly MachineLog[];
  /** The newest `store status`. */
  readonly database: JsonObject | undefined;
  /** Why the database itself could not be used. */
  readonly failure: string | undefined;
}

const DATABASE = 'the log database';

interface Due {
  readonly machine: LogMachine;
  readonly id: SourceId;
}

export class Collector {
  private readonly tries: Tries;
  private database: JsonObject | undefined;
  private known: readonly KnownSource[] = [];
  private collecting: LogKey | undefined;
  private round: Promise<void> | undefined;
  private readonly listeners = new Set<() => void>();
  private stopLooking: () => void = () => undefined;
  private disposed = false;

  constructor(private readonly options: CollectorOptions) {
    this.tries = new Tries(options.now, options.log);
  }

  start(): void {
    this.stopLooking = this.options.every(LOOK_MS, () => { void this.look(); });
  }

  view(): CollectorView {
    const machines = this.options.machines();
    const roles = rolesOf(machines, this.known);

    return {
      machines: machines.map((machine) => ({ machine, role: roles.get(machine.key) as LogRole, collecting: machine.key === this.collecting, failure: this.tries.failureOf(machine.key) })),
      database: this.database,
      failure: this.options.store.problem() ?? this.tries.failureOf(DATABASE),
    };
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

  /** Reads the database's status again, whether or not something is due. */
  async refresh(): Promise<void> {
    if (!this.disposed && this.options.store.problem() === undefined) {
      await this.readDatabase();
    }
  }

  /** Collects what is due; a look while a round runs joins it. */
  look(): Promise<void> {
    if (this.round === undefined && this.mayLook()) {
      this.round = this.collectDue().catch((error: unknown) => { this.options.log(`log database: a round ended with a defect: ${String(error)}`); }).finally(() => { this.round = undefined; });
    }

    return this.round ?? Promise.resolve();
  }

  private mayLook(): boolean {
    return this.mayWork() && this.tries.rested(DATABASE) && (this.database === undefined || this.due().length > 0);
  }

  private mayWork(): boolean {
    return !this.disposed && this.options.focused() && this.options.store.problem() === undefined;
  }

  private due(): readonly Due[] {
    const roles = rolesOf(this.options.machines(), this.known);
    const all = this.options.machines().flatMap((machine): readonly Due[] => {
      const role = roles.get(machine.key);

      return role?.kind === 'collect' ? [{ machine, id: role.id }] : [];
    });

    return all.filter(({ machine, id }) => this.tries.rested(machine.key) && this.isOld(id));
  }

  /** An age below zero says that the clock was set back: then it is not known. */
  private isOld(id: SourceId): boolean {
    const collected = this.known.find((source) => source.id === id)?.collected;
    const age = collected === undefined ? -1 : this.options.wallNow() - collected;

    return age < 0 || age >= this.options.collectMs();
  }

  private async collectDue(): Promise<void> {
    // The list is made after it: another window may have collected since.
    const due = await this.readDatabase() ? this.due() : [];
    if (due.length > 0 && await this.collectEach(due)) {
      await this.readDatabase();
    }
  }

  /** Whether the round went through: the database stayed usable, and the window kept the focus. */
  private async collectEach([next, ...rest]: readonly Due[]): Promise<boolean> {
    if (next === undefined) {
      return true;
    }

    return this.mayWork() && await this.collectStill(next) && this.collectEach(rest);
  }

  /** The machines before it took time: another one may have answered since, and may show that this one is its copy. */
  private async collectStill(due: Due): Promise<boolean> {
    const role = rolesOf(this.options.machines(), this.known).get(due.machine.key);

    return role?.kind === 'collect' && role.id === due.id ? this.collect(due) : true;
  }

  private async readDatabase(): Promise<boolean> {
    const answer = await this.options.store.status();
    if ('body' in answer) {
      this.database = answer.body;
      this.known = knownSources(answer.body);
    }

    return this.ended({ key: DATABASE, name: DATABASE }, 'body' in answer ? undefined : answer) && 'body' in answer;
  }

  private async collect({ machine, id }: Due): Promise<boolean> {
    const { key, name } = machine;
    this.collecting = key;
    this.tell();
    const failure = await collectOne({ id, name, stopped: () => this.disposed, store: this.options.store, exportRuns: (request) => this.options.exportRuns(key, request) });
    this.collecting = undefined;

    return this.ended(machine, failure);
  }

  /** Whether the database can be used further. Another window that writes is no failure: the next look tries again. */
  private ended({ key, name }: Pick<LogMachine, 'name'> & { readonly key: string }, failure: StoreFailure | undefined): boolean {
    const notes: { readonly [K in StoreFailure['kind'] | 'none']: () => boolean } = {
      none: () => { this.tries.worked(key); return true; },
      busy: () => false,
      refused: () => { this.tries.failedWith(key, name, failure?.reason ?? ''); return true; },
      unusable: () => { this.tries.failedWith(DATABASE, DATABASE, failure?.reason ?? ''); return false; },
    };
    const goesOn = notes[failure?.kind ?? 'none']();
    this.tell();

    return goesOn;
  }

  private tell(): void {
    this.listeners.forEach((listener) => listener());
  }
}
