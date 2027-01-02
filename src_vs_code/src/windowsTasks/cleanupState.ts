import { WINDOWS_SIDE } from '../client/windowsStatus';
import type { DryState, WindowsReadOutcome } from '../client/windowsTasks';
import { canWrite, configOutcome, type EffectiveConfig } from '../settingsPage/effectiveConfig';
import { localTimeOf } from '../text/format';

/**
 * What the cleanup of the Windows temp folder (A23) does when its task starts NOW, from the two answers of the Windows program that decide it:
 * its settings (`config get`) and the dry state of the cleanup's OWN render. Pure. The page and both questions take it from here, so that they
 * can never say two things. What no answer proves is `notKnown`, and then nothing is promised and nothing is started.
 */

/** The settings of the Windows program that the cleanup uses. Only read: no part of the extension writes them. */
export interface CleanupSettings {
  /** The names that it may delete. */
  readonly names: readonly string[];
  readonly olderThanDays: number;
  /** How many days a new task only counts. */
  readonly firstDays: number;
  /** The switch `auto.A23`. */
  readonly on: boolean;
  /** How many entries one run takes, and how many names a record lists. */
  readonly perRun: number;
  readonly listed: number;
  /** The settings files have an error: the program then deletes nothing. */
  readonly broken: boolean;
}

export type CleanupDoes =
  | { readonly kind: 'notKnown' }
  | { readonly kind: 'broken' }
  | { readonly kind: 'switchedOff' }
  | { readonly kind: 'counts'; readonly dry: DryState; readonly firstDays: number }
  | { readonly kind: 'deletes' };

const NUMBERS = { olderThanDays: 'temp.olderThanDays', firstDays: 'timer.firstDryWindowDays', perRun: 'temp.maxItemsPerRun', listed: 'preview.maxItems' } as const;

function numbersOf(config: EffectiveConfig): Readonly<Record<keyof typeof NUMBERS, number>> | undefined {
  const values = Object.entries(NUMBERS).map(([name, key]) => [name, valueOf(config, key)] as const);

  return values.every(([, value]) => typeof value === 'number') ? (Object.fromEntries(values) as Readonly<Record<keyof typeof NUMBERS, number>>) : undefined;
}

function valueOf(config: EffectiveConfig, key: string): unknown {
  return config.entries.get(key)?.value;
}

function settingsIn(config: EffectiveConfig): CleanupSettings | string {
  const [numbers, names, on] = [numbersOf(config), valueOf(config, 'temp.allowGlobs'), valueOf(config, 'auto.A23')];
  if (numbers === undefined || !Array.isArray(names) || typeof on !== 'boolean') {
    return 'the Windows program did not name all settings of this cleanup';
  }

  return { ...numbers, names: names as readonly string[], on, broken: !canWrite(config) };
}

export function whyNotRead(outcome: Exclude<WindowsReadOutcome, { kind: 'read' }>): string {
  return outcome.kind === 'readRefused' ? outcome.detail : outcome.reason;
}

/** `config get` of the Windows program as the settings of the cleanup, or why they are not known. */
export function cleanupSettingsOf(outcome: WindowsReadOutcome): CleanupSettings | string {
  if (outcome.kind !== 'read') {
    return whyNotRead(outcome);
  }
  const config = configOutcome({ ...outcome, distro: WINDOWS_SIDE });

  return typeof config === 'string' ? config : settingsIn(config);
}

/** An error in the settings stands above the switch, and the switch above the dry state: that is the order of the daemon. */
function withSettings(settings: CleanupSettings, dry: DryState | undefined): CleanupDoes {
  if (settings.broken) {
    return { kind: 'broken' };
  }

  return settings.on ? withDry(settings, dry) : { kind: 'switchedOff' };
}

function withDry(settings: CleanupSettings, dry: DryState | undefined): CleanupDoes {
  if (dry === undefined) {
    return { kind: 'notKnown' };
  }

  return dry.dryRun ? { kind: 'counts', dry, firstDays: settings.firstDays } : { kind: 'deletes' };
}

export function cleanupDoes(settings: CleanupSettings | string | undefined, dry: DryState | undefined): CleanupDoes {
  return typeof settings === 'object' ? withSettings(settings, dry) : { kind: 'notKnown' };
}

// ---- the words ----

/** How long it only counts, as the end of a sentence; `''` when its first days are over. */
export function countingDays({ dry, firstDays }: Extract<CleanupDoes, { kind: 'counts' }>, now: number): { readonly until: string } | { readonly fromFirstRun: number } | undefined {
  if (dry.week === 'running' && dry.until !== undefined) {
    return { until: localTimeOf(dry.until, now, 'today ') };
  }

  return dry.week === 'passed' ? undefined : { fromFirstRun: firstDays };
}

export function days(count: number): string {
  return count === 1 ? '1 day' : `${count} days`;
}

/** What may go: the list of names and the age, in one sentence each. */
export function ruleText({ names, olderThanDays }: CleanupSettings): string {
  const list = names.length === 0 ? 'The list of names is empty, so nothing may go.' : `A name must be on this list: ${names.join(', ')}.`;

  return `${list} A folder goes with everything in it, and only when nothing in it changed for ${days(olderThanDays)}.`;
}
