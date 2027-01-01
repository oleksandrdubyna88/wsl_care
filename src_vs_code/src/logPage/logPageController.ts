import type { Failure } from '../client/outcome';
import type { SourceId } from '../client/storeVerbs';
import { failureText } from '../failureText';
import type { TerminalSpec } from '../install/installFlow';
import type { Collector } from '../logDatabase/collector';
import { safeText } from '../panel/format';
import { machineKeyOf, type MachineKey } from '../servers/machines';
import { parseLogPageMessage, type LogPageMessage } from './logPageMessages';
import type { LogPageView } from './logPageView';
import { buildLogPageView, type PageState } from './logPageViewModel';
import { bad, StoreActions, type End, type StoreActionsOptions, type StoreActionsUi } from './storeActions';

/**
 * The host side of the page "Log database". One action at a time: its question and its work. The daemon keeps the writers apart, so the
 * collection goes on meanwhile. It lives as long as the extension: a page that is closed meanwhile loses only the sight of it.
 */

export interface LogPageUi extends StoreActionsUi {
  /** Shows the file in the system's file manager. */
  readonly reveal: (file: string) => void;
  /** Opens the terminal and waits for its end: the exit code, or `undefined` when the person closed it. */
  readonly run: (spec: TerminalSpec) => Promise<number | undefined>;
}

export interface LogPageOptions extends Omit<StoreActionsOptions, 'working'> {
  readonly collector: Pick<Collector, 'view' | 'refresh' | 'look'>;
  readonly ui: LogPageUi;
  readonly copyHours: () => number;
  readonly saveCopyHours: (hours: number) => Promise<void>;
  readonly newIdTerminal: (key: MachineKey, name: string) => Promise<TerminalSpec | Failure>;
  /** Reads the machine's status again. */
  readonly readAgain: (key: MachineKey) => Promise<void>;
  readonly openMachines: () => void;
  /** Opens the Logs page on the history of the machine with this id. */
  readonly showRuns: (id: SourceId) => void;
  readonly wallNow: () => number;
  readonly post: (view: LogPageView) => void;
}

type Handlers = { readonly [K in LogPageMessage['type']]: (message: Extract<LogPageMessage, { readonly type: K }>) => Promise<void> | void };

interface Copied {
  readonly key: MachineKey;
  readonly name: string;
}

const NEW_ID_DETAIL = 'It is a copy of another machine and still has the id of that one, so their runs would be mixed. A terminal opens, and asks for a password when the account there is not root. Nothing else changes there.';

export class LogPageController {
  private state: PageState = { busy: undefined, notice: '', noticeLevel: 'none', renewing: new Set(), reading: false };
  private readonly actions: StoreActions;
  private readonly handlers: Handlers = {
    ready: () => this.refresh(),
    refresh: () => this.refresh(),
    move: () => this.act(() => this.actions.move()),
    openFolder: () => { this.openFolder(); },
    restore: () => this.act(() => this.actions.restore()),
    discard: () => this.act(() => this.actions.askToDiscard()),
    choose: () => this.act(() => this.actions.choose()),
    copy: () => this.act(() => this.actions.copy()),
    stopSharing: () => this.act(() => this.actions.stopSharing()),
    openMachines: () => { this.options.openMachines(); },
    hours: ({ hours }) => this.act(async () => { await this.options.saveCopyHours(hours); return undefined; }),
    renew: ({ key }) => this.renew(key),
    showRuns: ({ id }) => { this.showRuns(id); },
  };

  constructor(private readonly options: LogPageOptions) {
    this.actions = new StoreActions({ ...options, working: (busy) => { this.put({ busy }); } });
  }

  view(): LogPageView {
    const { collector, copier, copyHours, wallNow } = this.options;

    return buildLogPageView({ collector: collector.view(), copier: copier.view(), copyHours: copyHours(), now: wallNow() }, this.state);
  }

  async receive(raw: unknown): Promise<void> {
    const message = parseLogPageMessage(raw);
    if (message !== undefined) {
      await (this.handlers[message.type] as (message: LogPageMessage) => Promise<void> | void)(message);
    }
  }

  /** The collector, the copier or the setting has news. */
  changed(): void {
    this.options.post(this.view());
  }

  async refresh(): Promise<void> {
    if (!this.state.reading) {
      this.put({ reading: true });
      await this.options.collector.refresh().finally(() => { this.put({ reading: false }); });
      void this.options.collector.look();
    }
  }

  private put(change: Partial<PageState>): void {
    this.state = { ...this.state, ...change };
    this.changed();
  }

  /** A second action while one runs, or while its question is open, starts nothing. */
  private async act(action: () => Promise<End | undefined>): Promise<void> {
    if (this.state.busy === undefined) {
      this.put({ busy: '', notice: '', noticeLevel: 'none' });
      const end = await action().catch((error: unknown) => bad(safeText(error instanceof Error ? error.message : String(error))));
      this.put({ busy: undefined });
      this.told(end);
    }
  }

  private told(end: End | undefined): void {
    if (end !== undefined) {
      this.put({ notice: end.line, noticeLevel: end.good ? 'ok' : 'warn' });
    }
  }

  private openFolder(): void {
    const { exists, file } = this.actions.status();
    if (exists) {
      this.options.ui.reveal(file);
    }
  }

  private showRuns(id: SourceId): void {
    const { rows, others } = this.view();
    if ([...rows, ...others].some(({ source }) => source === id)) {
      this.options.showRuns(id);
    }
  }

  /** The machine of that key, when the page offers it a new id. */
  private copied(raw: string): readonly Copied[] {
    return this.view().rows.flatMap((row) => {
      const key = row.action === 'renew' && row.key === raw ? machineKeyOf(raw) : undefined;

      return key === undefined ? [] : [{ key, name: row.name }];
    });
  }

  /** The question is an action of the page; the terminal is not, because it may wait for a password. */
  private async renew(raw: string): Promise<void> {
    const [machine] = this.copied(raw);
    let agreed: Copied | undefined;
    await this.act(async () => {
      const yes = machine !== undefined && await this.options.ui.confirm({ message: `Give ${machine.name} a new id for its run records?`, detail: NEW_ID_DETAIL, confirm: 'Give a new id' });
      // Another window may have given it one while the question was open.
      agreed = yes ? this.copied(raw)[0] : undefined;

      return undefined;
    });
    await (agreed === undefined ? undefined : this.renewNow(agreed));
  }

  private async renewNow({ key, name }: Copied): Promise<void> {
    this.put({ renewing: new Set([...this.state.renewing, key]) });
    const end = await this.newId(key, name).catch((error: unknown) => bad(`${name}: ${safeText(String(error))}`));
    // The id may have changed also when the terminal was closed before its end.
    await this.options.readAgain(key).catch(() => undefined);
    this.put({ renewing: new Set([...this.state.renewing].filter((other) => other !== key)) });
    this.told(end);
  }

  private async newId(key: MachineKey, name: string): Promise<End> {
    const spec = await this.options.newIdTerminal(key, name);
    if ('kind' in spec) {
      return bad(`${name}: no terminal could be opened. ${failureText(spec).sentence}`);
    }
    const code = await this.options.ui.run(spec);
    if (code === 0) {
      return { good: true, line: `${name} has an id of its own now. Its runs are collected soon.` };
    }

    return bad(code === undefined ? `${name}: its terminal was closed before the end, so it is not known if it has a new id` : `${name}: no new id, the terminal ended with code ${code}`);
  }
}
