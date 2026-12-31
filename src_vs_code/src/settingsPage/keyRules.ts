import table from './settingKeys.json';

/**
 * What the daemon's register says about each setting (`settingKeys.json`, written from `contracts/config-keys.json` by
 * `scripts/setting-keys.mjs`): its shape, its range, and which direction of change is the safe one. Pure.
 */

export type SettingValue = boolean | number | string | readonly string[];

export type SafeDirection = 'none' | 'higher' | 'lower' | 'on' | 'off' | 'subset';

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

const RULES: ReadonlyMap<string, KeyRule> = new Map((table.keys as readonly KeyRule[]).map((rule) => [rule.name, rule]));
const MACHINE: ReadonlySet<string> = new Set(table.machine);
const UNUSED: ReadonlySet<string> = new Set(table.unused);

export function ruleOf(key: string): KeyRule | undefined {
  return RULES.get(key);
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

export type Edit = { readonly value: SettingValue; readonly text: string } | { readonly problem: string };

/** Lists that the page can not write: one is read from a file, one belongs to the Windows program. */
const ELSEWHERE: ReadonlySet<string> = new Set(['worktrees.roots']);

type Shape = 'switch' | 'number' | 'choice' | 'checks' | 'list' | 'none';

function textShape(rule: KeyRule): Shape {
  return rule.oneOf === undefined ? 'none' : 'choice';
}

function listShape(rule: KeyRule): Shape {
  if (ELSEWHERE.has(rule.name)) {
    return 'none';
  }

  return (rule.allowed ?? []).length > 0 ? 'checks' : 'list';
}

const SHAPES: Readonly<Record<string, (rule: KeyRule) => Shape>> = { bool: () => 'switch', int: () => 'number', text: textShape, textList: listShape };

/** Which control changes this setting on the page; `none` for one that is only shown. */
export function shapeOf(rule: KeyRule): Shape {
  return SHAPES[rule.shape]?.(rule) ?? 'none';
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

function listEdit(raw: string, allowed?: readonly string[]): Edit {
  const value = membersOf(raw);
  const unknown = allowed === undefined ? undefined : value.find((member) => !allowed.includes(member));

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

/** The place of a value on the way to "safer": a larger number, or a later word of a fixed list. */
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
  none: (_rule, from, to) => addsMember(from, to),
};

export function sameValue(a: SettingValue, b: SettingValue): boolean {
  return String(a) === String(b);
}

/** Whether this change can let more be removed, so the person is asked first. Every new member of any list counts. */
export function isLooser(rule: KeyRule, from: SettingValue, to: SettingValue): boolean {
  return !sameValue(from, to) && LOOSER[rule.safeDirection](rule, from, to);
}

/** A reset can end at a value that nobody sees before: it is asked wherever a direction is safe, and for each list. */
export function resetAsks(rule: KeyRule): boolean {
  return rule.safeDirection !== 'none' || rule.shape === 'textList';
}
