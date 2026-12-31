import type { ViewLevel } from '../panel/view';
import { safeText } from '../text/safeText';
import { canWrite, type EffectiveConfig, type Entry, type Layer } from './effectiveConfig';
import { BASE_FOLDER, DRY_RUN, isMachineKey, isUnusedKey, ruleOf, shapeOf, type KeyRule } from './keyRules';
import { CLEANING, LIMITS, WARNINGS, type KeyText } from './keyTexts';
import { shown } from './questions';
import type { SettingControl, SettingRow, SettingsPart, SettingsView } from './settingsView';

/** The Settings page from what the daemon answered. A setting that the daemon did not report is not shown. Pure. */

export interface SettingsState {
  readonly generation: number;
  /** The server that is shown, or `undefined` for this WSL. */
  readonly server: string | undefined;
  readonly config: EffectiveConfig | undefined;
  readonly reading: boolean;
  /** A question or a write is in progress. */
  readonly busy: boolean;
  /** The user of the distribution may not write its settings. */
  readonly forbidden: boolean;
  /** Nobody knows how the last write ended. */
  readonly unknown: boolean;
  readonly notice: string;
  readonly noticeLevel: ViewLevel;
}

const TEXT_MAX = 1024;
const SOURCES: Readonly<Record<Layer, string>> = { default: 'default', user: 'you', machine: "this computer's file" };
const MACHINE_ONLY = 'Only an administrator changes it, in /etc/wsl-care/config.json.';
const NEWER = 'A newer extension can change it.';

function options(rule: KeyRule, entry: Entry): readonly { value: string; on: boolean }[] {
  const on = Array.isArray(entry.value) ? entry.value : [String(entry.value)];

  return (rule.allowed ?? rule.oneOf ?? []).map((value) => ({ value, on: on.includes(value) }));
}

function plain(entry: Entry, why: string): SettingControl {
  return { kind: 'none', value: shown(entry.value), why };
}

const CONTROLS: { readonly [S in ReturnType<typeof shapeOf>]: (rule: KeyRule, entry: Entry, unit: string) => SettingControl } = {
  switch: (_rule, entry) => ({ kind: 'switch', on: entry.value === true }),
  number: (rule, entry, unit) => ({ kind: 'number', value: String(entry.value), min: String(rule.min), max: String(rule.max), unit }),
  choice: (rule, entry) => ({ kind: 'choice', options: options(rule, entry) }),
  checks: (rule, entry) => ({ kind: 'checks', options: options(rule, entry) }),
  list: (_rule, entry) => ({ kind: 'list', value: safeText(Array.isArray(entry.value) ? entry.value.join(', ') : '', TEXT_MAX) }),
  none: (rule, entry) => plain(entry, rule.name === BASE_FOLDER ? '' : 'It is not changed on this page.'),
};

function controlOf(key: string, entry: Entry, unit: string): SettingControl {
  const rule = ruleOf(key);

  return rule === undefined ? plain(entry, isMachineKey(key) ? MACHINE_ONLY : NEWER) : CONTROLS[shapeOf(rule)](rule, entry, unit);
}

function rowOf({ key, label, note }: KeyText, entry: Entry): SettingRow {
  const control = controlOf(key, entry, note);

  return {
    key: safeText(key, TEXT_MAX), label: safeText(label, TEXT_MAX), note: control.kind === 'switch' ? note : '', control,
    source: SOURCES[entry.layer], own: entry.layer === 'user' && ruleOf(key) !== undefined, warning: entry.notice, folder: key === BASE_FOLDER,
  };
}

function rowsOf(texts: readonly KeyText[], config: EffectiveConfig): readonly SettingRow[] {
  return texts.flatMap((text) => {
    const entry = config.entries.get(text.key);

    return entry === undefined ? [] : [rowOf(text, entry)];
  });
}

const NAMED: ReadonlySet<string> = new Set([DRY_RUN, ...[...CLEANING, ...LIMITS, ...WARNINGS].map(({ key }) => key)]);

function others(config: EffectiveConfig): readonly SettingRow[] {
  return rowsOf([...config.entries.keys()].filter((key) => !NAMED.has(key) && !isUnusedKey(key)).map((key) => ({ key, label: key, note: '' })), config);
}

function partsOf(config: EffectiveConfig): readonly SettingsPart[] {
  return [
    { id: 'cleaning', title: 'Cleaning', search: false, rows: rowsOf(CLEANING, config) },
    { id: 'limits', title: 'When to clean', search: false, rows: rowsOf(LIMITS, config) },
    { id: 'warnings', title: 'When to warn', search: false, rows: rowsOf(WARNINGS, config) },
    { id: 'all', title: 'All other settings', search: true, rows: others(config) },
  ];
}

function errorLines(config: EffectiveConfig): readonly string[] {
  return canWrite(config) ? [] : ['Nothing is cleaned, whatever the switches say, because a settings file has an error. Correct the file, then read again.', ...config.errors];
}

function when(holds: boolean, line: string): readonly string[] {
  return holds ? [line] : [];
}

function stopsOf({ config, server, forbidden, unknown }: SettingsState): readonly string[] {
  return [
    ...(config === undefined ? [] : errorLines(config)),
    ...when(server !== undefined, `These are the settings of ${server}. They can not be changed from here: log in there as the user of the timer and type wsl-care config set <key> <value>.`),
    ...when(forbidden, 'The default user of this distribution may not change the settings.'),
    ...when(unknown, 'It is not known if the last change was saved. Read the settings again before the next change.'),
  ];
}

const COUNTS = 'Now the timer removes nothing: it only counts. The switches below stay as they are.';
const CLEANS = 'Now the timer removes what the switched-on cleanups find.';

function timerOf(config: EffectiveConfig | undefined): Pick<SettingsView, 'timer' | 'timerLine'> {
  const entry = config?.entries.get(DRY_RUN);

  return entry === undefined ? { timer: undefined, timerLine: '' } : { timer: rowOf({ key: DRY_RUN, label: 'The timer', note: '' }, entry), timerLine: entry.value === false ? CLEANS : COUNTS };
}

function scopeOf({ server, config }: SettingsState): string {
  const wsl = config === undefined ? 'this WSL' : `this WSL (${safeText(config.distro, TEXT_MAX)})`;

  return `for ${server ?? wsl}`;
}

/** Whether a change may start on what the page shows now. */
export function isEditable({ reading, busy, forbidden, unknown, server, config }: SettingsState): boolean {
  const held = [reading, busy, forbidden, unknown, server !== undefined].includes(true);

  return !held && config !== undefined && canWrite(config);
}

export function buildSettingsView(state: SettingsState): SettingsView {
  const { generation, config, notice, noticeLevel } = state;

  return {
    generation, notice, noticeLevel, scope: scopeOf(state), stops: stopsOf(state), editable: isEditable(state), refresh: !state.reading && !state.busy,
    ...timerOf(config), parts: config === undefined ? [] : partsOf(config),
  };
}
