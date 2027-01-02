import table from './settingKeys.json';

/**
 * What the daemon's register says about each setting (`settingKeys.json`, written from `contracts/config-keys.json` by
 * `scripts/setting-keys.mjs`): its shape, its range, and which direction of change is the safe one. Pure.
 */

export type SettingValue = boolean | number | string | readonly string[];

type SafeDirection = 'none' | 'higher' | 'lower' | 'on' | 'off' | 'subset' | 'superset';

export interface KeyRule {
  readonly name: string;
  readonly shape: string;
  readonly default: unknown;
  readonly safeDirection: SafeDirection;
  readonly min?: number;
  readonly max?: number;
  readonly zeroIsUnbounded?: boolean;
  readonly allowed?: readonly string[];
  readonly oneOf?: readonly string[];
}

declare const KNOWN: unique symbol;

/** A key of the compiled table: only `settingKeyOf` makes one, so no text of the page can become argv. */
export type SettingKey = string & { readonly [KNOWN]: true };

export const DRY_RUN = 'dryRun';
export const BASE_FOLDER = 'archive.baseFolder';
/** Root's own setting. The page changes it with a verb of its own (`update auto`), never with `config set`. */
export const AUTO_UPDATE = 'update.auto';
const AUTO_UPDATE_RULE: KeyRule = { name: AUTO_UPDATE, shape: 'bool', default: true, safeDirection: 'none' };

const RULES: ReadonlyMap<string, KeyRule> = new Map((table.keys as readonly KeyRule[]).map((rule) => [rule.name, rule]));
const MACHINE: ReadonlySet<string> = new Set(table.machine);
const UNUSED: ReadonlySet<string> = new Set(table.unused);

export function ruleOf(key: string): KeyRule | undefined {
  return key === AUTO_UPDATE ? AUTO_UPDATE_RULE : RULES.get(key);
}

export function settingKeyOf(key: string): SettingKey | undefined {
  return RULES.has(key) ? (key as SettingKey) : undefined;
}

/** Only an administrator sets it, in the file of the computer. */
export function isMachineKey(key: string): boolean {
  return MACHINE.has(key);
}

/** No daemon code reads it, so the page does not show it. */
export function isUnusedKey(key: string): boolean {
  return UNUSED.has(key);
}

type Edit = { readonly value: SettingValue; readonly text: string } | { readonly problem: string };

const WINDOWS_ONLY = 'Only the wsl-care program of Windows uses it, and that program reads a settings file of its own in Windows.';

/** Settings that this page shows and does not write, with the reason: one key, or all that start with the text before the dot. */
const ELSEWHERE: readonly (readonly [string, string])[] = [
  ['auto.A12', 'The timer never does it. It runs only from a terminal.'],
  ['auto.A23', WINDOWS_ONLY], ['temp.', WINDOWS_ONLY], ['windowsTasks.', WINDOWS_ONLY],
  ['disk.volumeSampleMaxAgePeriods', WINDOWS_ONLY], ['disk.volumeReadTimeoutSeconds', WINDOWS_ONLY],
  [BASE_FOLDER, ''], ['worktrees.roots', 'It is not changed on this page.'],
];

/** Why the page only shows this setting, or `undefined` when it can change it. */
export function elsewhere(key: string): string | undefined {
  return ELSEWHERE.find(([start]) => (start.endsWith('.') ? key.startsWith(start) : key === start))?.[1];
}

type Shape = 'switch' | 'number' | 'choice' | 'checks' | 'list' | 'none';

function textShape(rule: KeyRule): Shape {
  return rule.oneOf === undefined ? 'none' : 'choice';
}

function listShape(rule: KeyRule): Shape {
  return (rule.allowed ?? []).length > 0 ? 'checks' : 'list';
}

const SHAPES: Readonly<Record<string, (rule: KeyRule) => Shape>> = { bool: () => 'switch', int: () => 'number', text: textShape, textList: listShape };

/** Which control changes this setting on the page; `none` for one that is only shown. */
export function shapeOf(rule: KeyRule): Shape {
  return elsewhere(rule.name) === undefined ? (SHAPES[rule.shape]?.(rule) ?? 'none') : 'none';
}

function numberEdit(rule: KeyRule, raw: string): Edit {
  const [min, max] = [Number(rule.min), Number(rule.max)];
  const value = /^\d{1,9}$/.test(raw.trim()) ? Number(raw) : Number.NaN;

  return value === Math.min(Math.max(value, min), max) ? { value, text: String(value) } : { problem: `A whole number from ${min} to ${max} is needed.` };
}

function oneOfEdit(allowed: readonly string[], raw: string): Edit {
  return allowed.includes(raw) ? { value: raw, text: raw } : { problem: `One of these is needed: ${allowed.join(', ')}.` };
}

function membersOf(raw: string): readonly string[] {
  return [...new Set(raw.split(',').map((member) => member.trim()).filter((member) => member !== ''))];
}

/** An agent that a person described in `aiAgents.extra`; the daemon judges the rest of the name, and refuses it in any other list. */
const MANUAL_AGENT = 'manual:';

function listEdit(raw: string, allowed?: readonly string[]): Edit {
  const value = membersOf(raw);
  const unknown = allowed === undefined ? undefined : value.find((member) => !allowed.includes(member) && !member.startsWith(MANUAL_AGENT));

  return unknown === undefined ? { value, text: value.join(',') } : { problem: `Only these are possible: ${(allowed ?? []).join(', ')}.` };
}

const EDITS: { readonly [S in Shape]: (rule: KeyRule, raw: string) => Edit } = {
  switch: (_rule, raw) => (raw === 'true' || raw === 'false' ? { value: raw === 'true', text: raw } : { problem: 'On or off is needed.' }),
  number: numberEdit,
  choice: (rule, raw) => oneOfEdit(rule.oneOf ?? [], raw),
  checks: (rule, raw) => listEdit(raw, rule.allowed),
  list: (_rule, raw) => listEdit(raw),
  none: () => ({ problem: 'This setting is not changed here.' }),
};

/** What the page sent, as the value and the daemon's spelling of it; the daemon judges it again. */
export function editOf(rule: KeyRule, raw: string): Edit {
  return EDITS[shapeOf(rule)](rule, raw);
}

/** The place of a value in its order: its number (0 is above all where it means "no limit"), or its place in the fixed list. */
function rank(rule: KeyRule, value: SettingValue): number {
  if (rule.oneOf !== undefined) {
    return rule.oneOf.indexOf(String(value));
  }

  return rule.zeroIsUnbounded === true && value === 0 ? Number.POSITIVE_INFINITY : Number(value);
}

function addsMember(from: SettingValue, to: SettingValue): boolean {
  return Array.isArray(from) && Array.isArray(to) && to.some((member) => !from.includes(member));
}

const LOOSER: { readonly [D in SafeDirection]: (rule: KeyRule, from: SettingValue, to: SettingValue) => boolean } = {
  higher: (rule, from, to) => rank(rule, to) < rank(rule, from),
  lower: (rule, from, to) => rank(rule, to) > rank(rule, from),
  on: (_rule, _from, to) => to !== true,
  off: (_rule, _from, to) => to !== false,
  subset: (_rule, from, to) => addsMember(from, to),
  // A list of what stays: a member that is taken away lets more go.
  superset: (_rule, from, to) => addsMember(to, from),
  none: (_rule, from, to) => addsMember(from, to),
};

export function sameValue(a: SettingValue, b: SettingValue): boolean {
  return String(a) === String(b);
}

/** Whether this change can let more be removed, so the person is asked first. Every new member of a list counts, or every missing one where the list names what stays. */
export function isLooser(rule: KeyRule, from: SettingValue, to: SettingValue): boolean {
  return !sameValue(from, to) && LOOSER[rule.safeDirection](rule, from, to);
}

/** A reset can end at a value that nobody sees before: it is asked wherever a direction is safe, and for each list. */
export function resetAsks(rule: KeyRule): boolean {
  return rule.safeDirection !== 'none' || rule.shape === 'textList';
}
