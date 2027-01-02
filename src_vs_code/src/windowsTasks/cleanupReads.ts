import type { TempPreviewResult } from '../client/tempPreview';
import type { WindowsCareClient } from '../client/WindowsCareClient';
import { Listeners } from '../shared/listeners';
import { SingleFlight } from '../shared/singleFlight';
import { cleanupSettingsOf, type CleanupSettings } from './cleanupState';

/**
 * The two reads of the Windows program that only the cleanup of the temp folder needs, each with its last answer: its settings, and the look at
 * what could go. Both only read and take no lock. One of each at a time; a request during a read is answered by one more after it, so an answer
 * is never older than its question. The page shows what stands here, also when a question of the flow (`cleanupRun.ts`) asked for it.
 */

export type LookState =
  | { readonly kind: 'none' }
  | { readonly kind: 'looking' }
  | { readonly kind: 'done'; readonly atUtcMs: number; readonly result: TempPreviewResult };

export class CleanupReads {
  private lastSettings: CleanupSettings | string | undefined;
  private lastLook: Extract<LookState, { kind: 'done' }> | undefined;
  private readonly listeners = new Listeners();
  private readonly told = { started: (): void => { this.listeners.tell(); }, ended: (): void => { this.listeners.tell(); } };
  private readonly settingsFlight = new SingleFlight(async () => { this.lastSettings = cleanupSettingsOf(await this.client.read({ read: 'configGet' })); }, this.told);
  private readonly lookFlight = new SingleFlight(async () => { this.lastLook = { kind: 'done', result: await this.client.tasksPreview(), atUtcMs: this.nowUtcMs() }; }, this.told);

  constructor(private readonly client: Pick<WindowsCareClient, 'read' | 'tasksPreview'>, private readonly nowUtcMs: () => number) {}

  /** The newest settings, why they are not known, or nothing before the first answer. */
  settings(): CleanupSettings | string | undefined {
    return this.lastSettings;
  }

  look(): LookState {
    return this.lookFlight.running ? { kind: 'looking' } : (this.lastLook ?? { kind: 'none' });
  }

  async readSettings(): Promise<CleanupSettings | string> {
    await this.settingsFlight.request();

    return this.lastSettings ?? 'the settings of the Windows program were not read';
  }

  async lookNow(): Promise<TempPreviewResult> {
    await this.lookFlight.request();

    return this.lastLook?.result ?? { kind: 'failed', reason: 'the look gave no answer' };
  }

  onChange(listener: () => void): () => void {
    return this.listeners.add(listener);
  }
}
