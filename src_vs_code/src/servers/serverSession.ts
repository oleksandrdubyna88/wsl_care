import type { BuildFoldersView } from '../cleanup/buildFoldersView';
import { CleanupHost } from '../cleanup/cleanupHost';
import type { CleanUi, FlowOutcome } from '../cleanup/cleanFlow';
import type { DurableStore } from '../cleanup/journal';
import { SERVER_ROW_IDS, type RowId } from '../cleanup/rowIds';
import type { OneShot } from '../cleanup/runFollower';
import type { Failure, ReadOutcome, VerbOutcome } from '../client/outcome';
import type { MachineRead, RunRead } from '../client/verbs';
import { list } from '../panel/read';
import type { CleanupControls } from '../panel/view';
import { eligibleRows } from '../panel/timerRows';
import type { Runner } from '../process/runner';
import { CleanupController, type CleanupClient } from '../root/cleanupController';
import type { Numbers } from '../settings/numbers';
import { OutcomeStore, type Snapshot } from '../state/outcomeStore';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import { PATIENT_FAILURES, type ServerState } from './serversHost';
import { serverExitFailure } from './serverFailures';
import { newestOf, outcomeOfRead } from './serversView';
import type { SshAlias } from './sshHosts';
import type { ServerRead } from './sshStatus';
import type { SshCareClient } from './SshCareClient';

/**
 * Check, clean and stop on ONE server: the same steps as in this WSL (`cleanup/`, `root/cleanupController.ts`), with a store,
 * a controller and a journal of its own, so a run of one machine is never followed, shown or stopped as another's.
 *
 * Its clock is the SERVER's: the journal's instants are compared with the instants of the server's history.
 */

export interface SessionOptions {
  readonly ssh: Pick<SshCareClient, 'status' | 'read' | 'body' | 'target'>;
  readonly runner: Runner;
  readonly durable: DurableStore;
  readonly ui: CleanUi;
  readonly timers: OneShot;
  readonly sleep: (ms: number) => Promise<void>;
  readonly focused: () => boolean;
  readonly now: () => number;
  readonly wallNow: () => number;
  readonly numbers: () => Numbers;
  readonly log: (line: string) => void;
  /** Hands a fresh read to the servers' host, which holds the one newest state of each server. */
  readonly seen: (alias: SshAlias, read: ServerRead) => void;
}

/** Each poll is a new connection, so a server is asked less often than this WSL. */
const SERVER_POLL_SECONDS = 10;

/** The longest wait between two looks at a run whose server does not answer. */
const LONGEST_POLL_SECONDS = 300;

/** Doubled from the third failure on: a refused key asked every 10 s would get this computer banned there. */
function pollSeconds(set: number, failures: number): number {
  return Math.max(set, Math.min(LONGEST_POLL_SECONDS, set * 2 ** Math.max(0, failures - PATIENT_FAILURES + 1)));
}

/** Only the rows that may be cleaned on a server are offered: no volumes. */
function forServer(outcome: VerbOutcome): VerbOutcome {
  if (outcome.kind !== 'answered' || outcome.answer.verb !== 'preview') {
    return outcome;
  }
  const { answer } = outcome;

  return { ...outcome, answer: { ...answer, body: { ...answer.body, rows: list(answer.body, 'rows').filter((row) => SERVER_ROW_IDS.includes(String(row.id))) } } };
}

function keyedBy(durable: DurableStore, alias: SshAlias): DurableStore {
  return { get: (key) => durable.get(`${key}.${alias}`), update: (key, value) => durable.update(`${key}.${alias}`, value) };
}

/** Every question and every notice says which server it is about. */
function namedBy(ui: CleanUi, alias: SshAlias): CleanUi {
  return {
    confirm: (modal) => ui.confirm({ ...modal, message: `${alias}: ${modal.message}` }),
    choose: (list) => ui.choose({ ...list, title: `${alias}: ${list.title}` }),
    notify: (level, sentence, actions) => ui.notify(level, `${alias}: ${sentence}`, actions),
  };
}

type Known = Pick<ServerState, 'good' | 'failure'>;

function same(a: Known, b: Known): boolean {
  return a.good === b.good && a.failure === b.failure;
}

const READ_THERE: readonly RunRead['read'][] = ['runs', 'runsShow', 'logs', 'configGet'] satisfies readonly MachineRead['read'][];

function isReadThere(request: RunRead): request is MachineRead {
  return READ_THERE.includes(request.read);
}

export class ServerSession {
  private readonly store = new OutcomeStore();
  private readonly host: CleanupHost;
  private readonly ui: CleanUi;
  private known: Known = { good: undefined, failure: undefined };
  private failures = 0;
  private clockOffsetMs = 0;
  private clockOf: ServerState['good'];
  private previewing: Promise<void> | undefined;
  private disposed = false;

  constructor(private readonly alias: SshAlias, private readonly options: SessionOptions) {
    const { runner, now, sleep, timers, focused, log } = options;
    const numbers = (): Numbers => this.numbers();
    this.ui = namedBy(options.ui, alias);
    this.host = new CleanupHost({
      server: alias, durable: keyedBy(options.durable, alias), outcomes: this.store, ui: this.ui, timers, focused, now, wallNow: () => options.wallNow() + this.clockOffsetMs, numbers: () => this.patientNumbers(),
      controller: new CleanupController({ client: this.client(), runner, now, sleep, numbers, readExit: serverExitFailure }),
      askStatus: () => this.status(), read: (request) => this.read(request), refreshPanel: () => this.previewAfterRun(), log: (line) => log(`${alias}: ${line}`),
    });
  }

  /** The newest state of this server; the buttons are greyed with the reason while its newest read failed. */
  take(state: ServerState): void {
    const known = this.known;
    this.failures = state.failures;
    this.known = { good: state.good, failure: state.failure };
    if (!same(known, state)) {
      this.takeClock(state.good);
      this.takeStatus(newestOf(state));
    }
  }

  controls(): CleanupControls {
    return this.host.controls();
  }

  snapshot(): Snapshot {
    return this.store.snapshot();
  }

  runFullCheck(): Promise<FlowOutcome | undefined> {
    return this.host.runFullCheck(DEFAULT_TARGET);
  }

  /** Of the rows that the page names, those with something to clean that the timer may clean too. */
  clean(rowIds: readonly RowId[]): Promise<FlowOutcome | undefined> {
    const eligible = eligibleRows(this.controls(), this.snapshot()).filter((id) => rowIds.includes(id));
    if (eligible.length === 0) {
      const { reason } = this.controls();
      void this.ui.notify('warn', `Clean is not available: ${reason === '' ? 'there is nothing to clean now' : reason}.`);

      return Promise.resolve(undefined);
    }

    return this.host.clean(eligible, true, DEFAULT_TARGET);
  }

  /** The old build folders of this server, as the Settings page shows them. */
  buildFolders(): BuildFoldersView | undefined {
    return this.host.buildFolders();
  }

  cleanBuildFolders(days: number, distro: string): Promise<void> {
    return this.host.cleanBuildFolders(days, distro);
  }

  forgetBuildFolders(): void {
    this.host.forgetBuildFolders();
  }

  stop(index: number): Promise<FlowOutcome | undefined> {
    return this.host.stop(index, DEFAULT_TARGET);
  }

  /** What a cleanup would free; it only reads. One at a time. */
  refreshPreview(): Promise<void> {
    this.previewing ??= this.askPreview().finally(() => { this.previewing = undefined; });

    return this.previewing;
  }

  /** Follows what the journal holds, also after a reload. */
  start(): void {
    this.host.start();
  }

  onChange(listener: () => void): () => void {
    const stops = [this.host.onChange(listener), this.store.onChange(listener)];

    return () => { stops.forEach((stop) => stop()); };
  }

  dispose(): void {
    this.disposed = true;
    this.host.dispose();
  }

  /** A preview asked before the run ended may still count what the run removed, so its answer is not enough. */
  private async previewAfterRun(): Promise<void> {
    await this.previewing;
    await this.refreshPreview();
  }

  private async askPreview(): Promise<void> {
    if (this.disposed) {
      return;
    }
    this.store.setChecking(true);
    const outcome = await this.options.ssh.body(this.alias, 'preview');
    if (!this.disposed) {
      this.store.set('preview', forServer(outcome));
      this.store.setChecking(false);
    }
  }

  private client(): CleanupClient {
    return { rootTarget: () => Promise.resolve(this.gone() ?? this.options.ssh.target(this.alias)), run: () => this.status() };
  }

  /** A server that left the setting while a question was open: nothing more is started there. */
  private gone(): Failure | undefined {
    return this.disposed ? { kind: 'serverFailed', server: this.alias, reason: 'it is not in the setting wslCare.sshHosts any more; nothing was started' } : undefined;
  }

  private async status(): Promise<VerbOutcome> {
    const gone = this.gone();

    return gone === undefined ? this.taken(await this.options.ssh.status(this.alias)) : { ...gone, verb: 'status' };
  }

  private taken(read: ServerRead): VerbOutcome {
    const gone = this.gone();
    if (gone !== undefined) {
      return { ...gone, verb: 'status' };
    }
    this.options.seen(this.alias, read);

    return outcomeOfRead(this.alias, read);
  }

  private read(request: RunRead): Promise<ReadOutcome> {
    return isReadThere(request) ? this.options.ssh.read(this.alias, request) : Promise.resolve({ kind: 'readRefused', detail: 'only the history and the settings of a server are read', read: request.read });
  }

  private takeStatus(newest: VerbOutcome | undefined): void {
    if (newest !== undefined) {
      this.store.set('status', newest);
    }
  }

  /** The server's clock at the moment of its newest good reading; a failed read says nothing about it. */
  private takeClock(good: ServerState['good']): void {
    const server = Date.parse(String(good?.read.answer.body.sampledAt));
    if (good !== this.clockOf && Number.isFinite(server)) {
      this.clockOffsetMs = server - this.options.wallNow();
    }
    this.clockOf = good;
  }

  private numbers(): Numbers {
    const numbers = this.options.numbers();

    return { ...numbers, followPollSeconds: Math.max(SERVER_POLL_SECONDS, numbers.followPollSeconds) };
  }

  /** For following a run, which has no end while the server does not answer. */
  private patientNumbers(): Numbers {
    const numbers = this.numbers();

    return { ...numbers, followPollSeconds: pollSeconds(numbers.followPollSeconds, this.failures) };
  }
}
