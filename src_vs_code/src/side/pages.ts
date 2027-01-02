import type { ReadOutcome, VerbOutcome } from '../client/outcome';
import type { HistoryRead } from '../client/verbs';
import type { PageMessage } from '../panel/messages';
import { allowedOn, onPanelChange, panelViewOf, runPageMessage, type PanelActions } from '../panel/panelPart';
import type { ServerSessions } from '../servers/serverSessions';
import type { ServerSession } from '../servers/serverSession';
import type { PanelView } from '../panel/view';
import { NO_CLEANUP, repairActions, statusNotice } from '../panel/viewModel';
import type { MachineChoice } from '../servers/machineChoice';
import { machinesOf, serverKey, THIS_WSL } from '../servers/machines';
import type { ServerState } from '../servers/serversHost';
import { newestOf, outcomeOf, serverPage } from '../servers/serversView';
import type { SshAlias } from '../servers/sshHosts';
import { switchView, type LogsTab, type SwitchView } from '../servers/switchView';
import { EMPTY, type OutcomeStore, type Snapshot } from '../state/outcomeStore';
import { capital } from '../text/format';
import { LastAnswers } from './lastAnswers';
import type { OldFigures, SideProblem, SideView } from './sideView';
import { buildSideView, type SideInput } from './sideViewModel';
import { TotalsHost } from './totalsHost';

/**
 * The side panel and the Logs page, as they show the ONE chosen machine: this WSL, or a server. Each view, the history reads
 * and the actions follow the choice here, so no page can show one machine and act on another.
 */

interface PagesOptions {
  readonly store: OutcomeStore;
  readonly actions: PanelActions;
  readonly choice: MachineChoice;
  readonly servers: { readonly view: () => readonly ServerState[]; readonly refresh: () => void; readonly nextTryMs: (state: ServerState) => number; readonly onChange: (listener: () => void) => () => void };
  /** Check, clean and stop on a server; its changes also redraw the pages. */
  readonly sessions: Pick<ServerSessions, 'of' | 'onChange'>;
  readonly readWsl: (request: HistoryRead) => Promise<ReadOutcome>;
  readonly readServer: (alias: SshAlias, request: HistoryRead) => Promise<ReadOutcome>;
  /** Whether the side panel is seen: only it shows the totals. */
  readonly visible: () => boolean;
  /** The monotonic clock, for the age of a reading. */
  readonly now: () => number;
  /** The ages on the page go on also while nothing changes. */
  readonly every: (ms: number, run: () => void) => () => void;
  readonly wallNow: () => number;
  readonly log: (line: string) => void;
}

type ServerActions = { readonly [K in PageMessage['type']]?: (session: ServerSession, message: Extract<PageMessage, { type: K }>) => Promise<unknown> };

/** The buttons that act on a chosen server. */
const ON_THE_SERVER: ServerActions = {
  runFullCheck: (session) => session.runFullCheck(),
  clean: (session, { rowIds }) => session.clean(rowIds),
  cleanSelected: (session, { rowIds }) => session.clean(rowIds),
  stop: (session, { index }) => session.stop(index),
};

function serverAction(message: PageMessage, session: ServerSession): Promise<unknown> | undefined {
  return (ON_THE_SERVER[message.type] as ((session: ServerSession, message: PageMessage) => Promise<unknown>) | undefined)?.(session, message);
}

type SideMachine = Omit<SideInput, 'totals' | 'wallNow' | 'gpu'>;

const AGE_MS = 30_000;

const NO_PROBLEM: SideProblem = { title: '', text: '', level: 'none', next: '' };

function oldOf(failed: boolean, reading: boolean): OldFigures {
  if (failed) {
    return 'failed';
  }

  return reading ? 'reading' : 'no';
}

function inMinutes(ms: number): string {
  const minutes = Math.ceil(ms / 60_000);

  return minutes < 2 ? 'The next try is in a minute or less.' : `The next try is in ${minutes} minutes.`;
}

export class Pages {
  private readonly totals: TotalsHost;
  private readonly answers: LastAnswers;
  /** The last preview that each server answered. */
  private previews: ReadonlyMap<SshAlias, VerbOutcome> = new Map();
  private readonly ageListeners = new Set<() => void>();
  private readonly stops: readonly (() => void)[];

  constructor(private readonly options: PagesOptions) {
    const { store, choice, servers, sessions, visible, now, wallNow, every } = options;
    this.answers = new LastAnswers(store.snapshot(), now());
    this.totals = new TotalsHost({ read: (request) => this.read(request), status: () => this.newest(), machine: () => choice.key(), wanted: visible, wallNow });
    this.stops = [
      store.onChange(() => { this.takeWsl(); }),
      servers.onChange(() => { this.forgetServers(); }),
      sessions.onChange(() => { this.takePreviews(); }),
      ...[store, servers].map((source) => source.onChange(() => this.follow(this.totals.statusChanged()))),
      choice.onChange(() => { this.readChosen(); }),
      servers.onChange(() => { choice.serversChanged(); }),
      every(AGE_MS, () => { this.ageListeners.forEach((listener) => { listener(); }); }),
    ];
  }

  dispose(): void {
    this.stops.forEach((stop) => stop());
  }

  /** Every change that the side panel shows. */
  onChange(listener: () => void): () => void {
    const stops = [this.onMachineChange(listener), this.totals.onChange(listener), this.onAge(listener)];

    return () => { stops.forEach((stop) => stop()); };
  }

  /** Time went on: the line of the chosen machine says another age. */
  onAge(listener: () => void): () => void {
    this.ageListeners.add(listener);

    return () => { this.ageListeners.delete(listener); };
  }

  /** The same without the totals, which the Logs page does not show. */
  onMachineChange(listener: () => void): () => void {
    const { store, actions, choice, servers, sessions } = this.options;
    const stops = [onPanelChange(store, actions, listener), choice.onChange(listener), servers.onChange(listener), sessions.onChange(listener)];

    return () => { stops.forEach((stop) => stop()); };
  }

  /** The chosen machine's last `status`: a server's old answer also while it does not answer. */
  status(): VerbOutcome | undefined {
    return this.snapshot().status;
  }

  read(request: HistoryRead): Promise<ReadOutcome> {
    const server = this.options.choice.server();

    return server === undefined ? this.options.readWsl(request) : this.options.readServer(server.alias, request);
  }

  /** *Refresh* asks the chosen machine again, and the servers whose last read is not recent. The totals do not wait for the slow parts. */
  refresh(): void {
    this.refreshMachine();
    if (this.options.visible()) {
      this.follow(this.totals.refresh());
    }
  }

  machines(tab?: LogsTab): SwitchView {
    const { store, servers, choice, now } = this.options;

    return switchView(machinesOf(this.answers.reading(), this.answers.newestReadings(store.snapshot()), servers.view(), now()), choice.key(), tab);
  }

  sideView(): SideView {
    const { actions, choice, wallNow } = this.options;
    const server = choice.server();

    return buildSideView({ ...(server === undefined ? this.sideWsl() : this.sideServer(server)), gpu: actions.gpu(), totals: this.totals.view(), wallNow: wallNow() });
  }

  /** The *Now* half of the Logs page. */
  nowView(): PanelView {
    const { store, actions, choice, now } = this.options;
    const server = choice.server();

    return server === undefined ? panelViewOf(store, actions) : serverPage(server, now(), this.snapshot().preview);
  }

  /** What a button of either page asks. */
  page(message: PageMessage): void {
    if (message.type === 'refresh') {
      this.refresh();
    } else if (!this.onServer(message) && allowedOn(message, this.options.choice.server() !== undefined)) {
      runPageMessage(message, this.options.actions);
    }
  }

  /** A button that acts on the chosen SERVER: its own session does it. The page names only rows and an index. */
  private onServer(message: PageMessage): boolean {
    const session = this.session();
    const act = session === undefined ? undefined : serverAction(message, session);
    if (act !== undefined) {
      this.follow(act.then(() => undefined));
    }

    return act !== undefined;
  }

  private session(): ServerSession | undefined {
    const server = this.options.choice.server();

    return server === undefined ? undefined : this.options.sessions.of(server.alias);
  }

  /** This WSL's round also asks the servers (`panelRefresh` in `extension.ts`); a chosen server's leaves this WSL alone. */
  private refreshMachine(): void {
    if (this.options.choice.server() === undefined) {
      this.follow(this.options.actions.refresh());
    } else {
      this.options.servers.refresh();
      this.follow(this.session()?.refreshPreview() ?? Promise.resolve());
    }
  }

  /** A machine that was just chosen: this WSL is asked only when its slow parts were never read. */
  private readChosen(): void {
    if (this.options.visible()) {
      this.follow(this.totals.chosen());
    }
    if (this.options.choice.server() !== undefined || this.options.store.snapshot().preview === undefined) {
      this.refreshMachine();
    }
  }

  private snapshot(): Snapshot {
    const server = this.options.choice.server();

    if (server === undefined) {
      return this.options.store.snapshot();
    }
    const { preview, checking } = this.session()?.snapshot() ?? EMPTY;

    return { status: outcomeOf(server), preview, doctor: undefined, checking };
  }

  /** What the newest read of the chosen machine ended in, without the last good answer of a server that fails now. */
  private newest(): VerbOutcome | undefined {
    const server = this.options.choice.server();

    return server === undefined ? this.options.store.snapshot().status : newestOf(server);
  }

  private takeWsl(): void {
    if (this.answers.take(this.options.store.snapshot(), this.options.now())) {
      this.totals.keep((machine) => machine !== THIS_WSL);
    }
  }

  /** A server that left the setting is forgotten: its alias can name another server when it comes back. */
  private forgetServers(): void {
    const aliases = this.options.servers.view().map((state) => state.alias);
    const known = new Set<string>([THIS_WSL, ...aliases.map(serverKey)]);
    this.totals.keep((machine) => known.has(machine));
    this.previews = new Map([...this.previews].filter(([alias]) => aliases.includes(alias)));
  }

  private takePreviews(): void {
    const answered = this.options.servers.view().flatMap(({ alias }) => {
      const preview = this.options.sessions.of(alias)?.snapshot().preview;

      return preview?.kind === 'answered' ? [[alias, preview] as const] : [];
    });
    this.previews = new Map([...this.previews, ...answered]);
  }

  private sideWsl(): SideMachine {
    const { store, actions } = this.options;
    const [snapshot, reminders, { failure, reading }] = [store.snapshot(), actions.reminders(), this.answers.reading()];
    const failed = failure !== '';
    const { notice, noticeLevel } = statusNotice(snapshot);

    return {
      server: false, snapshot, newest: this.answers.newestReadings(snapshot), shown: { ...this.answers.shown(), ...(failed ? {} : { preview: snapshot.preview }) }, failed, old: oldOf(failed, reading),
      problem: failed ? { title: failure, text: notice, level: noticeLevel, next: '' } : NO_PROBLEM, reminders, actions: repairActions(snapshot, reminders), controls: actions.cleanup(),
    };
  }

  private sideServer(server: ServerState): SideMachine {
    const [snapshot, controls, failed] = [this.snapshot(), this.session()?.controls() ?? NO_CLEANUP, server.failure !== undefined];
    const preview = failed ? this.previews.get(server.alias) : snapshot.preview;

    return { server: true, snapshot, newest: undefined, shown: { status: snapshot.status, preview }, failed, old: oldOf(failed, server.reading), problem: this.problemOf(server), reminders: [], actions: [], controls };
  }

  private problemOf(server: ServerState): SideProblem {
    const { alias, failure, reading } = server;

    return failure === undefined ? NO_PROBLEM : { title: `${alias} does not answer`, text: `${capital(failure)}.`, level: 'warn', next: reading ? '' : inMinutes(this.options.servers.nextTryMs(server)) };
  }

  private follow(work: Promise<void>): void {
    work.catch((e: unknown) => { this.options.log(`side panel: ${String(e)}`); });
  }
}
