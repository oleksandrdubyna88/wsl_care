import type { ReadOutcome } from '../client/outcome';
import type { RunRead } from '../client/verbs';
import type { HeldPreview, PreviewOutcome } from '../root/rootOutcome';
import type { DistroTarget } from '../wsl/distroTarget';
import type { CleanFlow, Confirmed } from './cleanFlow';
import { entryTarget, type CleanupJournal, type DurableStore, type JournalEntry } from './journal';
import { LookAndClean, settingsOf, type Ask, type LookRequest, type LookSpec, type ShownSettings, type Told } from './lookAndClean';
import type { Notice, NoticeLevel } from './resultText';
import { parseRunShow } from './runAnswers';
import type { OneShot, RunResult } from './runFollower';
import { runWordsOf } from './runWords';
import { CleanAll, noteLines, type AllNote, type AllState } from './wslcAll';
import { endOf, endOfShow, type PartEnd } from './wslcEnds';
import { judgedPart, movedSettings, NOTHING_TICKED, partList, WSLC_IDS, wslcModal, type WslcId } from './wslcParts';
import { wslcView, type LastPart, type WslcButtonId, type WslcFacts, type WslcView } from './wslcView';

/** The buttons of the three cleanups of WSL containers and of all three, over the one road of every cleanup (`cleanFlow.ts`). */

export interface WslcOptions {
  readonly preview: (id: WslcId, target: DistroTarget) => Promise<PreviewOutcome>;
  readonly read: (request: RunRead, target: DistroTarget) => Promise<ReadOutcome>;
  readonly ask: Ask;
  readonly flow: Pick<CleanFlow, 'looked' | 'alone' | 'expired'>;
  /** The edge of a button's work: a fault is told and logged, and the answer is then `undefined`. */
  readonly edge: <T>(what: string, work: () => Promise<T>) => Promise<T | undefined>;
  readonly journal: CleanupJournal;
  readonly durable: DurableStore;
  readonly timers: OneShot;
  /** How often a run of *all three* is looked for when its result does not come. */
  readonly pollMs: () => number;
  readonly tell: (level: NoticeLevel, sentence: string) => void;
  readonly changed: () => void;
  readonly wallNow: () => number;
  readonly fault: (what: string, error: unknown) => void;
}

/** What the page knows besides the state that is kept here. */
export type WslcSurroundings = Pick<WslcFacts, 'distro' | 'running' | 'blocked'>;

const LAST_KEY = 'wslCare.cleanup.wslc.v1';
/** Exists only while *all three* runs, or after the window closed in the middle of it. */
const NOTE_KEY = 'wslCare.cleanup.wslcAll.v1';

export function isWslcId(id: string | undefined): id is WslcId {
  return WSLC_IDS.some((known) => known === id);
}

function labelOf(id: WslcId): string {
  return runWordsOf([id])?.label ?? id;
}

function isObject(value: unknown): value is Readonly<Record<string, unknown>> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function idsOf(value: unknown): readonly WslcId[] {
  return WSLC_IDS.filter((id) => Array.isArray(value) && value.includes(id));
}

function noteOf(value: unknown): AllNote | undefined {
  return isObject(value) && typeof value.distro === 'string' ? { distro: value.distro, begun: idsOf(value.begun), left: idsOf(value.left) } : undefined;
}

export class WslcCleanups {
  private readonly singles: { readonly [K in WslcId]: LookAndClean };
  private readonly all: CleanAll;
  /** The entries whose end *all three* waits for, with what takes it. */
  private readonly awaited = new Map<string, (end: RunResult) => void>();
  private cut: AllNote | undefined;
  private cancel: () => void = () => undefined;

  constructor(private readonly options: WslcOptions) {
    this.singles = { A25: this.single('A25'), A26: this.single('A26'), A27: this.single('A27') };
    this.all = new CleanAll({
      preview: options.preview, settings: (request) => this.settings(request), ask: options.ask, expired: (held) => options.flow.expired(held), tell: options.tell, changed: options.changed, wallNow: options.wallNow,
      alone: (body) => options.edge('the look for unused WSL containers', () => options.flow.alone(body)),
      handOff: (id, yes) => options.edge(labelOf(id), () => options.flow.looked(() => Promise.resolve(yes), labelOf(id), true)),
      ended: (id, entry) => this.endedOf(id, entry), note: (note) => { this.write(NOTE_KEY, note); },
    });
    this.cut = noteOf(options.durable.get(NOTE_KEY));
  }

  view(around: WslcSurroundings): WslcView {
    const [A25, A26, A27] = [this.singles.A25.state(), this.singles.A26.state(), this.singles.A27.state()];

    return wslcView({
      ...around, looks: { A25, A26, A27 }, all: this.allState(around.distro), now: this.options.wallNow(),
      entries: this.options.journal.entries().filter(({ distro }) => distro === around.distro), lasts: this.lasts(around.distro),
    });
  }

  /** What a window that closed left behind is said until another look begins or the page is read again. */
  private allState(distro: string): AllState {
    const state = this.all.state();

    return state.kind === 'idle' && this.cut !== undefined ? { kind: 'ended', distro: this.cut.distro, lines: noteLines(this.cut), level: this.cut.distro === distro ? 'warn' : 'info', again: true } : state;
  }

  async clean(id: WslcButtonId, request: LookRequest): Promise<void> {
    if (id === 'all') {
      this.drop();
      await this.options.edge('the cleaning of WSL containers', () => this.all.start(request));
    } else {
      await this.singles[id].start(request, (confirmed) => this.options.edge(labelOf(id), () => this.options.flow.looked(confirmed, labelOf(id))));
    }
  }

  stop(): void {
    this.all.stop();
  }

  forget(): void {
    WSLC_IDS.forEach((id) => { this.singles[id].forget(); });
    this.all.forget();
    this.drop();
  }

  /** One of the four looks now. */
  looking(): boolean {
    return WSLC_IDS.some((id) => this.singles[id].working()) || (this.all.working() && !this.all.running());
  }

  /** *All three* goes from part to part: no other cleanup starts between them. */
  running(): boolean {
    return this.all.running();
  }

  /** A followed run ended. Whether *all three* tells it, so that nobody else does. */
  shown(result: RunResult, notice: Notice): boolean {
    const { id: entry, distro, actions } = result.entry;
    const [id] = actions;
    if (actions.length !== 1 || !isWslcId(id)) {
      return false;
    }
    const end = endOf(id, result);
    this.keep(distro, id, end);
    const take = this.awaited.get(entry);
    if (take === undefined) {
      this.alone(id, distro, end, notice);
      return false;
    }
    take(result);

    return true;
  }

  dispose(): void {
    this.cancel();
  }

  private single(id: WslcId): LookAndClean {
    const { options } = this;

    return new LookAndClean(this.spec(id), {
      preview: (target) => options.preview(id, target), settings: (target) => options.read({ read: 'configGet' }, target),
      tell: options.tell, expired: (held) => options.flow.expired(held), changed: options.changed,
    });
  }

  private spec(id: WslcId): LookSpec {
    return {
      title: runWordsOf([id])?.name ?? id, judge: (held) => judgedPart(id, held), moved: (now) => movedSettings(now !== undefined),
      ask: (held, request) => (id === 'A25' ? this.confirmed(id, { held, ticked: [] }, request) : this.ticked(id, held, request)),
    };
  }

  private async ticked(id: 'A26' | 'A27', held: HeldPreview, request: LookRequest): Promise<Confirmed | Told | undefined> {
    const ticked = await this.options.ask.choose(partList(id, held));

    return ticked?.length === 0 ? NOTHING_TICKED : ticked && this.confirmed(id, { held, ticked }, request);
  }

  private async confirmed(id: WslcId, yes: Required<Confirmed>, request: LookRequest): Promise<Confirmed | undefined> {
    return (await this.options.ask.confirm(wslcModal([{ id, ...yes }], request))) ? yes : undefined;
  }

  private async settings(request: LookRequest): Promise<ShownSettings | undefined> {
    return settingsOf(await this.options.read({ read: 'configGet' }, request.target), Object.keys(request.shown));
  }

  /** A run of a single button: what stays is said on the page too. */
  private alone(id: WslcId, distro: string, end: PartEnd, notice: Notice): void {
    if (end.good) {
      this.singles[id].forget();
    } else {
      this.singles[id].ended(distro, end.unclear ? notice.sentence : `${end.words.slice(0, 1).toUpperCase()}${end.words.slice(1)}.`);
    }
  }

  /**
   * The end of the run of `entry`. Usually the follower of this window brings it. Another window can have taken it first: then the entry
   * is gone without a result, and the daemon is asked once for the run.
   */
  private endedOf(id: WslcId, entry: JournalEntry): Promise<PartEnd> {
    return new Promise((resolve) => {
      const finish = (end: PartEnd): void => {
        this.cancel();
        this.awaited.delete(entry.id);
        resolve(end);
      };
      this.awaited.set(entry.id, (result) => { finish(endOf(id, result)); });
      this.watch(entry, async (last) => { finish(await this.endElsewhere(id, last)); });
    });
  }

  /** Looks at the journal until `entry` was missing twice: between its removal and its result lies a moment. */
  private watch(entry: JournalEntry, gone: (last: JournalEntry) => Promise<void>, missing = false): void {
    this.cancel = this.options.timers.after(this.options.pollMs(), () => {
      const now = this.options.journal.entries().find(({ id }) => id === entry.id);
      if (now === undefined && missing) {
        gone(entry).catch((error: unknown) => { this.options.fault('following a cleanup', error); });
      } else {
        this.watch(now ?? entry, gone, now === undefined);
      }
    });
  }

  private async endElsewhere(id: WslcId, entry: JournalEntry): Promise<PartEnd> {
    if (entry.kind !== 'run') {
      return endOf(id, undefined);
    }
    const read = await this.options.read({ read: 'runsShow', runId: entry.runId }, entryTarget(entry));

    return read.kind === 'read' ? endOfShow(id, parseRunShow(read.body)) : endOf(id, undefined);
  }

  private drop(): void {
    if (this.cut !== undefined) {
      this.cut = undefined;
      this.write(NOTE_KEY, undefined);
      this.options.changed();
    }
  }

  private stored(): Readonly<Record<string, unknown>> {
    const kept = this.options.durable.get(LAST_KEY);

    return isObject(kept) ? kept : {};
  }

  private lasts(distro: string): WslcFacts['lasts'] {
    const kept = this.stored()[distro];

    return isObject(kept) ? Object.fromEntries(Object.entries(kept).filter((entry): entry is [WslcId, LastPart] => isWslcId(entry[0]) && isLast(entry[1]))) : {};
  }

  private keep(distro: string, id: WslcId, { words }: PartEnd): void {
    const last: LastPart = { at: new Date(this.options.wallNow()).toISOString(), words };
    this.write(LAST_KEY, { ...this.stored(), [distro]: { ...this.lasts(distro), [id]: last } });
  }

  private write(key: string, value: unknown): void {
    Promise.resolve(this.options.durable.update(key, value)).then(() => { this.options.changed(); }, (error: unknown) => { this.options.fault('remembering a cleanup', error); });
  }
}

function isLast(value: unknown): value is LastPart {
  return isObject(value) && typeof value.at === 'string' && typeof value.words === 'string';
}
