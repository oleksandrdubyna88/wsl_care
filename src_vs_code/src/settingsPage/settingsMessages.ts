import type { WslcButtonId } from '../cleanup/wslcView';

/**
 * The closed set of messages that the Settings page may send, each checked exactly. A change carries the key, the new value as
 * text and the generation of the picture it was made on; the host checks all three (`settingsController.ts`, `keyRules.ts`).
 */

export type SettingsMessage =
  | { readonly type: 'ready' }
  | { readonly type: 'refresh' }
  | { readonly type: 'extensionSettings' }
  | { readonly type: 'logDatabase' }
  | { readonly type: 'chooseArchiveFolder'; readonly generation: number }
  | { readonly type: 'set'; readonly key: string; readonly value: string; readonly generation: number }
  /** *Look and clean now…* with the age that stands above the button. */
  | { readonly type: 'buildFolders'; readonly days: string; readonly generation: number }
  /** A button of WSL containers: one of them, or all three. */
  | { readonly type: 'wslc'; readonly id: WslcButtonId; readonly generation: number }
  /** *Stop after this part*. */
  | { readonly type: 'wslcStop' }
  | { readonly type: 'reset'; readonly key: string; readonly generation: number }
  | { readonly type: 'rendered'; readonly rows: number };

type Raw = Readonly<Record<string, unknown>>;

const LONGEST = 4096;

function isShort(value: unknown): value is string {
  return typeof value === 'string' && value.length <= LONGEST;
}

function isCount(value: unknown): boolean {
  return typeof value === 'number' && Number.isSafeInteger(value) && value >= 0;
}

const WSLC_BUTTONS: readonly WslcButtonId[] = ['A25', 'A26', 'A27', 'all'];

function isWslcButton(value: unknown): boolean {
  return WSLC_BUTTONS.some((id) => id === value);
}

/** The fields of each type besides `type`, with the check of each. */
const SHAPES: { readonly [K in SettingsMessage['type']]: Readonly<Record<string, (value: unknown) => boolean>> } = {
  ready: {},
  refresh: {},
  extensionSettings: {},
  logDatabase: {},
  chooseArchiveFolder: { generation: isCount },
  set: { key: isShort, value: isShort, generation: isCount },
  buildFolders: { days: isShort, generation: isCount },
  wslc: { id: isWslcButton, generation: isCount },
  wslcStop: {},
  reset: { key: isShort, generation: isCount },
  rendered: { rows: isCount },
};

const SETTINGS_MESSAGE_TYPES = Object.keys(SHAPES) as readonly SettingsMessage['type'][];

function fits(raw: Raw, shape: Readonly<Record<string, (value: unknown) => boolean>>): boolean {
  const keys = Object.keys(raw).filter((key) => key !== 'type');

  return keys.length === Object.keys(shape).length && keys.every((key) => Object.hasOwn(shape, key) && shape[key]?.(raw[key]) === true);
}

function isRecord(raw: unknown): raw is Raw {
  return typeof raw === 'object' && raw !== null && !Array.isArray(raw);
}

/** The message, or `undefined` for anything else, which starts nothing. */
export function parseSettingsMessage(raw: unknown): SettingsMessage | undefined {
  const type = isRecord(raw) ? SETTINGS_MESSAGE_TYPES.find((known) => known === raw.type) : undefined;

  return type !== undefined && fits(raw as Raw, SHAPES[type]) ? (raw as SettingsMessage) : undefined;
}
