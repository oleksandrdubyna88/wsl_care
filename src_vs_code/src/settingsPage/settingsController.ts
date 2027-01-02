import type { ReadOutcome } from '../client/outcome';
import { AGE_KEY } from '../cleanup/buildFolders';
import type { BuildFoldersView } from '../cleanup/buildFoldersView';
import type { ViewLevel } from '../panel/view';
import { configOutcome } from './effectiveConfig';
import type { Change, ChangeOutcome, SettingsFlow } from './settingsFlow';
import { parseSettingsMessage, type SettingsMessage } from './settingsMessages';
import type { BuildFoldersBlock, SettingsView } from './settingsView';
import { buildFoldersBlock, buildSettingsView, isEditable, type SettingsState } from './settingsViewModel';

/**
 * The Settings page's host side. It shows the settings of the chosen machine and lets the person change those of this WSL.
 *
 * - A picture belongs to one machine. A change made on an older picture, or on a server's, starts nothing.
 * - One change at a time: from the click to the read after the write, a second one starts nothing.
 * - Choosing another machine takes the picture away at once and reads the new one. An answer to an older read is dropped.
 */

export interface SettingsControllerOptions {
  /** The chosen server, or `undefined` for this WSL. */
  readonly server: () => string | undefined;
  /** Which machine and which distribution the page must show now, as one key. */
  readonly machine: () => string;
  /** `config get` of the chosen machine. */
  readonly read: () => Promise<ReadOutcome>;
  /** `status.timerSkips` of the chosen machine, from its last answer. */
  readonly skips: () => unknown;
  /** `bound` says whether the page still shows what the change was made on. */
  readonly flow: (bound: () => boolean) => Pick<SettingsFlow, 'change'>;
  readonly post: (view: SettingsView) => void;
  /** The old build folders of the chosen machine. Their look goes on without the page. */
  readonly buildFolders: {
    readonly view: () => BuildFoldersView | undefined;
    readonly clean: (days: number, distro: string) => Promise<void>;
    readonly forget: () => void;
  };
  readonly postBuildFolders: (block: BuildFoldersBlock | undefined) => void;
  /** Takes the person to that button. */
  readonly showBuildFolders: () => void;
  readonly extensionSettings: () => void;
  /** Opens the page "Log database". */
  readonly logDatabase: () => void;
  /** The page "Cleaning on Windows", which needs the Windows program of this extension and not WSL. */
  readonly windowsCleaning: { readonly possible: () => boolean; readonly open: () => void };
  /** Writes only to `distro`, the one that the page shows. */
  readonly chooseArchiveFolder: (distro: string) => Promise<unknown>;
}

const AGE_IN_USE = 'The old build folders are looked for or cleaned with this age now. Change it when that has ended. Nothing was saved.';
const NO_BUTTON = 'The daemon of this machine can not clean old build folders. Update it, or read again when it answers.';

const EMPTY: SettingsState = { generation: 0, server: undefined, config: undefined, reading: false, busy: false, forbidden: false, unknown: false, notice: '', noticeLevel: 'none', skips: undefined };

const LEVELS: Readonly<Record<ChangeOutcome['kind'], ViewLevel>> = { saved: 'ok', noted: 'warn', nothing: 'none', refused: 'warn', readOnly: 'warn', unknown: 'critical' };

function mayClean(block: BuildFoldersBlock | undefined, days: string): block is BuildFoldersBlock {
  return block?.button?.enabled === true && block.days === days;
}

type Handlers = { readonly [K in SettingsMessage['type']]: (message: Extract<SettingsMessage, { type: K }>) => Promise<void> | void };

export class SettingsController {
  private state: SettingsState = EMPTY;
  private machine = '';
  /** From the click to the read after the write, also when the page shows another machine meanwhile. */
  private working = false;
  private rendered: number | undefined;
  /** The block as the page has it. */
  private posted = '';
  /** The page was opened for the old build folders and has not shown them yet. */
  private wanted = false;
  private readonly handlers: Handlers = {
    ready: () => this.ready(),
    refresh: () => { this.options.buildFolders.forget(); return this.refresh(); },
    extensionSettings: () => { this.options.extensionSettings(); },
    logDatabase: () => { this.options.logDatabase(); },
    windowsCleaning: () => { this.options.windowsCleaning.open(); },
    chooseArchiveFolder: ({ generation }) => this.chooseFolder(generation),
    set: ({ key, value, generation }) => this.change({ key, raw: value }, generation),
    buildFolders: ({ days, generation }) => this.cleanBuildFolders(days, generation),
    reset: ({ key, generation }) => this.change({ key, raw: undefined }, generation),
    rendered: ({ rows }) => { this.rendered = rows; },
  };

  constructor(private readonly options: SettingsControllerOptions) {}

  view(): SettingsView {
    return buildSettingsView(this.state, this.options.buildFolders.view(), this.options.windowsCleaning.possible());
  }

  /** The command of the palette: it opens the page at the button and starts nothing, so the age is always seen first. */
  wantBuildFolders(): void {
    this.wanted = true;
  }

  /** The look or the cleaning went on. Only its block is posted, and only when it changed. */
  buildFoldersChanged(): void {
    const block = buildFoldersBlock(this.state, this.options.buildFolders.view());
    if (this.isNews(block)) {
      this.options.postBuildFolders(block);
    }
  }

  private isNews(block: BuildFoldersBlock | undefined): boolean {
    const before = this.posted;
    this.posted = JSON.stringify(block ?? null);

    return this.posted !== before;
  }

  lastRendered(): number | undefined {
    return this.rendered;
  }

  async receive(raw: unknown): Promise<void> {
    const message = parseSettingsMessage(raw);
    if (message !== undefined) {
      await (this.handlers[message.type] as (message: SettingsMessage) => Promise<void> | void)(message);
    }
  }

  /** Reads the chosen machine again. While a change runs on this picture, the change itself reads. */
  async refresh(): Promise<void> {
    if (!this.working || this.machine !== this.options.machine()) {
      await this.readNow('', 'none');
    }
  }

  /** The chosen machine may be another one now: its settings are read, and the old picture is gone at once. */
  async machineChanged(): Promise<void> {
    if (this.machine !== this.options.machine()) {
      await this.readNow('', 'none');
    }
  }

  closed(): void {
    this.state = { ...EMPTY, generation: this.state.generation + 1 };
    this.machine = '';
  }

  private async ready(): Promise<void> {
    this.options.post(this.view());
    if (this.state.config === undefined && !this.state.reading) {
      await this.refresh();
    }
  }

  private async readNow(notice: string, noticeLevel: ViewLevel): Promise<void> {
    const machine = this.options.machine();
    const config = machine === this.machine ? this.state.config : undefined;
    const generation = this.state.generation + 1;
    this.machine = machine;
    this.show({ ...EMPTY, generation, config, server: this.options.server(), reading: true, busy: this.working, notice: 'Reading the settings…' });
    const read = await this.options.read().then(configOutcome, () => 'The settings could not be read: the extension failed.');
    if (this.state.generation === generation) {
      this.show({ ...this.state, reading: false, skips: this.options.skips(), ...(typeof read === 'string' ? { config: undefined, notice: read, noticeLevel: 'warn' } : { config: read, notice, noticeLevel }) });
    }
  }

  /** Only with the age that the page shows, and only for the machine that it shows. */
  private async cleanBuildFolders(days: string, generation: number): Promise<void> {
    const block = this.view().buildFolders;
    const shown = generation === this.state.generation && this.machine === this.options.machine();
    if (shown && mayClean(block, days)) {
      await this.options.buildFolders.clean(Number(days), block.distro);
    }
  }

  private async change(change: Change, generation: number): Promise<void> {
    const { config } = this.state;
    if (config === undefined || !this.mayChange(generation) || this.ageInUse(change)) {
      return;
    }
    await this.alone('Changing the setting…', async () => this.ended(generation, await this.options.flow(() => this.bound(generation)).change(change, config.distro)));
  }

  /**
   * Runs `work` with every control greyed. It answers whether the page shows its end; when not, the settings are read: the page got
   * another picture meanwhile, which may be older than the write. A fault leaves the page as after an unknown ending.
   */
  private async alone(notice: string, work: () => Promise<boolean>): Promise<void> {
    const { generation } = this.state;
    this.working = true;
    this.show({ ...this.state, busy: true, notice, noticeLevel: 'none' });
    let shown: boolean;
    try {
      shown = await work();
    } catch (error: unknown) {
      this.ended(generation, { kind: 'unknown', sentence: 'It is not known if the change was saved: the extension failed.' });
      throw error;
    } finally {
      this.working = false;
    }
    if (!shown && this.machine !== '') {
      await this.readNow('', 'none');
    }
  }

  private ended(generation: number, outcome: ChangeOutcome): boolean {
    if (this.state.generation !== generation) {
      return false;
    }
    const { kind, sentence, config = this.state.config } = outcome;
    this.show({ ...this.state, generation: generation + 1, config, busy: false, forbidden: kind === 'readOnly', unknown: kind === 'unknown', notice: sentence, noticeLevel: LEVELS[kind] });

    return true;
  }

  /** A look or a cleaning that goes on reads the age again, so it stays until that has ended; the person is told. */
  private ageInUse({ key }: Change): boolean {
    const used = key === AGE_KEY && this.view().buildFolders?.holdsAge === true;
    if (used) {
      this.show({ ...this.state, notice: AGE_IN_USE, noticeLevel: 'warn' });
    }

    return used;
  }

  private mayChange(generation: number): boolean {
    return generation === this.state.generation && isEditable(this.state);
  }

  private bound(generation: number): boolean {
    return this.state.generation === generation && this.machine === this.options.machine() && this.options.server() === undefined;
  }

  /** The archive folder has a flow of its own, which asks and tells by itself. */
  private async chooseFolder(generation: number): Promise<void> {
    const { config } = this.state;
    if (config === undefined || !this.mayChange(generation)) {
      return;
    }
    await this.alone('Choosing the archive folder…', async () => { await this.options.chooseArchiveFolder(config.distro); return false; });
  }

  private show(state: SettingsState): void {
    this.state = state;
    const view = this.view();
    this.isNews(view.buildFolders);
    this.options.post(view);
    if (this.wanted && !state.reading) {
      this.wanted = false;
      this.reached(view);
    }
  }

  private reached({ buildFolders }: SettingsView): void {
    if (buildFolders !== undefined) {
      this.options.showBuildFolders();
    } else if (this.state.config !== undefined) {
      this.show({ ...this.state, notice: NO_BUTTON, noticeLevel: 'warn' });
    }
  }
}
