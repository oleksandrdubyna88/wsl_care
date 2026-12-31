import type { Modal } from '../cleanup/modalText';
import type { ReadOutcome } from '../client/outcome';
import { list, num, text } from '../panel/read';
import { localMinuteOf, sizeText } from '../text/format';
import { safeText } from '../text/safeText';
import type { EffectiveConfig } from './effectiveConfig';
import { DRY_RUN, type KeyRule, type SettingValue } from './keyRules';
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

/** What the newest run of the timer counted. A figure that is not there is said, never a zero. */
export function lastCount(runs: ReadOutcome): string {
  if (runs.kind !== 'read') {
    return 'What the last run counted could not be read.';
  }
  const [newest] = list(runs.body, 'runs').filter((run) => text(run, 'trigger') === 'timer').sort((a, b) => text(b, 'startedAt').localeCompare(text(a, 'startedAt')));
  const bytes = num(newest, 'wouldFreeBytes');

  return bytes === undefined ? 'No run has counted yet.' : `The timer run of ${localMinuteOf(text(newest, 'startedAt'))} counted ${sizeText(bytes)} with the settings of that time.`;
}

function hours(config: EffectiveConfig): string {
  const every = config.entries.get('timer.periodHours')?.value;

  return typeof every === 'number' ? `Every ${every} hours` : 'At each run';
}

function switchedOn(config: EffectiveConfig): string {
  const on = CLEANING.filter(({ key }) => config.entries.get(key)?.value === true).map(({ label }) => label);

  return `Switched on now (${on.length}): ${on.join(', ') || 'nothing'}.`;
}

/** The question before the timer may clean. */
export function timerQuestion(rule: KeyRule, config: EffectiveConfig, next: Next, count: string): Modal {
  return {
    message: 'Let the timer clean?',
    detail: [
      `Setting: ${DRY_RUN}. Now: ${shown(config.entries.get(DRY_RUN)?.value)}. New: ${nextText(rule, next)}.`,
      `${hours(config)} the timer will remove what the switched-on cleanups find. It no longer only counts.`,
      switchedOn(config), count,
    ].join('\n\n'),
    confirm: 'Let it clean',
  };
}

function effect(rule: KeyRule): string {
  return rule.safeDirection === 'none' ? 'The daemon will treat the new values as its own.' : 'After this change more can be removed or stopped than before.';
}

export function looserQuestion(rule: KeyRule, from: SettingValue, next: Next): Modal {
  const name = labelOf(rule.name);

  return {
    message: next === 'reset' ? `Reset "${name}"?` : `Change "${name}"?`,
    detail: [`Setting: ${rule.name}. Now: ${shown(from)}. New: ${nextText(rule, next)}.`, effect(rule)].join('\n\n'),
    confirm: next === 'reset' ? 'Reset' : 'Change',
  };
}
