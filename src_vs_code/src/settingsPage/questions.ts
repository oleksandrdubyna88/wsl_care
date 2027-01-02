import type { Modal } from '../cleanup/modalText';
import type { ReadOutcome } from '../client/outcome';
import { list, num, text } from '../panel/read';
import { localMinuteOf, sizeText } from '../text/format';
import { safeText } from '../text/safeText';
import type { EffectiveConfig } from './effectiveConfig';
import { DRY_RUN, elsewhere, type KeyRule, type SettingValue } from './keyRules';
import { CLEANING, labelOf } from './keyTexts';

/** The questions before a change that can let more be removed. Pure. */

const TEXT_MAX = 300;

function words(value: unknown): string {
  return Array.isArray(value) ? value.join(', ') : String(value);
}

export function shown(value: unknown): string {
  if (typeof value === 'boolean') {
    return value ? 'on' : 'off';
  }

  return safeText(words(value), TEXT_MAX) || '(empty)';
}

/** The new value of a change, or what a reset ends at. */
export type Next = { readonly value: SettingValue } | 'reset';

function nextText(rule: KeyRule, next: Next): string {
  return next === 'reset' ? `the default (${shown(rule.default)}), or what the file of this computer says` : shown(next.value);
}

/** What the newest run of the timer that counted found. A figure that is not there is said, never a zero. */
export function lastCount(runs: ReadOutcome): string {
  if (runs.kind !== 'read') {
    return 'What the last run counted could not be read.';
  }
  const [newest] = list(runs.body, 'runs').filter((run) => text(run, 'trigger') === 'timer' && num(run, 'wouldFreeBytes') !== undefined).sort((a, b) => text(b, 'startedAt').localeCompare(text(a, 'startedAt')));

  return newest === undefined ? 'No timer run of the last 7 days has counted.' : `The timer run of ${localMinuteOf(text(newest, 'startedAt'))} counted ${sizeText(num(newest, 'wouldFreeBytes') ?? 0)} with the settings of that time.`;
}

/** How often the timer runs. The watch over MCP servers and relays has a timer of its own. */
function rhythm(config: EffectiveConfig): string {
  const [hours, minutes] = ['timer.periodHours', 'mcpWatchdog.periodMinutes'].map((key) => String(config.entries.get(key)?.value ?? '?'));

  return `Every ${hours} hours (MCP servers and relays: every ${minutes} minutes)`;
}

/** The daemon only counts in the first days after the timer's first run, whatever the setting says. */
export function firstDays(config: EffectiveConfig): string {
  const days = Number(config.entries.get('timer.firstDryWindowDays')?.value ?? 0);

  return days > 0 ? ` In the first ${days} days after its first run it still only counts.` : '';
}

function switchedOn(config: EffectiveConfig): string {
  const on = CLEANING.filter(({ key }) => config.entries.get(key)?.value === true && elsewhere(key) === undefined).map(({ label }) => label);

  return `Switched on now (${on.length}): ${on.join(', ') || 'nothing'}.`;
}

/** The question before the timer may clean. */
export function timerQuestion(config: EffectiveConfig, count: string): Modal {
  return {
    message: 'Let the timer clean?',
    detail: [
      `Setting: ${DRY_RUN}. Now: ${shown(config.entries.get(DRY_RUN)?.value)}. New: ${shown(false)}.`,
      `${rhythm(config)} the timer will remove what the switched-on cleanups find.${firstDays(config)}`,
      switchedOn(config), count,
    ].join('\n\n'),
    confirm: 'Let it clean',
  };
}

function turnedOn(config: EffectiveConfig): string {
  if (config.entries.get('update.check')?.value === false) {
    return 'The wsl-care daemon does not look for new versions here (update.check is off). So it will install none until an administrator switches that on too.';
  }
  const hours = config.entries.get('update.minAgeHours');

  return `The wsl-care daemon will install each new version of itself as root${hours === undefined ? '' : `, when it is at least ${String(hours.value)} hours old`}.`;
}

/** The question before automatic updates are switched: root's own setting, in either direction. */
export function updatesQuestion(config: EffectiveConfig, on: boolean): Modal {
  return on
    ? { message: 'Turn on automatic updates?', detail: turnedOn(config), confirm: 'Turn on' }
    : { message: 'Turn off automatic updates?', detail: 'New versions of the wsl-care daemon are then installed only when you do it, on the Machines page.', confirm: 'Turn off' };
}

const MORE = 'After this change more can be removed or stopped than before.';
const WHAT_FILES = 'This list says which files the timer and the button may remove.';
const ENDS_PROGRAMS = 'The timer may end the programs of this list when they do nothing.';

/** The settings whose own words say more than their direction. */
const EFFECTS: Readonly<Record<string, string>> = {
  [DRY_RUN]: 'The timer will only count and remove nothing. But if the file of this computer switches the counting off, the timer will remove what the switched-on cleanups find.',
  'mcpServers.programs': ENDS_PROGRAMS,
  'mcpServers.watched': ENDS_PROGRAMS,
  'wslContainers.volumes': `${WHAT_FILES} In these volumes of WSL containers old large files can be removed. They can be the only copy.`,
  'wslContainers.writableVolumes': 'In these volumes the timer trusts the dates of the last read. A container that opens one of them read-only (:ro) leaves no date, and then the timer can remove files that are in use.',
  'wslContainers.keepFiles': `${WHAT_FILES} What no pattern of it names any more can be removed when it is old enough.`,
  'walk.repositoryFolders': 'wsl-care only measures the build output in these folders, with the next daily measurement. No cleanup gets a new folder by it.',
};

function effect(rule: KeyRule): string {
  return EFFECTS[rule.name] ?? (rule.safeDirection === 'none' ? 'The daemon will use the new list from its next run on.' : MORE);
}

export function looserQuestion(rule: KeyRule, from: SettingValue, next: Next): Modal {
  const name = labelOf(rule.name);

  return {
    message: next === 'reset' ? `Reset "${name}"?` : `Change "${name}"?`,
    detail: [`Setting: ${rule.name}. Now: ${shown(from)}. New: ${nextText(rule, next)}.`, effect(rule)].join('\n\n'),
    confirm: next === 'reset' ? 'Reset' : 'Change',
  };
}
