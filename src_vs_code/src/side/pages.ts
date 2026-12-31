import type { ReadOutcome, VerbOutcome } from '../client/outcome';
import type { HistoryRead } from '../client/verbs';
import type { PageMessage } from '../panel/messages';
import { allowedOn, onPanelChange, panelViewOf, runPageMessage, type PanelActions } from '../panel/panelPart';
import type { PanelView } from '../panel/view';
import { NO_CLEANUP, repairActions, statusNotice } from '../panel/viewModel';
import type { MachineChoice } from '../servers/machineChoice';
import { machinesOf } from '../servers/machines';
import type { ServerState } from '../servers/serversHost';
import { outcomeOf, serverNotice, serverPage } from '../servers/serversView';
import type { SshAlias } from '../servers/sshHosts';
import { switchView, type LogsTab, type SwitchView } from '../servers/switchView';
import type { OutcomeStore, Snapshot } from '../state/outcomeStore';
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
  readonly servers: { readonly view: () => readonly ServerState[]; readonly onChange: (listener: () => void) => () => void };
  readonly readWsl: (request: HistoryRead) => Promise<ReadOutcome>;
  readonly readServer: (alias: SshAlias, request: HistoryRead) => Promise<ReadOutcome>;
  readonly visible: () => boolean;
  /** The monotonic clock, for the age of a server's reading. */
  readonly now: () => number;
  readonly wallNow: () => number;
  readonly log: (line: string) => void;
}

type SideMachine = Omit<SideInput, 'totals' | 'gpu' | 'wallNow'>;

export class Pages {
  private readonly totals: TotalsHost;
  private readonly stops: readonly (() => void)[];

  constructor(private readonly options: PagesOptions) {
    const { store, choice, servers, visible, wallNow } = options;
    this.totals = new TotalsHost({ read: (request) => this.read(request), status: () => this.status(), machine: () => choice.key(), wanted: visible, wallNow });
    this.stops = [store, choice, servers].map((source) => source.onChange(() => this.follow(this.totals.statusChanged())));
  }

  dispose(): void {
    this.stops.forEach((stop) => stop());
  }

  onChange(listener: () => void): () => void {
    const { store, actions, choice, servers } = this.options;
    const stops = [onPanelChange(store, actions, listener), choice.onChange(listener), servers.onChange(listener), this.totals.onChange(listener)];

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

  /** *Refresh*: every machine is asked again, then the totals of the chosen one. */
  refresh(): void {
    this.follow(this.options.actions.refresh().then(() => this.totals.refresh()));
  }

  machines(tab?: LogsTab): SwitchView {
    const { store, servers, choice, now } = this.options;

    return switchView(machinesOf(store.snapshot().status, servers.view(), now()), choice.key(), tab);
  }

  sideView(): SideView {
    const { actions, wallNow } = this.options;

    return buildSideView({ ...this.sideMachine(), totals: this.totals.view(), gpu: actions.gpu(), wallNow: wallNow() });
  }

  /** The *Now* half of the Logs page. */
  nowView(): PanelView {
    const { store, actions, choice, now } = this.options;
    const server = choice.server();

    return server === undefined ? panelViewOf(store, actions) : serverPage(server, now());
  }

  /** What a button of either page asks. */
  page(message: PageMessage): void {
    if (message.type === 'refresh') {
      this.refresh();
    } else if (allowedOn(message, this.options.choice.server() !== undefined)) {
      runPageMessage(message, this.options.actions);
    }
  }

  private snapshot(): Snapshot {
    const server = this.options.choice.server();

    return server === undefined ? this.options.store.snapshot() : { status: outcomeOf(server), preview: undefined, doctor: undefined, checking: server.reading };
  }

  private sideMachine(): SideMachine {
    const { actions, choice, now } = this.options;
    const [server, snapshot] = [choice.server(), this.snapshot()];
    if (server !== undefined) {
      return { server: true, snapshot, ...serverNotice(server, now()), reminders: [], actions: [], controls: { ...NO_CLEANUP, reason: '' } };
    }
    const reminders = actions.reminders();

    return { server: false, snapshot, ...statusNotice(snapshot), reminders, actions: repairActions(snapshot, reminders), controls: actions.cleanup() };
  }

  private follow(work: Promise<void>): void {
    work.catch((e: unknown) => { this.options.log(`side panel: ${String(e)}`); });
  }
}
