import { failureText } from '../failureText';
import type { JsonObject, ReadOutcome } from '../client/outcome';
import { list } from '../panel/read';
import { safeText } from '../text/safeText';
import type { SettingValue } from './keyRules';

/** The daemon's `config get --json`: the value of each setting that counts now, and where it comes from. Pure. */

export type Layer = 'default' | 'machine' | 'user';

export interface Entry {
  readonly value: SettingValue;
  readonly layer: Layer;
  /** Why the daemon does not follow the person's value, or `''`. */
  readonly notice: string;
}

export interface EffectiveConfig {
  readonly distro: string;
  readonly entries: ReadonlyMap<string, Entry>;
  /** Why nothing is cleaned and nothing can be changed: the errors of the files, or `[]`. */
  readonly errors: readonly string[];
  readonly observeOnly: boolean;
}

const TEXT_MAX = 300;

function cleaned(value: unknown): SettingValue {
  if (typeof value === 'boolean' || typeof value === 'number') {
    return value;
  }

  return Array.isArray(value) ? value.map((member) => (typeof member === 'string' ? member : JSON.stringify(member))) : String(value);
}

function layerOf(value: unknown): Layer {
  return value === 'user' || value === 'machine' ? value : 'default';
}

function said(value: unknown): string {
  return safeText(String(value), TEXT_MAX);
}

function errorOf(error: JsonObject): string {
  return `${said(error.file)}, line ${said(error.line)}: ${said(error.message)}`;
}

function noticesOf(body: JsonObject): ReadonlyMap<string, string> {
  return new Map(list(body, 'configNotices').map((notice) => [String(notice.key), said(notice.message)]));
}

function configOf(body: JsonObject, distro: string): EffectiveConfig {
  const notices = noticesOf(body);
  const values = list(body, 'values').filter((entry) => typeof entry.key === 'string');

  return {
    distro,
    entries: new Map(values.map((entry) => [String(entry.key), { value: cleaned(entry.value), layer: layerOf(entry.layer), notice: notices.get(String(entry.key)) ?? '' }])),
    errors: list(body, 'configError').map(errorOf),
    observeOnly: body.observeOnly === true,
  };
}

/** The configuration, or the sentence that says why it was not read. An answer without settings is no configuration. */
export function configOutcome(outcome: ReadOutcome): EffectiveConfig | string {
  if (outcome.kind !== 'read') {
    return failureText(outcome).sentence;
  }
  const config = configOf(outcome.body, outcome.distro);

  return config.entries.size === 0 ? 'The daemon answered without any setting.' : config;
}

export function canWrite(config: EffectiveConfig): boolean {
  return !config.observeOnly && config.errors.length === 0;
}
