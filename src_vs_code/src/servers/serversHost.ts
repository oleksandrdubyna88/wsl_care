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

interface ServersOptions {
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
const RECENT_MS = 30_000;
const MAX_AT_ONCE = 3;
export const PATIENT_FAILURES = 3;
const LONGEST_MS = 60 * 60_000;

/** The wait after the newest read: the set one, doubled for each failure from the third on, up to an hour; a longer set one stays. */
export function waitMs(refreshMs: number, failures: number): number {
  const doublings = Math.max(0, failures - PATIENT_FAILURES + 1);

  return doublings === 0 ? refreshMs : Math.max(refreshMs, Math.min(LONGEST_MS, refreshMs * 2 ** doublings));
}

export class ServersHost {
  private states: ReadonlyMap<SshAlias, ServerState> = new Map();
  private queue: readonly SshAlias[] = [];
  /** The servers whose `ssh` runs now, one read for each at most, also when an alias leaves the setting and comes back. */
  private readonly inFlight = new Set<SshAlias>();
  /** The reads whose answer is dropped: a newer one is there, or the alias left the setting meanwhile and can name another server now. */
  private readonly outdated = new Set<SshAlias>();
  private readonly listeners = new Set<() => void>();
  private readonly stopLooking: () => void;
  private disposed = false;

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

  /** How long until a server is asked again without the person; 0 when it is due. Nothing is asked while the window has no focus. */
  nextTryMs({ startedAt, failures }: ServerState): number {
    return startedAt === undefined ? 0 : Math.max(0, startedAt + waitMs(this.options.refreshMs(), failures) - this.options.now());
  }

  /** Reads each server that is due, and tells the listeners when a shown age went on; nothing while the window has no focus. */
  look(): void {
    if (!this.disposed && this.options.focused() && !this.ask((state) => waitMs(this.options.refreshMs(), state.failures))) {
      this.tellAges();
    }
  }

  private tellAges(): void {
    if (this.view().some((state) => state.good !== undefined)) {
      this.tell();
    }
  }

  /** The person asked: every server that was not asked a moment ago, also one with a long wait. */
  refresh(): void {
    this.ask(() => RECENT_MS);
  }

  /** A status that somebody else read just now: the state of a server is one, whoever asked. */
  seen(alias: SshAlias, read: ServerRead): void {
    if (this.options.hosts().includes(alias)) {
      this.forgetOlder(alias);
      this.put({ ...this.after(this.stateOf(alias), read), startedAt: this.options.now() });
      this.tell();
    }
  }

  /** A read that started before this one: its late answer would be shown as the newest. */
  private forgetOlder(alias: SshAlias): void {
    if (this.inFlight.has(alias)) {
      this.outdated.add(alias);
    }
  }

  /** The setting changed: a server taken out is forgotten, a new one is read. */
  hostsChanged(): void {
    const hosts = new Set(this.options.hosts());
    this.states = new Map([...this.states].filter(([alias]) => hosts.has(alias)));
    this.queue = this.queue.filter((alias) => hosts.has(alias));
    [...this.inFlight].filter((alias) => !hosts.has(alias)).forEach((alias) => this.outdated.add(alias));
    this.tell();
    this.look();
  }

  dispose(): void {
    this.disposed = true;
    this.stopLooking();
    this.queue = [];
    this.listeners.clear();
  }

  private stateOf(alias: SshAlias): ServerState {
    return this.states.get(alias) ?? { alias, reading: false, good: undefined, failure: undefined, failures: 0, startedAt: undefined };
  }

  /** Whether a server was due. The listeners are told one time for all of them. */
  private ask(wait: (state: ServerState) => number): boolean {
    const now = this.options.now();
    const due = this.view().filter((state) => !state.reading && !this.inFlight.has(state.alias) && (state.startedAt === undefined || now - state.startedAt >= wait(state)));
    due.forEach((state) => this.put({ ...state, reading: true }));
    this.queue = [...this.queue, ...due.map((state) => state.alias)];
    this.pump();
    if (due.length > 0) {
      this.tell();
    }

    return due.length > 0;
  }

  private pump(): void {
    while (this.inFlight.size < MAX_AT_ONCE && this.queue.length > 0) {
      const [alias, ...rest] = this.queue as readonly [SshAlias, ...SshAlias[]];
      this.queue = rest;
      this.inFlight.add(alias);
      void this.readOne(alias).finally(() => {
        this.inFlight.delete(alias);
        if (this.outdated.delete(alias)) {
          this.look();
        }
        this.pump();
      });
    }
  }

  private async readOne(alias: SshAlias): Promise<void> {
    this.put({ ...this.stateOf(alias), startedAt: this.options.now() });
    const read = await this.options.read(alias).catch((e: unknown): ServerRead => {
      this.options.log(`servers: a read ended with a defect: ${String(e)}`);

      return { kind: 'failed', reason: 'the read ended with a defect; see the log' };
    });
    if (this.options.hosts().includes(alias) && !this.outdated.has(alias)) {
      this.put(this.after(this.stateOf(alias), read));
      this.tell();
    }
  }

  private after(state: ServerState, read: ServerRead): ServerState {
    return read.kind === 'answered'
      ? { ...state, reading: false, good: { read, at: this.options.now() }, failure: undefined, failures: 0 }
      : { ...state, reading: false, failure: read.reason, failures: state.failures + 1 };
  }

  private put(state: ServerState): void {
    this.states = new Map([...this.states, [state.alias, state]]);
  }

  private tell(): void {
    this.listeners.forEach((listener) => listener());
  }
}
