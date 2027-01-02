import type { BuildFoldersView } from '../cleanup/buildFoldersView';
import type { WslcBlock } from '../cleanup/wslcView';
import type { ViewLevel } from '../panel/view';

/** What the host posts to the Settings page (`media/settings.js`): plain strings, numbers, booleans and arrays. */

export type SettingControl =
  | { readonly kind: 'switch'; readonly on: boolean }
  | { readonly kind: 'number'; readonly value: string; readonly min: string; readonly max: string; readonly unit: string }
  /** One of `options` is on for a choice; any number of them for a set of checks. */
  | { readonly kind: 'choice' | 'checks'; readonly options: readonly { readonly value: string; readonly on: boolean }[] }
  | { readonly kind: 'list'; readonly value: string }
  | { readonly kind: 'none'; readonly value: string; readonly why: string };

export interface SettingRow {
  readonly key: string;
  readonly label: string;
  readonly note: string;
  readonly control: SettingControl;
  /** Where the value comes from, in words. */
  readonly source: string;
  /** The person set it, so it can be reset. */
  readonly own: boolean;
  /** Why the daemon does not follow it, or `''`. */
  readonly warning: string;
  /** *Choose archive folder…* stands here. */
  readonly folder: boolean;
}

export interface SettingsPart {
  readonly id: string;
  readonly title: string;
  /** The last part has a search. */
  readonly search: boolean;
  readonly rows: readonly SettingRow[];
}

/** The old build folders below their settings. It is also posted alone: a whole new view would drop what the person types. */
export interface BuildFoldersBlock extends BuildFoldersView {
  /** The setting of the age, and the age that the button uses. */
  readonly key: string;
  readonly days: string;
}

/** A button of WSL containers with its state. They are also posted alone. */
export interface WslcSettingsBlock extends WslcBlock {
  /** The setting below which it stands. */
  readonly after: string;
  /** The settings that it uses: what is typed there must be applied first. */
  readonly keys: readonly string[];
}

export interface SettingsView {
  readonly generation: number;
  readonly scope: string;
  readonly notice: string;
  readonly noticeLevel: ViewLevel;
  /** What stands above the settings: why they can not be changed, one line each. */
  readonly stops: readonly string[];
  /** The controls may be used. */
  readonly editable: boolean;
  readonly refresh: boolean;
  /** The switch between counting and cleaning; `undefined` while nothing was read. */
  readonly timer: SettingRow | undefined;
  readonly timerLine: string;
  readonly parts: readonly SettingsPart[];
  readonly buildFolders: BuildFoldersBlock | undefined;
  readonly wslc: readonly WslcSettingsBlock[];
  /** The settings below which a block can stand, also one that comes later. */
  readonly wslcPlaces: readonly string[];
}
