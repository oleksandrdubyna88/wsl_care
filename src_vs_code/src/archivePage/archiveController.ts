import type { JsonObject, ReadOutcome, VerbOutcome } from '../client/outcome';
import type { RunRead, WindowsRunRead } from '../client/verbs';
import type { WindowsReadOutcome } from '../client/windowsTasks';
import { failureText } from '../failureText';
import type { ViewLevel } from '../panel/view';
import { ARCHIVE_LIST_CAPABILITY } from '../shared/archiveCapabilities';
import type { CopyState } from '../windowsTasks/tasksState';
import { parseArchiveMessage, type ArchiveMessage, type IndexedMessage } from './archiveMessages';
import { keptIn, listEntries, monthPick, restoreCeiling, selectableId, selectableIds } from './archiveSelection';
import { taskNote, windowsFailure } from './archiveSides';
import type { ArchivePageView, ArchiveSideId } from './archiveView';
import { buildArchiveView, buildSelectionView, listsSessions, monthKey, monthsOf, type ArchiveHostState, type ListState, type MonthGroup, type RestoreFacts } from './archiveViewModel';

/**
 * The Archive page's host side (plan §15s D6, D9, E10.S2a; E10.S2b) — vscode-free, so every decision is tested without a window
 * (`archiveController.test.ts`); `archivePanel.ts` wires it to a real `WebviewPanel`. Of this distribution it makes ONE read, the
 * client's unprivileged `archive list --json` (`client/verbs.ts`); the one change it can start is a *Restore*, handed to the cleanup host.
 *
 * - **Two sides, one on the page.** Each has its own list, open months and notice, and a side is read when the person chooses it. The
 *   answer of a side that is not on the page is held and not drawn, so neither side waits for the other or hides it. One counter numbers
 *   the reads of both, so an index of one side never fits the other. Of Windows `archive list` and `archive status` are read, each
 *   drawn when it answers. What the status of the daemon and a restore change is always about this distribution.
 * - **The read is the host's.** On the page's first `ready` and on *Refresh* — a returning tab is shown what is held and asks
 *   nothing (the Logs page's review C5). A daemon whose newest `status` does not advertise `archive.list` is not asked; the page
 *   says to update it. While `status` has not answered, the daemon is asked and its own refusal shown.
 * - **An answer to an older read is dropped** (a generation count): the newest read wins. The view carries that generation, and
 *   every index message must carry it back (E10.S2b, the S2a own review's #8): an index from an older view is refused, never
 *   applied to a list it was not chosen from.
 * - **A month is opened by its INDEX into the months the host holds**, checked against them here; it is kept open by agent and
 *   month (`monthKey`), so a refreshed list whose indexes moved keeps the same month open. An index the list no longer holds is
 *   told on the page and opens nothing.
 * - **The restore selection is held by ENTRY ID** (E10.S2b, `archiveSelection.ts`), replaced whole on every change; a new list
 *   keeps only the ids it still holds as selectable and says how many it dropped. *Restore* hands the ids as TEXT to the cleanup
 *   host (`options.restore.start`) — this module imports nothing of `root/`; the controller makes them `EntryIds`, the one road in.
 * - **A restore's state is the cleanup host's** (`options.restore.facts`: `status.running` and the journal, so it survives a
 *   reload). When it stops being in flight, the list is read again and the selection cleared — the restored entries then read
 *   *restored*.
 * - **The full session paths are the host's toggle**, off on every open (`ArchiveController` is built per window).
 * - A page message outside the closed set (`archiveMessages.ts`) is dropped before anything happens.
 */

/** The cleanup host's *Restore*, as the page's host sees it — wired by `extension.ts` (`CleanupHost.restore` and its facts). */
export interface ArchiveRestore {
  readonly facts: () => RestoreFacts;
  /** Starts the restore transaction over these entry ids (as text); resolves when its flow ended (handed off, declined, refused). */
  readonly start: (entryIds: readonly string[]) => Promise<unknown>;
}

export interface ArchiveControllerOptions {
  readonly read: (request: RunRead) => Promise<ReadOutcome>;
  /** The newest `status` outcome (the store's): the daemon's capabilities and limits. */
  readonly status: () => VerbOutcome | undefined;
  readonly post: (view: ArchivePageView) => void;
  readonly restore: ArchiveRestore;
  readonly windows: ArchiveWindows;
}

/** The Windows side: the two reads of the bundled exe, and what the Windows tasks' host knows of the staged copy. */
export interface ArchiveWindows {
  readonly read: (request: WindowsRunRead) => Promise<WindowsReadOutcome>;
  readonly copy: () => CopyState;
  /** Looks at the staged copy again; the answer comes through `windowsChanged`. */
  readonly probe: () => void;
}

/** One side as the page's host holds it. */
interface HeldSide {
  list: ListState;
  /** The number of its newest read, from the one counter of both sides; 0 before the first. */
  generation: number;
  /** The open months by `monthKey` — replaced whole on every change, never edited (the code round's #1). */
  expanded: ReadonlySet<string>;
  notice: string;
  noticeLevel: ViewLevel;
  /** The read in flight, shared by every Refresh until it ends. */
  reading: Promise<void> | undefined;
  /** `archive status` of Windows; this distribution's is on the page Logs. */
  status: WindowsReadOutcome | undefined;
}

type Sides = { readonly [S in ArchiveSideId]: HeldSide };

function newSide(): HeldSide {
  return { list: IDLE, generation: 0, expanded: new Set<string>(), notice: '', noticeLevel: 'none', reading: undefined, status: undefined };
}

const NOT_HERE = 'Sessions of Windows are not restored from this page — the help says how to do it in a terminal.';
const UNSUPPORTED = 'This daemon does not list its archive (archive.list) — update the daemon to browse it here.';
const STALE_INDEX = 'The archive list changed since the page was drawn — try again on the list shown now.';
const NO_CEILING = 'This daemon does not say how many sessions one restore takes — update the daemon to restore from here.';

const IDLE: ListState = { kind: 'idle' };
const READING: ListState = { kind: 'reading' };

function statusBody(status: VerbOutcome | undefined): JsonObject | undefined {
  return status?.kind === 'answered' && status.answer.verb === 'status' ? status.answer.body : undefined;
}

/** Whether the newest `status` says the daemon cannot list — `false` while no status answered (the daemon is then asked). */
function cannotList(status: VerbOutcome | undefined): boolean {
  const capabilities = statusBody(status)?.capabilities;

  return Array.isArray(capabilities) && !capabilities.includes(ARCHIVE_LIST_CAPABILITY);
}

function stateOf(outcome: ReadOutcome): ListState {
  return outcome.kind === 'read' ? { kind: 'read', distro: outcome.distro, body: outcome.body } : { kind: 'failed', sentence: failureText(outcome).sentence };
}

function windowsStateOf(outcome: WindowsReadOutcome): ListState {
  return outcome.kind === 'read' ? { kind: 'read', body: outcome.body } : { kind: 'failed', sentence: windowsFailure(outcome) };
}

/** What a new list dropped from the selection, said — or '' when it dropped nothing. */
function droppedNotice(dropped: number): string {
  if (dropped === 0) {
    return '';
  }

  return dropped === 1 ? '1 selected session can no longer be restored and was taken out of the selection.' : `${dropped} selected sessions can no longer be restored and were taken out of the selection.`;
}

function notSelectable(entry: unknown): string {
  return entry === undefined ? 'The archive no longer lists that session — Refresh to see what it holds now.' : 'That session cannot be restored from here — only verified sessions removed at their source can.';
}

/** What *Select month* says when it took fewer than the month offered — or ''. */
function cutNotice(pick: { readonly added: readonly string[]; readonly offered: number }, ceiling: number): string {
  return pick.added.length < pick.offered ? `That month holds ${pick.offered} sessions to restore; the newest ${pick.added.length} were selected — one restore takes at most ${ceiling}.` : '';
}

/** "select fewer" when the selection is past the ceiling — or ''. */
function overCeiling(size: number, ceiling: number | undefined): string {
  return ceiling !== undefined && size > ceiling ? `One restore takes at most ${ceiling} — select fewer.` : '';
}

const MONTH_GONE = 'The archive no longer lists that month — Refresh to see what it holds now.';

export class ArchiveController {
  private sides: Sides = { wsl: newSide(), windows: newSide() };
  private shown: ArchiveSideId = 'wsl';
  /** The reads of both sides so far. */
  private reads = 0;
  /** The selected entry ids (E10.S2b) — replaced whole on every change, never edited. */
  private selection: ReadonlySet<string> = new Set<string>();
  private pathsShown = false;
  private rendered: number | undefined;
  /** A restore was in flight at the last look — its end reads the list again (E10.S2b). */
  private restoring = false;
  /** The selection bar last posted — a restore fact that changes nothing on the page posts nothing. */
  private postedSelection = '';
  /** What the page last said about the Windows archive task. */
  private postedTask = '';
  /** *Restore* was pressed and the daemon's preview is not back yet (the code round's #1): page-local, optimistic only. */
  private starting = false;

  constructor(private readonly options: ArchiveControllerOptions) {}

  /** The side on the page. */
  private get held(): HeldSide {
    return this.sides[this.shown];
  }

  view(): ArchivePageView {
    return buildArchiveView(this.state());
  }

  /**
   * The panel was closed (own review #2): the next page starts afresh — the held answer, the open months, the selection and the
   * paths toggle are dropped, so its `ready` reads the list again and the full session paths are off on every open. A read still
   * in flight is dropped too (its side is no longer held). The next page starts with this distribution.
   */
  pageClosed(): void {
    this.sides = { wsl: newSide(), windows: newSide() };
    this.shown = 'wsl';
    this.selection = new Set<string>();
    this.pathsShown = false;
  }

  lastRendered(): number | undefined {
    return this.rendered;
  }

  /**
   * The store's `status` changed (own review #3): the capability gate follows it — a daemon that now advertises `archive.list` is
   * read, one that no longer does ends the held list; any other change leaves the page as it is (no rebuild, no lost focus) unless
   * the restore's state moved (`restoreChanged`).
   */
  statusChanged(): Promise<void> {
    const cannot = cannotList(this.options.status());
    const said = this.sides.wsl.list.kind === 'unsupported';
    if (cannot === said) {
      return this.restoreChanged();
    }

    return cannot ? Promise.resolve(this.unsupported()) : this.refreshSide('wsl');
  }

  /** The Windows tasks' host looked at the staged copy: the page is posted only when it says something else about the task now. */
  windowsChanged(): void {
    if (this.shown === 'windows' && this.held.list.kind !== 'idle' && this.taskNote() !== this.postedTask) {
      this.post();
    }
  }

  private taskNote(): string {
    return taskNote(this.options.windows.copy(), listsSessions(this.sides.windows.list));
  }

  /**
   * The cleanup host's restore facts may have moved (E10.S2b) — a run started or ended, the controls greyed. A restore that was in
   * flight and no longer is reads the list again and clears the selection; otherwise the page is posted only when its selection bar
   * changed. Nothing is read while no page holds a list (a closed page reads afresh on its `ready`).
   */
  restoreChanged(): Promise<void> {
    if (this.restoreEnded()) {
      this.selection = new Set<string>();
      return this.readAfterRestore();
    }
    if (this.held.list.kind !== 'idle' && JSON.stringify(buildSelectionView(this.state())) !== this.postedSelection) {
      this.post();
    }

    return Promise.resolve();
  }

  /**
   * The list read after a restore ended — AFTER a read already in flight, never sharing it (own review #4): that read may have been
   * answered before the index recorded the restore.
   */
  private readAfterRestore(): Promise<void> {
    const side = this.sides.wsl;
    // A page closed in the meantime holds another side, and nothing is read for it.
    const again = (): Promise<void> => (this.sides.wsl === side ? this.refreshSide('wsl') : Promise.resolve());

    return side.reading === undefined ? again() : side.reading.then(again);
  }

  /** A restore was in flight at the last look and is no longer, on a page that holds a list — the remembered state moved on. */
  private restoreEnded(): boolean {
    const inFlight = this.options.restore.facts().inFlight;
    const ended = this.restoring && !inFlight;
    this.restoring = inFlight;

    return ended && this.sides.wsl.list.kind !== 'idle';
  }

  /** A message from the page: anything outside the closed set is dropped here, before anything starts. */
  receive(raw: unknown): Promise<void> {
    const message = parseArchiveMessage(raw);

    return message === undefined ? Promise.resolve() : this.handle(message);
  }

  /**
   * Reads the side on the page again — *Refresh*, the first `ready`, the page opened from the panel, or a restore's end. A read already in
   * flight is SHARED, never doubled (own review #5: each read is a `wsl.exe` with a 630 s ceiling, and a reader stuck on a stalled
   * share is not freed by killing it).
   */
  refresh(): Promise<void> {
    return this.refreshSide(this.shown);
  }

  private refreshSide(id: ArchiveSideId): Promise<void> {
    if (id === 'wsl' && cannotList(this.options.status())) {
      this.unsupported();
      return Promise.resolve();
    }
    const side = this.sides[id];
    side.reading ??= this.read[id](side).finally(() => { side.reading = undefined; });

    return side.reading;
  }

  private readonly read: { readonly [S in ArchiveSideId]: (side: HeldSide) => Promise<void> } = {
    wsl: (side) => this.readWsl(side),
    windows: (side) => this.readWindows(side),
  };

  /** A new read of `side` begins; `settle` takes an answer only while that read is its newest, and posts when the side is on the page. */
  private begin(id: ArchiveSideId, side: HeldSide): (take: () => void) => void {
    const generation = ++this.reads;
    Object.assign(side, { generation, list: READING, status: undefined, notice: '', noticeLevel: 'none' } satisfies Partial<HeldSide>);
    this.postFor(id);

    return (take) => {
      if (this.sides[id] === side && side.generation === generation) {
        take();
        this.postFor(id);
      }
    };
  }

  private async readWsl(side: HeldSide): Promise<void> {
    const settle = this.begin('wsl', side);
    const outcome = await this.options.read({ read: 'archiveList' });
    settle(() => { this.hold(side, stateOf(outcome)); });
  }

  /** The list can wait for a slow share, the state is local: each is drawn when it answers, and one that fails hides nothing. */
  private async readWindows(side: HeldSide): Promise<void> {
    const { read, probe } = this.options.windows;
    const settle = this.begin('windows', side);
    probe();
    await Promise.all([
      read({ read: 'archiveList' }).then((outcome) => { settle(() => { side.list = windowsStateOf(outcome); }); }),
      read({ read: 'archiveStatus' }).then((outcome) => { settle(() => { side.status = outcome; }); }),
    ]);
  }

  /** A new list replaces the held one: the selection keeps the ids it still holds as selectable, and the dropped ones are said. */
  private hold(side: HeldSide, list: ListState): void {
    side.list = list;
    const { kept, dropped } = list.kind === 'read' ? keptIn(this.selection, list.body) : { kept: new Set<string>(), dropped: 0 };
    this.selection = kept;
    side.notice = droppedNotice(dropped);
    side.noticeLevel = side.notice === '' ? 'none' : 'warn';
  }

  /** The daemon cannot list: said once, as the page's note; a read in flight is dropped (own review #7: its generation is past). */
  private unsupported(): void {
    Object.assign(this.sides.wsl, { generation: ++this.reads, list: { kind: 'unsupported', reason: UNSUPPORTED } } satisfies Partial<HeldSide>);
    this.postFor('wsl');
  }

  private handle(message: ArchiveMessage): Promise<void> {
    const handlers: { readonly [K in ArchiveMessage['type']]: (m: Extract<ArchiveMessage, { type: K }>) => Promise<void> } = {
      ready: () => this.shownOrRead(),
      side: (m) => this.choose(m.side),
      refresh: () => this.refresh(),
      showPaths: () => this.paths(true),
      hidePaths: () => this.paths(false),
      expandMonth: (m) => this.current(m, () => this.month(m.index, true)),
      collapseMonth: (m) => this.current(m, () => this.month(m.index, false)),
      selectMonth: (m) => this.current(m, () => this.restorable(() => this.selectMonth(m.index))),
      toggleEntry: (m) => this.current(m, () => this.restorable(() => this.toggleEntry(m.index))),
      clearSelection: () => this.restorable(() => this.selected(new Set<string>())),
      restore: () => this.restorable(() => this.restore()),
      rendered: (m) => { this.rendered = m.blocks; return Promise.resolve(); },
    };

    return (handlers[message.type] as (m: ArchiveMessage) => Promise<void>)(message);
  }

  /** What is held of the side on the page is drawn; only a side that nobody read yet is read. */
  private shownOrRead(): Promise<void> {
    return this.held.list.kind === 'idle' ? this.refresh() : this.posted();
  }

  private choose(side: ArchiveSideId): Promise<void> {
    if (side === this.shown) {
      return Promise.resolve();
    }
    this.shown = side;

    return this.shownOrRead();
  }

  /** The restore and its selection belong to this distribution; the page of Windows has no such button, and the host refuses it too. */
  private restorable(apply: () => Promise<void>): Promise<void> {
    return this.shown === 'wsl' ? apply() : this.refused(NOT_HERE);
  }

  /** An index message from the view of the list held NOW — or refused, told, and nothing applied. */
  private current(message: IndexedMessage, apply: () => Promise<void>): Promise<void> {
    if (message.generation !== this.held.generation) {
      this.tell(STALE_INDEX);
      return Promise.resolve();
    }

    return apply();
  }

  private paths(shown: boolean): Promise<void> {
    this.pathsShown = shown;

    return this.posted();
  }

  /** Opens or closes the month at `index` of the months the host holds NOW — by its agent and month, never by the index. */
  private month(index: number, open: boolean): Promise<void> {
    const group = this.monthAt(index);
    if (group === undefined) {
      this.tell(MONTH_GONE);
      return Promise.resolve();
    }
    const key = monthKey(group.agent, group.month);
    const { expanded } = this.held;
    this.held.expanded = open ? new Set([...expanded, key]) : new Set([...expanded].filter((k) => k !== key));

    return this.posted();
  }

  // ---- the restore selection (E10.S2b) ----

  /** How many entries one restore takes now — `undefined` while no list is held or it does not say. */
  private ceiling(): number | undefined {
    const { list } = this.sides.wsl;

    return list.kind === 'read' ? restoreCeiling(list.body, statusBody(this.options.status())) : undefined;
  }

  private monthAt(index: number): MonthGroup | undefined {
    const { list } = this.held;

    return list.kind === 'read' ? monthsOf(list.body)[index] : undefined;
  }

  private entryAt(index: number): Readonly<Record<string, unknown>> | undefined {
    const { list } = this.sides.wsl;

    return list.kind === 'read' ? listEntries(list.body)[index] : undefined;
  }

  /** Selects or unselects the entry at `index` of the entries the host holds NOW — by its id. */
  private toggleEntry(index: number): Promise<void> {
    const entry = this.entryAt(index);
    const id = entry === undefined ? undefined : selectableId(entry);
    if (id === undefined) {
      return this.refused(notSelectable(entry));
    }

    return this.selection.has(id) ? this.selected(new Set([...this.selection].filter((s) => s !== id))) : this.added(id);
  }

  /** One more id in the selection — or why there is no room. */
  private added(id: string): Promise<void> {
    const full = this.fullBecause();

    return full === '' ? this.selected(new Set([...this.selection, id])) : this.refused(full);
  }

  /** Why nothing more can be selected — '' while there is room. */
  private fullBecause(): string {
    const ceiling = this.ceiling();
    if (ceiling === undefined) {
      return NO_CEILING;
    }

    if (this.options.restore.facts().inFlight) {
      return 'A restore is running — select again when it ends.';
    }

    return this.selection.size >= ceiling ? `One restore takes at most ${ceiling} — restore or clear the ones selected first.` : '';
  }

  /** *Select month*: the month's selectable sessions not yet selected — all of them, or the newest that fit the room left. */
  private selectMonth(index: number): Promise<void> {
    const group = this.monthAt(index);
    const ceiling = this.ceiling();
    if (group === undefined || ceiling === undefined) {
      return this.refused(group === undefined ? MONTH_GONE : NO_CEILING);
    }

    return this.pickMonth(group, ceiling);
  }

  private pickMonth(group: MonthGroup, ceiling: number): Promise<void> {
    const pick = monthPick(group.entries, this.selection, ceiling - this.selection.size);
    if (pick.added.length === 0) {
      return this.refused(pick.offered === 0 ? 'That month holds no session left to select for a restore.' : `One restore takes at most ${ceiling} — restore or clear the ones selected first.`);
    }
    this.selection = new Set([...this.selection, ...pick.added]);
    Object.assign(this.held, { notice: cutNotice(pick, ceiling), noticeLevel: 'none' } satisfies Partial<HeldSide>);

    return this.posted();
  }

  /** *Restore*: the selected ids, in the list's order, handed to the cleanup host — or why not, told. */
  private async restore(): Promise<void> {
    const why = this.restoreRefusal();
    if (why !== '') {
      return this.refused(why);
    }
    const { list } = this.sides.wsl;
    const ids = list.kind === 'read' ? selectableIds(listEntries(list.body)).filter((id) => this.selection.has(id)) : [];
    this.starting = true;
    this.post();
    try {
      await this.options.restore.start(ids);
    } finally {
      this.starting = false;
    }

    return this.restoreChanged();
  }

  private restoreRefusal(): string {
    const ceiling = this.ceiling();
    const facts = this.options.restore.facts();
    const over = overCeiling(this.selection.size, ceiling);
    const reasons: readonly [boolean, string][] = [
      [this.sides.wsl.list.kind !== 'read', 'Read the archive first.'],
      [ceiling === undefined, NO_CEILING],
      [this.selection.size === 0, 'Select at least one session to restore.'],
      [over !== '', over],
      [this.starting, 'A restore is already being previewed — its modal opens when the daemon answers.'],
      [facts.inFlight, 'A restore is already running.'],
      [facts.blocker !== '', `Restore is not available: ${facts.blocker}.`],
    ];

    return reasons.find(([holds]) => holds)?.[1] ?? '';
  }

  private selected(selection: ReadonlySet<string>): Promise<void> {
    this.selection = selection;
    this.held.notice = '';

    return this.posted();
  }

  private refused(sentence: string): Promise<void> {
    this.tell(sentence);

    return Promise.resolve();
  }

  private tell(sentence: string): void {
    Object.assign(this.held, { notice: sentence, noticeLevel: 'warn' } satisfies Partial<HeldSide>);
    this.post();
  }

  private posted(): Promise<void> {
    this.post();

    return Promise.resolve();
  }

  /** A change of the side that is not on the page is held, and drawn when the person chooses it. */
  private postFor(id: ArchiveSideId): void {
    if (id === this.shown) {
      this.post();
    }
  }

  private post(): void {
    const view = this.view();
    this.postedTask = this.taskNote();
    this.postedSelection = JSON.stringify(view.selection);
    this.options.post(view);
  }

  private state(): ArchiveHostState {
    const { list, generation, expanded, notice, noticeLevel } = this.held;

    return {
      side: this.shown, windows: { status: this.sides.windows.status, copy: this.options.windows.copy() },
      list, generation, expanded, selection: this.selection, ceiling: this.ceiling(), restore: this.options.restore.facts(), starting: this.starting,
      pathsShown: this.pathsShown, notice, noticeLevel,
    };
  }
}
