import type { SshAlias } from './sshHosts';
import type { ServerRead } from './sshStatus';

/**
 * WHEN the servers are read: while the window has focus, each server on its own schedule, and on *Refresh*. A server that
 * fails again and again is asked less often. The last good reading stays, with its age, beside the newest failure.
 */

export interface ServerState {
  readonly alias: SshAlias;
  readonly reading: boolean;
  readonly good: { readonly read: Extract<ServerRead, { kind: 'answered' }>; readonly at: number } | undefined;
  /** Why the newest read failed; `undefined` after a good one. */
  readonly failure: string | undefined;
  readonly failures: number;
  /** When the newest read STARTED, on the monotonic clock. */
  readonly startedAt: number | undefined;
}

export interface ServersOptions {
  readonly hosts: () => readonly SshAlias[];
  readonly read: (alias: SshAlias) => Promise<ServerRead>;
  readonly focused: () => boolean;
  readonly now: () => number;
  readonly refreshMs: () => number;
  readonly every: (ms: number, run: () => void) => () => void;
  readonly log: (line: string) => void;
}

/** How often the host looks for a server that is due. */
export const LOOK_MS = 30_000;
/** *Refresh* and a panel that becomes visible again do not ask a server that was asked this recently. */
export const RECENT_MS = 30_000;
export const MAX_AT_ONCE = 3;
export const PATIENT_FAILURES = 3;
export const LONGEST_MS = 60 * 60_000;

/** The wait after the newest read: the set one, doubled for each failure from the third on, at most an hour. */
export function waitMs(refreshMs: number, failures: number): number {
  const doublings = Math.max(0, failures - PATIENT_FAILURES + 1);

  return doublings === 0 ? refreshMs : Math.max(refreshMs, Math.min(LONGEST_MS, refreshMs * 2 ** doublings));
}

export class ServersHost {
  private states: ReadonlyMap<SshAlias, ServerState> = new Map();
  private queue: readonly SshAlias[] = [];
  /** The servers whose `ssh` runs now, one read for each at most, also when an alias leaves the setting and comes back. */
  private readonly inFlight = new Set<SshAlias>();
  private readonly listeners = new Set<() => void>();
  private readonly stopLooking: () => void;

  constructor(private readonly options: ServersOptions) {
    this.stopLooking = options.every(LOOK_MS, () => this.look());
  }

  /** The servers of the setting NOW, in its order; one that was not read yet is there too. */
  view(): readonly ServerState[] {
    return this.options.hosts().map((alias) => this.stateOf(alias));
  }

  onChange(listener: () => void): () => void {
    this.listeners.add(listener);

    return () => { this.listeners.delete(listener); };
  }

  /** Reads each server that is due; nothing while the window has no focus. The listeners are told each time: ages go on. */
  look(): void {
    this.tell();
    if (this.options.focused()) {
      this.ask((state) => waitMs(this.options.refreshMs(), state.failures));
    }
  }

  /** The person asked: every server that was not asked a moment ago, also one with a long wait. */
  refresh(): void {
    this.ask(() => RECENT_MS);
  }

  /** The setting changed: a server taken out is forgotten, a new one is read. */
  hostsChanged(): void {
    const hosts = new Set(this.options.hosts());
    this.states = new Map([...this.states].filter(([alias]) => hosts.has(alias)));
    this.queue = this.queue.filter((alias) => hosts.has(alias));
    this.look();
  }

  dispose(): void {
    this.stopLooking();
    this.queue = [];
    this.listeners.clear();
  }

  private stateOf(alias: SshAlias): ServerState {
    return this.states.get(alias) ?? { alias, reading: false, good: undefined, failure: undefined, failures: 0, startedAt: undefined };
  }

  private ask(wait: (state: ServerState) => number): void {
    const now = this.options.now();
    const due = this.view().filter((state) => !state.reading && !this.inFlight.has(state.alias) && (state.startedAt === undefined || now - state.startedAt >= wait(state)));
    due.forEach((state) => this.replace({ ...state, reading: true }));
    this.queue = [...this.queue, ...due.map((state) => state.alias)];
    this.pump();
  }

  private pump(): void {
    while (this.inFlight.size < MAX_AT_ONCE && this.queue.length > 0) {
      const [alias, ...rest] = this.queue as readonly [SshAlias, ...SshAlias[]];
      this.queue = rest;
      this.inFlight.add(alias);
      void this.readOne(alias).finally(() => {
        this.inFlight.delete(alias);
        this.pump();
      });
    }
  }

  private async readOne(alias: SshAlias): Promise<void> {
    this.replace({ ...this.stateOf(alias), startedAt: this.options.now() });
    const read = await this.options.read(alias).catch((e: unknown): ServerRead => {
      this.options.log(`servers: a read ended with a defect: ${String(e)}`);

      return { kind: 'failed', reason: 'the read ended with a defect; see the log' };
    });
    if (this.options.hosts().includes(alias)) {
      this.replace(this.after(this.stateOf(alias), read));
    }
  }

  private after(state: ServerState, read: ServerRead): ServerState {
    return read.kind === 'answered'
      ? { ...state, reading: false, good: { read, at: this.options.now() }, failure: undefined, failures: 0 }
      : { ...state, reading: false, failure: read.reason, failures: state.failures + 1 };
  }

  private replace(state: ServerState): void {
    this.states = new Map([...this.states, [state.alias, state]]);
    this.tell();
  }

  private tell(): void {
    this.listeners.forEach((listener) => listener());
  }
}
