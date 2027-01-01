import type { ReadOutcome, VerbOutcome } from '../client/outcome';
import type { HistoryRead } from '../client/verbs';
import type { PageMessage } from '../panel/messages';
import { allowedOn, onPanelChange, panelViewOf, runPageMessage, type PanelActions } from '../panel/panelPart';
import type { ServerSessions } from '../servers/serverSessions';
import type { ServerSession } from '../servers/serverSession';
import type { PanelView } from '../panel/view';
import { NO_CLEANUP, NO_GPU, repairActions, statusNotice } from '../panel/viewModel';
import type { MachineChoice } from '../servers/machineChoice';
import { machinesOf } from '../servers/machines';
import type { ServerState } from '../servers/serversHost';
import { outcomeOf, serverNotice, serverPage } from '../servers/serversView';
import type { SshAlias } from '../servers/sshHosts';
import { switchView, type LogsTab, type SwitchView } from '../servers/switchView';
import { EMPTY, type OutcomeStore, type Snapshot } from '../state/outcomeStore';
import type { SideView } from './sideView';
import { buildSideView, type SideInput } from './sideViewModel';
import { TotalsHost } from './totalsHost';

/**
 * The side panel and the Logs page, as they show the ONE chosen machine: this WSL, or a server. Each view, the history reads
 * and the actions follow the choice here, so no page can show one machine and act on another.
 */

export interface PagesOptions {
  readonly store: OutcomeStore;
  readonly actions: PanelActions;
  readonly choice: MachineChoice;
  readonly servers: { readonly view: () => readonly ServerState[]; readonly refresh: () => void; readonly onChange: (listener: () => void) => () => void };
  /** Check, clean and stop on a server; its changes also redraw the pages. */
  readonly sessions: Pick<ServerSessions, 'of' | 'onChange'>;
  readonly readWsl: (request: HistoryRead) => Promise<ReadOutcome>;
  readonly readServer: (alias: SshAlias, request: HistoryRead) => Promise<ReadOutcome>;
  /** Whether the side panel is seen: only it shows the totals. */
  readonly visible: () => boolean;
  /** The monotonic clock, for the age of a server's reading. */
  readonly now: () => number;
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

type SideMachine = Omit<SideInput, 'totals' | 'wallNow'>;

export class Pages {
  private readonly totals: TotalsHost;
  private readonly stops: readonly (() => void)[];

  constructor(private readonly options: PagesOptions) {
    const { store, choice, servers, visible, wallNow } = options;
    this.totals = new TotalsHost({ read: (request) => this.read(request), status: () => this.status(), machine: () => choice.key(), wanted: visible, wallNow });
    this.stops = [
      ...[store, choice, servers].map((source) => source.onChange(() => this.follow(this.totals.statusChanged()))),
      choice.onChange(() => { this.readChosen(); }),
      servers.onChange(() => { choice.serversChanged(); }),
    ];
  }

  dispose(): void {
    this.stops.forEach((stop) => stop());
  }

  /** Every change that the side panel shows. */
  onChange(listener: () => void): () => void {
    const stops = [this.onMachineChange(listener), this.totals.onChange(listener)];

    return () => { stops.forEach((stop) => stop()); };
  }

  /** The same without the totals, which the Logs page does not show. */
  onMachineChange(listener: () => void): () => void {
    const { store, actions, choice, servers, sessions } = this.options;
    const stops = [onPanelChange(store, actions, listener), choice.onChange(listener), servers.onChange(listener), sessions.onChange(listener)];

    return () => { stops.forEach((stop) => stop()); };
  }

  /** The chosen machine's newest `status`. */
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

    return switchView(machinesOf(store.snapshot().status, servers.view(), now()), choice.key(), tab);
  }

  sideView(): SideView {
    const { wallNow } = this.options;

    return buildSideView({ ...this.sideMachine(), totals: this.totals.view(), wallNow: wallNow() });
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

  private sideMachine(): SideMachine {
    const { actions, choice, now } = this.options;
    const [server, snapshot] = [choice.server(), this.snapshot()];
    if (server !== undefined) {
      return { server: true, snapshot, ...serverNotice(server, now()), reminders: [], actions: [], gpu: NO_GPU, controls: this.session()?.controls() ?? NO_CLEANUP };
    }
    const reminders = actions.reminders();

    return { server: false, snapshot, ...statusNotice(snapshot), reminders, actions: repairActions(snapshot, reminders), gpu: actions.gpu(), controls: actions.cleanup() };
  }

  private follow(work: Promise<void>): void {
    work.catch((e: unknown) => { this.options.log(`side panel: ${String(e)}`); });
  }
}
