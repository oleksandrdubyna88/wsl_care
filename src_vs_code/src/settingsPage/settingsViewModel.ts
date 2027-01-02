import { AGE_KEY } from '../cleanup/buildFolders';
import type { BuildFoldersView } from '../cleanup/buildFoldersView';
import { isJson, text } from '../panel/read';
import type { ViewLevel } from '../panel/view';
import { safeText } from '../text/safeText';
import { canWrite, type EffectiveConfig, type Entry, type Layer } from './effectiveConfig';
import { AUTO_UPDATE, BASE_FOLDER, DRY_RUN, elsewhere, isMachineKey, isUnusedKey, ruleOf, shapeOf, type KeyRule } from './keyRules';
import { CLEANING, LIMITS, UPDATES, WARNINGS, type KeyText } from './keyTexts';
import { firstDays, shown } from './questions';
import type { BuildFoldersBlock, SettingControl, SettingRow, SettingsPart, SettingsView } from './settingsView';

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
  /** `status.timerSkips` of the machine: the cleanups that its timer leaves out, and why. */
  readonly skips: unknown;
}

const TEXT_MAX = 1024;
/** The longest list that the page may send back (`settingsMessages.ts`). */
const LIST_MAX = 4096;
const SOURCES: Readonly<Record<Layer, string>> = { default: 'default', user: 'you', machine: "this computer's file" };
const MACHINE_ONLY = 'Only an administrator changes it, in /etc/wsl-care/config.json.';
const NEWER = 'A newer extension can change it.';

function options(rule: KeyRule, entry: Entry): readonly { value: string; on: boolean }[] {
  const on: readonly string[] = Array.isArray(entry.value) ? entry.value : [String(entry.value)];
  const known = rule.allowed ?? rule.oneOf ?? [];

  return [...known, ...on.filter((value) => !known.includes(value))].map((value) => ({ value, on: on.includes(value) }));
}

function plain(entry: Entry, why: string): SettingControl {
  return { kind: 'none', value: shown(entry.value), why };
}

/** A list that would not come back whole from the page is not offered for a change. */
function listControl(entry: Entry): SettingControl {
  const value = Array.isArray(entry.value) ? entry.value.join(', ') : '';

  return safeText(value, LIST_MAX) === value ? { kind: 'list', value } : plain(entry, 'It is too long for this page, or it holds characters that the page can not show.');
}

const CONTROLS: { readonly [S in ReturnType<typeof shapeOf>]: (rule: KeyRule, entry: Entry, unit: string) => SettingControl } = {
  switch: (_rule, entry) => ({ kind: 'switch', on: entry.value === true }),
  number: (rule, entry, unit) => ({ kind: 'number', value: String(entry.value), min: String(rule.min), max: String(rule.max), unit }),
  choice: (rule, entry) => ({ kind: 'choice', options: options(rule, entry) }),
  checks: (rule, entry) => ({ kind: 'checks', options: options(rule, entry) }),
  list: (_rule, entry) => listControl(entry),
  none: (rule, entry) => plain(entry, elsewhere(rule.name) ?? 'It is not changed on this page.'),
};

function controlOf(key: string, entry: Entry, unit: string): SettingControl {
  const rule = ruleOf(key);

  return rule === undefined ? plain(entry, isMachineKey(key) ? MACHINE_ONLY : NEWER) : CONTROLS[shapeOf(rule)](rule, entry, unit);
}

function canReset(key: string): boolean {
  const rule = ruleOf(key);

  return rule !== undefined && shapeOf(rule) !== 'none';
}

function rowOf({ key, label, note }: KeyText, entry: Entry): SettingRow {
  const control = controlOf(key, entry, note);

  return {
    key: safeText(key, TEXT_MAX), label: safeText(label, TEXT_MAX), note: control.kind === 'switch' ? note : '', control,
    source: SOURCES[entry.layer], own: entry.layer === 'user' && canReset(key), warning: entry.notice, folder: key === BASE_FOLDER,
  };
}

function rowsOf(texts: readonly KeyText[], config: EffectiveConfig): readonly SettingRow[] {
  return texts.flatMap((text) => {
    const entry = config.entries.get(text.key);

    return entry === undefined ? [] : [rowOf(text, entry)];
  });
}

const NAMED: ReadonlySet<string> = new Set([DRY_RUN, ...[...UPDATES, ...CLEANING, ...LIMITS, ...WARNINGS].map(({ key }) => key)]);

function others(config: EffectiveConfig): readonly SettingRow[] {
  return rowsOf([...config.entries.keys()].filter((key) => !NAMED.has(key) && !isUnusedKey(key)).map((key) => ({ key, label: key, note: '' })), config);
}

/** The switch of the cleanup that only the Windows program does. Its page shows the one that counts, so this one stands here only without that page. */
const ON_WINDOWS = 'auto.A23';

/** A cleanup that is on and that the timer leaves out all the same: a server with several login accounts. */
function cleaningRows(config: EffectiveConfig, skips: unknown, windows: boolean): readonly SettingRow[] {
  const ids = isJson(skips) && Array.isArray(skips.actions) ? skips.actions.filter((id) => typeof id === 'string') : [];
  const left: ReadonlySet<string> = new Set(ids.map((id) => `auto.${id}`));
  const why = safeText(`the timer leaves it out here, because ${text(skips, 'reason') || 'the daemon gives no reason'}`, TEXT_MAX);

  const isLeft = ({ key, warning }: SettingRow): boolean => left.has(key) && warning === '' && config.entries.get(key)?.value === true;

  return rowsOf(CLEANING.filter(({ key }) => !windows || key !== ON_WINDOWS), config).map((row) => (isLeft(row) ? { ...row, warning: why } : row));
}

/** Automatic updates that are on and install nothing, because the daemon does not look for new versions. */
function updateRows(config: EffectiveConfig): readonly SettingRow[] {
  const blind = config.entries.get(AUTO_UPDATE)?.value === true && config.entries.get('update.check')?.value === false;

  return rowsOf(UPDATES, config).map((row) => (blind && row.key === AUTO_UPDATE ? { ...row, warning: 'it does not look for new versions (update.check is off), so it installs none' } : row));
}

function partsOf(config: EffectiveConfig, skips: unknown, windows: boolean): readonly SettingsPart[] {
  return [
    { id: 'updates', title: 'Updates', search: false, rows: updateRows(config) },
    { id: 'cleaning', title: 'Cleaning', search: false, rows: cleaningRows(config, skips, windows) },
    { id: 'limits', title: 'When to clean', search: false, rows: rowsOf(LIMITS, config) },
    { id: 'warnings', title: 'When to warn', search: false, rows: rowsOf(WARNINGS, config) },
    { id: 'all', title: 'All other settings', search: true, rows: others(config) },
  ].filter(({ id, rows }) => id !== 'updates' || rows.length > 0);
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
    ...when(server !== undefined, `These are the settings of ${server}. They can not be changed from here: log in there as root and write them into /etc/wsl-care/config.json. wsl-care config get shows there which file each value comes from: a value in an account's own file wins.`),
    ...when(server !== undefined && config?.entries.has(AUTO_UPDATE) === true, 'Automatic updates are switched there as root: wsl-care update auto on, or off.'),
    ...when(forbidden, 'The default user of this distribution may not change the settings.'),
    ...when(unknown, 'It is not known if the last change was saved. Read the settings again before the next change.'),
  ];
}

const COUNTS = 'Now the timer removes nothing: it only counts. The switches below stay as they are.';
const CLEANS = 'Now the timer removes what the switched-on cleanups find.';
const HELD = 'Now the timer removes nothing, because a settings file has an error.';

function timerLine(config: EffectiveConfig, cleans: boolean): string {
  if (!canWrite(config)) {
    return HELD;
  }

  return cleans ? `${CLEANS}${firstDays(config)}` : COUNTS;
}

function timerOf(config: EffectiveConfig | undefined): Pick<SettingsView, 'timer' | 'timerLine'> {
  const entry = config?.entries.get(DRY_RUN);

  return config === undefined || entry === undefined ? { timer: undefined, timerLine: '' } : { timer: rowOf({ key: DRY_RUN, label: 'The timer', note: '' }, entry), timerLine: timerLine(config, entry.value === false) };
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

const BROKEN = 'Not possible now: a settings file has an error.';

/** The button waits while the settings are read or changed, and while nothing may be cleaned at all. */
function heldBack(view: BuildFoldersView, state: SettingsState, config: EffectiveConfig): BuildFoldersView {
  const broken = !canWrite(config);
  const held = [state.reading, state.busy, state.unknown, broken].includes(true);

  return { ...view, lines: [...view.lines, ...when(broken, BROKEN)], button: held && view.button !== undefined ? { ...view.button, enabled: false } : view.button };
}

/** Only below an age that is shown, of the same machine: after another choice the status and the settings do not arrive together. */
function blockOf(state: SettingsState, view: BuildFoldersView, config: EffectiveConfig): BuildFoldersBlock | undefined {
  const age = config.entries.get(AGE_KEY);

  return age === undefined || view.distro !== config.distro ? undefined : { ...heldBack(view, state, config), key: AGE_KEY, days: String(age.value) };
}

export function buildFoldersBlock(state: SettingsState, view: BuildFoldersView | undefined): BuildFoldersBlock | undefined {
  const { config } = state;

  return config === undefined || view === undefined ? undefined : blockOf(state, view, config);
}

/** `windowsProgram`: this extension has the Windows program. Its page is offered beside the settings of this PC, never beside a server's. */
export function buildSettingsView(state: SettingsState, folders: BuildFoldersView | undefined, windowsProgram: boolean): SettingsView {
  const { generation, config, notice, noticeLevel } = state;
  const windowsCleaning = windowsProgram && state.server === undefined;
  const parts = config === undefined ? [] : partsOf(config, state.skips, windowsCleaning);

  return {
    generation, notice, noticeLevel, scope: scopeOf(state), stops: stopsOf(state), editable: isEditable(state), refresh: !state.reading && !state.busy,
    ...timerOf(config), parts,
    buildFolders: buildFoldersBlock(state, folders), windowsCleaning,
  };
}
