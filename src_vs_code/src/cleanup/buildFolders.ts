import type { ReadOutcome } from '../client/outcome';
import { list } from '../panel/read';
import { rootFailureText } from '../root/rootFailureText';
import type { HandOffOutcome, HeldPreview, PreviewOutcome, RootFailure } from '../root/rootOutcome';
import type { DistroTarget } from '../wsl/distroTarget';
import { judged, type Judged } from './buildPreview';
import type { FlowOutcome } from './cleanFlow';
import { firstModal, type Modal } from './modalText';
import type { NoticeLevel } from './resultText';

/**
 * *Look and clean now…* of the Settings page: one look for old build folders, the question and the hand-off (A24 alone). A look takes
 * minutes, so its state is kept here, with the machine it runs on, and not on the page, which can be closed or show another machine.
 *
 * The age belongs to the person's decision: the daemon reads its own setting at each step, so the setting is compared with the age on
 * the page before the look, in the daemon's answer, and after the yes. What is left open is a change from outside this window between
 * that last comparison and the start of the run.
 */

/** The setting of the age. */
export const AGE_KEY = 'buildOutput.olderThanDays';

export interface LookRequest {
  /** The age that the page shows. */
  readonly days: number;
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

export interface BuildFoldersOptions {
  readonly preview: (target: DistroTarget) => Promise<PreviewOutcome>;
  /** `config get` of the machine. */
  readonly settings: (target: DistroTarget) => Promise<ReadOutcome>;
  readonly confirm: (modal: Modal) => Promise<boolean>;
  readonly tell: (level: NoticeLevel, sentence: string) => void;
  /** Whether a preview is too old to be confirmed. */
  readonly expired: (preview: HeldPreview) => boolean;
  /** The server that this machine is, or `undefined` for this WSL. */
  readonly server: string | undefined;
  readonly changed: () => void;
}

const IDLE: LookState = { kind: 'idle' };
const NO_AGE = 'The age could not be read again, so nothing was removed.';
const EXPIRED = 'The list was too old when you confirmed it, so nothing was removed.';
const NOT_ROOT = 'Not possible with this login: cleaning needs root, and you log in as another account. Use a login of root in your SSH configuration, then press Read again.';

/** Another age is on the machine than on the page: another look would fail in the same way until the page reads the age again. */
function otherAge(now: number, days: number): string {
  return `The age is ${now} days now, and the page showed ${days}. Nothing was removed. Press Read again, and look at the age before you clean.`;
}

/** The age that is in force now, or `undefined` when it was not read. */
function ageOf(read: ReadOutcome): number | undefined {
  const age = read.kind === 'read' ? list(read.body, 'values').find(({ key }) => key === AGE_KEY)?.value : undefined;

  return typeof age === 'number' ? age : undefined;
}

/** The hand-offs after which a run may exist. Every other one is a failure and started nothing. */
const STARTED: Readonly<Record<Exclude<HandOffOutcome, RootFailure>['kind'], true>> = { accepted: true, acceptedObserved: true, outcomeUnknown: true, stopping: true };

function isFailure(outcome: HandOffOutcome): outcome is RootFailure {
  return !Object.hasOwn(STARTED, outcome.kind);
}

function refusalOf(outcome: FlowOutcome | undefined): RootFailure | undefined {
  return outcome?.kind === 'handedOff' && isFailure(outcome.outcome) ? outcome.outcome : undefined;
}

const LEVELS: Readonly<Record<'nothing' | 'partial' | 'failed', NoticeLevel>> = { nothing: 'info', partial: 'warn', failed: 'error' };

export class BuildFolders {
  private now: LookState = IDLE;

  constructor(private readonly options: BuildFoldersOptions) {}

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
  async start(request: LookRequest, flow: (confirmed: () => Promise<HeldPreview | FlowOutcome>) => Promise<FlowOutcome | undefined>): Promise<void> {
    if (this.working()) {
      return;
    }
    this.set({ kind: 'looking', distro: request.distro });
    this.after(request, await flow(() => this.confirmed(request)));
  }

  private after(request: LookRequest, outcome: FlowOutcome | undefined): void {
    const refusal = refusalOf(outcome);
    if (refusal !== undefined) {
      this.end(request, [rootFailureText(refusal).sentence], 'error');
    } else if (this.working()) {
      this.set(IDLE);
    }
  }

  private async confirmed(request: LookRequest): Promise<HeldPreview | FlowOutcome> {
    const age = ageOf(await this.options.settings(request.target));
    if (age !== request.days) {
      return this.aged(request, age);
    }
    const outcome = await this.options.preview(request.target);

    return outcome.kind === 'previewed' ? this.looked(request, outcome.preview) : this.refused(request, outcome);
  }

  private looked(request: LookRequest, preview: HeldPreview): Promise<HeldPreview | FlowOutcome> {
    const answer = judged(preview, request.days, this.options.server);

    return answer.kind === 'ready' ? this.asked(request, preview) : Promise.resolve(this.notReady(request, answer));
  }

  private notReady(request: LookRequest, answer: Exclude<Judged, { kind: 'ready' }>): FlowOutcome {
    return answer.kind === 'otherAge' ? this.aged(request, answer.days) : this.told(request, answer.lines, LEVELS[answer.kind]);
  }

  private async asked(request: LookRequest, preview: HeldPreview): Promise<HeldPreview | FlowOutcome> {
    this.set({ kind: 'asking', distro: request.distro });
    const yes = await this.options.confirm(firstModal(preview, false, this.options.server === undefined ? undefined : 'this server'));

    return yes ? this.decided(request, preview) : { kind: 'declined' };
  }

  /** After the yes: the list may have become too old, and the age another one. */
  private async decided(request: LookRequest, preview: HeldPreview): Promise<HeldPreview | FlowOutcome> {
    this.set({ kind: 'starting', distro: request.distro });
    if (this.options.expired(preview)) {
      return this.told(request, [EXPIRED], 'warn');
    }
    const age = ageOf(await this.options.settings(request.target));

    return age === request.days ? preview : this.aged(request, age);
  }

  private aged(request: LookRequest, now: number | undefined): FlowOutcome {
    return now === undefined ? this.told(request, [NO_AGE], 'warn') : this.told(request, [otherAge(now, request.days)], 'warn', false);
  }

  private refused(request: LookRequest, failure: RootFailure): FlowOutcome {
    const notRoot = failure.kind === 'accountRefused';
    const line = notRoot ? NOT_ROOT : rootFailureText(failure).sentence;
    this.end(request, [line], 'error', !notRoot);
    this.options.tell('error', `Old build folders: ${line}`);

    return { kind: 'refused', failure };
  }

  /** Nobody waits minutes in front of the page, so the end is a notification too. */
  private told(request: LookRequest, lines: readonly string[], level: NoticeLevel, again = true): FlowOutcome {
    const sentence = lines.join(' ');
    this.end(request, lines, level, again);
    this.options.tell(level, `Old build folders: ${sentence}`);

    return { kind: 'nothing', sentence };
  }

  private end({ distro }: LookRequest, lines: readonly string[], level: NoticeLevel, again = true): void {
    this.set({ kind: 'ended', distro, lines, level, again });
  }

  private set(state: LookState): void {
    this.now = state;
    this.options.changed();
  }
}
