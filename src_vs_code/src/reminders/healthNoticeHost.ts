import type { DurableStore } from '../cleanup/journal';
import { localToday } from '../logsPage/period';
import { isJson } from '../panel/read';
import type { Snapshot } from '../state/outcomeStore';
import { judge, phasesOf } from './healthEpisodes';
import { findingsOf, type Finding } from './healthFindings';

/**
 * One notification when a check becomes critical (#221). It looks after each poll of the FOCUSED window, and asks the daemon nothing.
 *
 * All windows share the episodes through `globalState`, so the next window, or this one after a reload, tells nothing again. A window
 * that lost the focus while it polled records nothing: the next focused window polls at once and tells. The remaining gap: VS Code
 * brings a write to the other windows after about 100 ms, and a poll takes longer than that.
 *
 * The ids are kept without the distribution: every check that can be critical is about the one virtual machine that all
 * distributions share, or about Windows. The servers are read on a timer of their own, not by this poll, and are not told here.
 */

const PHASES_KEY = 'wslCare.health.episodes.v1';
const MUTED_KEY = 'wslCare.health.muted.v1';

export const OPEN_PANEL = 'Open panel';
export const MUTE = 'Do not show for today';

/** What `wslCare.notifications` allows; a value that is none of these counts as the default. */
const TOLD: ReadonlyMap<unknown, readonly Finding['level'][]> = new Map([['off', []], ['critical', ['critical']], ['criticalAndWarning', ['critical', 'warn']]]);
const DEFAULT_TOLD: readonly Finding['level'][] = ['critical'];

export interface HealthNoticeOptions {
  readonly snapshot: () => Snapshot;
  readonly focused: () => boolean;
  /** `wslCare.notifications` as the settings hold it. */
  readonly setting: () => unknown;
  readonly durable: DurableStore;
  readonly wallNow: () => number;
  /** The clock of the store's receipt times. */
  readonly storeNow: () => number;
  /** Shows the message with the two buttons and answers the pressed one. */
  readonly show: (text: string) => PromiseLike<string | undefined>;
  readonly openPanel: () => void;
  readonly log: (line: string) => void;
}

export class HealthNoticeHost {
  private work: Promise<void> = Promise.resolve();
  /**
   * The newest measurement of each check that this window judged. A reading of the full check can stand in for the one of the Windows
   * program, for a drive that it could not read, and can be hours old: an older figure is no change.
   */
  private newest: ReadonlyMap<string, number> = new Map();

  private readonly failed = (e: unknown): void => { this.options.log(`health notice: ${String(e)}`); };

  constructor(private readonly options: HealthNoticeOptions) {}

  /** Both reads of a poll have ended. */
  polled(): Promise<void> {
    return this.inTurn(() => this.look());
  }

  /** One read and write of the store after the other, and never behind a message that waits for the person. */
  private inTurn(step: () => Promise<void>): Promise<void> {
    this.work = this.work.then(step).catch(this.failed);

    return this.work;
  }

  /** The episodes are followed also while nothing is told, so that a changed setting does not bring up what began hours ago. */
  private async look(): Promise<void> {
    const { focused, durable, wallNow } = this.options;
    if (!focused()) {
      return;
    }
    const now = wallNow();
    const before = phasesOf(durable.get(PHASES_KEY));
    const { phases, began } = judge(before, this.fresh(now), now);
    if (JSON.stringify(phases) !== JSON.stringify(before)) {
      await Promise.resolve(durable.update(PHASES_KEY, phases)).catch(this.failed);
    }
    this.wanted(began, now).forEach((finding) => { this.tell(finding); });
  }

  private fresh(wall: number): readonly Finding[] {
    const known = new Map([...this.newest].filter(([, measuredAt]) => measuredAt <= wall));
    const fresh = findingsOf(this.options.snapshot(), { wall, store: this.options.storeNow() }).filter(({ id, measuredAt }) => measuredAt >= (known.get(id) ?? 0));
    this.newest = new Map([...known, ...fresh.map(({ id, measuredAt }) => [id, measuredAt] as const)]);

    return fresh;
  }

  private wanted(began: readonly Finding[], now: number): readonly Finding[] {
    const levels = TOLD.get(this.options.setting()) ?? DEFAULT_TOLD;
    const muted = Object.keys(this.muted(now));

    return began.filter(({ id, level }) => levels.includes(level) && !muted.includes(id));
  }

  /** The checks that are silent today; those of another day are forgotten. */
  private muted(now: number): Readonly<Record<string, unknown>> {
    const stored = this.options.durable.get(MUTED_KEY);

    return Object.fromEntries(Object.entries(isJson(stored) ? stored : {}).filter(([, day]) => day === localToday(now)));
  }

  private tell({ id, text }: Finding): void {
    const answers: ReadonlyMap<string | undefined, () => void | Promise<void>> = new Map([
      [OPEN_PANEL, () => { this.options.openPanel(); }],
      [MUTE, () => this.inTurn(() => this.mute(id))],
    ]);
    void Promise.resolve(this.options.show(text)).then((answer) => answers.get(answer)?.()).catch(this.failed);
  }

  private async mute(id: string): Promise<void> {
    const now = this.options.wallNow();
    await this.options.durable.update(MUTED_KEY, { ...this.muted(now), [id]: localToday(now) });
  }
}
