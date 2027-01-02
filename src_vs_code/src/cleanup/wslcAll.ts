import type { HeldPreview, PreviewOutcome } from '../root/rootOutcome';
import { rootFailureText } from '../root/rootFailureText';
import type { DistroTarget } from '../wsl/distroTarget';
import type { Confirmed, FlowOutcome } from './cleanFlow';
import type { JournalEntry } from './journal';
import { EXPIRED, failedLook, IDLE, refusalOf, sameSettings, type Ask, type LookEnd, type LookRequest, type LookState, type ShownSettings, type Told } from './lookAndClean';
import type { NoticeLevel } from './resultText';
import type { PartEnd } from './wslcEnds';
import { judgedPart, movedSettings, NOTHING_TICKED, PART_TITLES, tickedParts, VOLUMES_KEY, WSLC_IDS, wholeList, wslcModal, type Part, type WslcId } from './wslcParts';

/**
 * *Look and clean all three…*: three looks, ONE list, ONE question, and then three runs one after the other, because the daemon takes each
 * list in a run of its own. Every run judges again what it may take.
 *
 * - The slot of this window is held for the looks with their question, and for each hand-off; not while a run is followed, so that *Stop*
 *   of a run that hangs can be pressed. The other cleanups stay greyed meanwhile (`running()`).
 * - A part that is refused or fails does not stop the others. An end that nobody knows stops the rest: nothing may start beside a run that
 *   may still go on.
 * - The rest is in the memory of this window only. When the window closes, the daemon ends the run that goes on, and no other one starts.
 */

export type AllState =
  | LookState
  | { readonly kind: 'running'; readonly distro: string; readonly part: WslcId; readonly since: number; readonly done: readonly string[]; readonly left: number; readonly stopping: boolean };

/** What is written down while the parts run, for a window that opens after this one closed. */
export interface AllNote {
  readonly distro: string;
  readonly begun: readonly WslcId[];
  readonly left: readonly WslcId[];
}

export interface AllOptions {
  readonly preview: (id: WslcId, target: DistroTarget) => Promise<PreviewOutcome>;
  readonly settings: (request: LookRequest) => Promise<ShownSettings | undefined>;
  readonly ask: Ask;
  readonly expired: (preview: HeldPreview) => boolean;
  /** Runs `body` with the slot of this window; `undefined` when another cleanup has it, or after a fault that was told. */
  readonly alone: (body: () => Promise<Chosen | undefined>) => Promise<Chosen | undefined>;
  readonly handOff: (id: WslcId, yes: Confirmed) => Promise<FlowOutcome | undefined>;
  /** The end of the run that `entry` follows. */
  readonly ended: (id: WslcId, entry: JournalEntry) => Promise<PartEnd>;
  readonly note: (note: AllNote | undefined) => void;
  readonly tell: (level: NoticeLevel, sentence: string) => void;
  readonly changed: () => void;
  readonly wallNow: () => number;
}

/** What the person said yes to, and what the looks could not show. */
interface Chosen {
  readonly parts: readonly Part[];
  readonly notes: readonly string[];
}

interface Look {
  readonly found: readonly Omit<Part, 'ticked'>[];
  readonly notes: readonly string[];
  /** A look failed, rather than found nothing. */
  readonly failed: boolean;
}

/** What goes on from one part to the next. */
interface Progress {
  readonly lines: readonly string[];
  readonly good: boolean;
  /** Why no other part starts, or `''`. */
  readonly stop: string;
}

const TITLE = 'Clean WSL containers';
const NO_VOLUMES: Told = { lines: ['not looked at, because no volume is named.'], level: 'info', again: true };
const STOPPED = 'not started, because you stopped after the part before';
const UNSURE = 'not started, because it is not known how the part before ended';
const MOVED = 'not started, because the settings changed or could not be read';
const TAKEN = 'not started, because another cleanup began in this window';
const FULL = 'not started, because too many cleanups are followed already';
const LOST = 'it is not known whether it started';

export class CleanAll {
  private now: AllState = IDLE;

  constructor(private readonly options: AllOptions) {}

  state(): AllState {
    return this.now;
  }

  /** From the press to the end of the last part. */
  working(): boolean {
    return this.now.kind !== 'idle' && this.now.kind !== 'ended';
  }

  running(): boolean {
    return this.now.kind === 'running';
  }

  forget(): void {
    if (this.now.kind === 'ended') {
      this.set(IDLE);
    }
  }

  /** The part that runs goes on; no other one starts. */
  stop(): void {
    if (this.now.kind === 'running') {
      this.set({ ...this.now, stopping: true });
    }
  }

  async start(request: LookRequest): Promise<void> {
    if (this.working()) {
      return;
    }
    this.set({ kind: 'looking', distro: request.distro });
    const chosen = await this.options.alone(() => this.chosen(request));
    if (chosen !== undefined) {
      await this.parts(request, chosen);
    } else if (this.working()) {
      this.set(IDLE);
    }
  }

  private async chosen(request: LookRequest): Promise<Chosen | undefined> {
    if (await this.moved(request)) {
      return undefined;
    }
    const look = await this.looked(request);
    if (look.found.length === 0) {
      return this.told(request, { lines: look.notes, level: look.failed ? 'error' : 'info', again: true });
    }

    return this.asked(request, look);
  }

  /** Told when the settings are others than on the page, or could not be read. */
  private async moved(request: LookRequest): Promise<boolean> {
    const now = await this.options.settings(request);
    if (sameSettings(now, request.shown)) {
      return false;
    }
    this.told(request, movedSettings(now !== undefined));

    return true;
  }

  private async looked(request: LookRequest): Promise<Look> {
    let look: Look = { found: [], notes: [], failed: false };
    for (const id of WSLC_IDS) {
      look = added(look, id, await this.lookedAt(id, request));
    }

    return look;
  }

  private async lookedAt(id: WslcId, { shown, target }: LookRequest): Promise<HeldPreview | Told> {
    return id === 'A27' && String(shown[VOLUMES_KEY]) === '' ? NO_VOLUMES : judgedLook(id, await this.options.preview(id, target));
  }

  private async asked(request: LookRequest, { found, notes }: Look): Promise<Chosen | undefined> {
    this.set({ kind: 'asking', distro: request.distro });
    const ids = await this.options.ask.choose(wholeList(found));
    if (ids === undefined) {
      return undefined;
    }
    const parts = tickedParts(found, ids);
    if (parts.length === 0) {
      return this.told(request, NOTHING_TICKED);
    }

    return (await this.options.ask.confirm(wslcModal(parts, request, notes))) ? this.decided(request, { parts, notes }) : undefined;
  }

  /** The age counts from the end of the looks: the first of them can be much older than the list. */
  private async decided(request: LookRequest, chosen: Chosen): Promise<Chosen | undefined> {
    this.set({ kind: 'starting', distro: request.distro });
    const newest = chosen.parts.at(-1);
    if (newest === undefined || this.options.expired(newest.held)) {
      return this.told(request, EXPIRED);
    }

    return (await this.moved(request)) ? undefined : chosen;
  }

  private async parts(request: LookRequest, { parts, notes }: Chosen): Promise<void> {
    let progress: Progress = { lines: [], good: true, stop: '' };
    try {
      for (const [index, part] of parts.entries()) {
        progress = this.stopped(await this.next(request, part, { begun: parts.slice(0, index + 1), left: parts.slice(index + 1) }, progress));
      }
    } finally {
      this.options.note(undefined);
      this.told(request, { lines: [...progress.lines, ...notes], level: progress.good ? 'info' : 'warn', again: true });
    }
  }

  private stopped(progress: Progress): Progress {
    return progress.stop === '' && this.now.kind === 'running' && this.now.stopping ? { ...progress, stop: STOPPED } : progress;
  }

  /** `begun` ends with `part`. */
  private async next(request: LookRequest, part: Part, { begun, left }: { readonly begun: readonly Part[]; readonly left: readonly Part[] }, progress: Progress): Promise<Progress> {
    if (progress.stop !== '') {
      return grown(progress, part.id, { words: progress.stop, good: false, unclear: false });
    }
    this.set({ kind: 'running', distro: request.distro, part: part.id, since: this.options.wallNow(), done: progress.lines, left: left.length, stopping: false });
    this.options.note({ distro: request.distro, begun: begun.map(({ id }) => id), left: left.map(({ id }) => id) });

    return this.ran(request, part, progress);
  }

  private async ran(request: LookRequest, part: Part, progress: Progress): Promise<Progress> {
    if (!sameSettings(await this.options.settings(request), request.shown)) {
      return { ...grown(progress, part.id, { words: MOVED, good: false, unclear: false }), stop: MOVED };
    }
    const outcome = await this.options.handOff(part.id, { held: part.held, ticked: part.id === 'A25' ? [] : part.ticked });
    const end = await this.endOf(part.id, outcome);

    return { ...grown(progress, part.id, end), stop: stopAfter(end) };
  }

  private endOf(id: WslcId, outcome: FlowOutcome | undefined): Promise<PartEnd> {
    const refusal = refusalOf(outcome);
    if (refusal !== undefined) {
      return Promise.resolve({ words: `refused, nothing was removed: ${rootFailureText(refusal).sentence}`.replace(/\.$/, ''), good: false, unclear: false });
    }

    return this.followed(id, outcome);
  }

  /** Without an entry that is followed the run either did not start, or nobody knows. */
  private followed(id: WslcId, outcome: FlowOutcome | undefined): Promise<PartEnd> {
    const entry = outcome?.kind === 'handedOff' ? followable(outcome) : undefined;

    return entry === undefined ? Promise.resolve(notBegun(outcome)) : this.options.ended(id, entry);
  }

  private told({ distro }: LookRequest, told: Told): undefined {
    const end: LookEnd = { kind: 'ended', distro, ...told };
    this.set(end);
    this.options.tell(told.level, `${TITLE}: ${told.lines.join(' ')}`);

    return undefined;
  }

  private set(state: AllState): void {
    this.now = state;
    this.options.changed();
  }
}

function judgedLook(id: WslcId, outcome: PreviewOutcome): HeldPreview | Told {
  return outcome.kind === 'previewed' ? judgedPart(id, outcome.preview) ?? outcome.preview : failedLook(outcome);
}

/** The entry of a run that the daemon took. */
function followable({ outcome, entry }: Extract<FlowOutcome, { kind: 'handedOff' }>): JournalEntry | undefined {
  return outcome.kind === 'outcomeUnknown' ? undefined : entry;
}

function added(look: Look, id: WslcId, answer: HeldPreview | Told): Look {
  return 'lines' in answer
    ? { ...look, notes: [...look.notes, `${PART_TITLES[id]}: ${answer.lines.join(' ')}`], failed: look.failed || answer.level === 'error' }
    : { ...look, found: [...look.found, { id, held: answer }] };
}

function grown({ lines, good, stop }: Progress, id: WslcId, end: PartEnd): Progress {
  return { lines: [...lines, `${PART_TITLES[id]}: ${end.words}.`], good: good && end.good, stop };
}

/** The ends of a hand-off that wrote nothing down. */
const NOT_BEGUN: Readonly<Record<string, string>> = { busy: TAKEN, journalFull: FULL };

function notBegun(outcome: FlowOutcome | undefined): PartEnd {
  const words = NOT_BEGUN[outcome?.kind ?? ''];

  return { words: words ?? LOST, good: false, unclear: words === undefined };
}

/** What holds for the parts after this one, or `''`: another cleanup that began, or a full journal, is there for them too. */
function stopAfter({ unclear, words }: PartEnd): string {
  if (unclear) {
    return UNSURE;
  }

  return words === TAKEN || words === FULL ? words : '';
}

/** What a window says that finds the note of one that closed. */
export function noteLines({ begun, left }: AllNote): readonly string[] {
  const names = (ids: readonly WslcId[]): string => ids.map((id) => PART_TITLES[id]).join(', ');

  return [`The window closed while all three were cleaned. Begun: ${names(begun)}. Not started: ${names(left) || 'none'}. Nothing starts by itself: look again when you want to go on.`];
}
