import type { ReadOutcome } from '../client/outcome';
import { list } from '../panel/read';
import { rootFailureText } from '../root/rootFailureText';
import type { HandOffOutcome, HeldPreview, PreviewOutcome, RootFailure } from '../root/rootOutcome';
import type { DistroTarget } from '../wsl/distroTarget';
import type { CleanUi, Confirmed, FlowOutcome } from './cleanFlow';
import type { NoticeLevel } from './resultText';

/**
 * *Look and clean now…* of the Settings page, for one action that runs alone: a look, the question and the hand-off. A look takes minutes,
 * so its state is kept here, with the machine it runs on, and not on the page, which can be closed or show another machine.
 *
 * The settings belong to the person's decision: the daemon reads its own at each step, so they are compared with what the page showed
 * before the look and after the yes. What is left open is a change from outside this window between that last comparison and the start.
 */

/** The values of the settings that a look uses, by their keys. */
export type ShownSettings = Readonly<Record<string, unknown>>;

export interface LookRequest {
  /** The settings as the page shows them. */
  readonly shown: ShownSettings;
  /** The distribution that the page shows, or the server's alias. */
  readonly distro: string;
  readonly target: DistroTarget;
}

export type LookStep = 'looking' | 'asking' | 'starting';

/** What a look ended with: `again` offers *Look again*; without it the reason stands instead of the button. */
export interface LookEnd {
  readonly kind: 'ended';
  readonly distro: string;
  readonly lines: readonly string[];
  readonly level: NoticeLevel;
  readonly again: boolean;
}

export type LookState = { readonly kind: 'idle' } | { readonly kind: LookStep; readonly distro: string } | LookEnd;

/** An end without a run, in words. */
export type Told = Pick<LookEnd, 'lines' | 'level' | 'again'>;

/** What is different from one action to the next. */
export interface LookSpec {
  /** What a notification begins with: the page may be closed by then. */
  readonly title: string;
  /** Whether the person may be asked about this preview, or what the look ended with. */
  readonly judge: (preview: HeldPreview, request: LookRequest) => Told | undefined;
  /** The question. `undefined`: no. */
  readonly ask: (preview: HeldPreview, request: LookRequest) => Promise<Confirmed | Told | undefined>;
  /** The settings are others than on the page. `undefined`: they could not be read. */
  readonly moved: (now: ShownSettings | undefined, request: LookRequest) => Told;
}

export interface LookOptions {
  readonly preview: (target: DistroTarget) => Promise<PreviewOutcome>;
  /** `config get` of the machine. */
  readonly settings: (target: DistroTarget) => Promise<ReadOutcome>;
  readonly tell: (level: NoticeLevel, sentence: string) => void;
  /** Whether a preview is too old to be confirmed. */
  readonly expired: (preview: HeldPreview) => boolean;
  readonly changed: () => void;
}

/** The surfaces that a question uses. */
export type Ask = Pick<CleanUi, 'confirm' | 'choose'>;

export const IDLE: LookState = { kind: 'idle' };
export const EXPIRED: Told = { lines: ['The list was too old when you confirmed it, so nothing was removed.'], level: 'warn', again: true };
const NOT_ROOT = 'Not possible with this login: cleaning needs root, and you log in as another account. Use a login of root in your SSH configuration, then press Read again.';

/** The settings of `keys` that are in force now, or `undefined` when they were not read. */
export function settingsOf(read: ReadOutcome, keys: readonly string[]): ShownSettings | undefined {
  if (read.kind !== 'read') {
    return undefined;
  }
  const values = new Map(list(read.body, 'values').map(({ key, value }) => [key, value]));

  return Object.fromEntries(keys.map((key) => [key, values.get(key)]));
}

export function sameSettings(now: ShownSettings | undefined, shown: ShownSettings): boolean {
  return now !== undefined && Object.keys(shown).every((key) => shown[key] !== undefined && JSON.stringify(now[key]) === JSON.stringify(shown[key]));
}

/** The hand-offs after which a run may exist. Every other one is a failure and started nothing. */
const STARTED: Readonly<Record<Exclude<HandOffOutcome, RootFailure>['kind'], true>> = { accepted: true, acceptedObserved: true, outcomeUnknown: true, stopping: true };

function isFailure(outcome: HandOffOutcome): outcome is RootFailure {
  return !Object.hasOwn(STARTED, outcome.kind);
}

export function refusalOf(outcome: FlowOutcome | undefined): RootFailure | undefined {
  return outcome?.kind === 'handedOff' && isFailure(outcome.outcome) ? outcome.outcome : undefined;
}

/** Why a look failed. A login that is not root fails in the same way the next time. */
export function failedLook(failure: RootFailure): Told {
  const notRoot = failure.kind === 'accountRefused';

  return { lines: [notRoot ? NOT_ROOT : rootFailureText(failure).sentence], level: 'error', again: !notRoot };
}

export function isTold(value: Told | Confirmed): value is Told {
  return 'lines' in value;
}

export class LookAndClean {
  private now: LookState = IDLE;

  constructor(private readonly spec: LookSpec, private readonly options: LookOptions) {}

  state(): LookState {
    return this.now;
  }

  /** From the press to the hand-off. */
  working(): boolean {
    return this.now.kind !== 'idle' && this.now.kind !== 'ended';
  }

  /** The person reads the page again: an old answer goes. */
  forget(): void {
    if (this.now.kind === 'ended') {
      this.set(IDLE);
    }
  }

  /** A run of it that did not do what was asked is said on the page too. */
  ended(distro: string, sentence: string): void {
    if (!this.working()) {
      this.set({ kind: 'ended', distro, lines: [sentence], level: 'warn', again: true });
    }
  }

  /** `flow` is the host's transaction around the look: one cleanup at a time, the journal, the hand-off. */
  async start(request: LookRequest, flow: (confirmed: () => Promise<Confirmed | FlowOutcome>) => Promise<FlowOutcome | undefined>): Promise<void> {
    if (this.working()) {
      return;
    }
    this.set({ kind: 'looking', distro: request.distro });
    this.after(request, await flow(() => this.confirmed(request)));
  }

  private after({ distro }: LookRequest, outcome: FlowOutcome | undefined): void {
    const refusal = refusalOf(outcome);
    if (refusal !== undefined) {
      this.set({ kind: 'ended', distro, lines: [rootFailureText(refusal).sentence], level: 'error', again: true });
    } else if (this.working()) {
      this.set(IDLE);
    }
  }

  private async confirmed(request: LookRequest): Promise<Confirmed | FlowOutcome> {
    const now = await this.settings(request);
    if (!sameSettings(now, request.shown)) {
      return this.told(request, this.spec.moved(now, request));
    }
    const outcome = await this.options.preview(request.target);

    return outcome.kind === 'previewed' ? this.looked(request, outcome.preview) : this.refused(request, outcome);
  }

  private async settings(request: LookRequest): Promise<ShownSettings | undefined> {
    return settingsOf(await this.options.settings(request.target), Object.keys(request.shown));
  }

  private looked(request: LookRequest, preview: HeldPreview): Promise<Confirmed | FlowOutcome> {
    const told = this.spec.judge(preview, request);

    return told === undefined ? this.asked(request, preview) : Promise.resolve(this.told(request, told));
  }

  private async asked(request: LookRequest, preview: HeldPreview): Promise<Confirmed | FlowOutcome> {
    this.set({ kind: 'asking', distro: request.distro });
    const answer = await this.spec.ask(preview, request);
    if (answer === undefined) {
      return { kind: 'declined' };
    }

    return isTold(answer) ? this.told(request, answer) : this.decided(request, answer);
  }

  /** After the yes: the list may have become too old, and the settings others. */
  private async decided(request: LookRequest, yes: Confirmed): Promise<Confirmed | FlowOutcome> {
    this.set({ kind: 'starting', distro: request.distro });
    if (this.options.expired(yes.held)) {
      return this.told(request, EXPIRED);
    }
    const now = await this.settings(request);

    return sameSettings(now, request.shown) ? yes : this.told(request, this.spec.moved(now, request));
  }

  private refused(request: LookRequest, failure: RootFailure): FlowOutcome {
    this.told(request, failedLook(failure));

    return { kind: 'refused', failure };
  }

  /** Nobody waits minutes in front of the page, so the end is a notification too. */
  private told({ distro }: LookRequest, told: Told): FlowOutcome {
    const sentence = told.lines.join(' ');
    this.set({ kind: 'ended', distro, ...told });
    this.options.tell(told.level, `${this.spec.title}: ${sentence}`);

    return { kind: 'nothing', sentence };
  }

  private set(state: LookState): void {
    this.now = state;
    this.options.changed();
  }
}
