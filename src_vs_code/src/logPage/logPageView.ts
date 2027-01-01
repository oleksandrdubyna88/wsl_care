import type { SourceId } from '../client/storeVerbs';
import type { LogKey } from '../logDatabase/logMachines';
import type { ViewLevel } from '../panel/view';

/** What the host posts to the page "Log database" (`media/logPage.js`): plain strings, numbers, booleans and arrays. */

export interface Card {
  readonly line: string;
  readonly level: ViewLevel;
  /** The folder or file; `''` while there is none. */
  readonly place: string;
}

export interface PcCard extends Card {
  /** There is a database that can be read: it can be moved and shown. */
  readonly readable: boolean;
  /** What a move or a restore left; `''` when there is nothing. */
  readonly old: string;
}

export interface HourChoice {
  readonly hours: number;
  readonly label: string;
  readonly chosen: boolean;
}

export interface ShareCard extends Card {
  readonly on: boolean;
  readonly copying: boolean;
  /** *Copy now* or *Try again*. */
  readonly copy: string;
  readonly hours: readonly HourChoice[];
  /** The schedule in words when none of the choices has it. */
  readonly schedule: string;
}

export interface LogRow {
  /** `''` for a machine that is in the database and no longer in the list. */
  readonly key: LogKey | '';
  readonly name: string;
  readonly collected: string;
  readonly runs: string;
  readonly state: string;
  readonly level: ViewLevel;
  readonly action: '' | 'update' | 'renew';
  /** Whose runs *Show runs* opens; `''` when there are none. */
  readonly source: SourceId | '';
}

export interface OtherPc {
  readonly name: string;
  readonly line: string;
  readonly level: ViewLevel;
  /** One of its machines, mostly one that only that PC collects, and its name. */
  readonly source: SourceId | '';
  readonly sourceName: string;
}

export interface LogPageView {
  readonly pc: PcCard;
  readonly share: ShareCard;
  readonly rows: readonly LogRow[];
  readonly others: readonly OtherPc[];
  /** What runs now; `''` while only a question is open, or nothing. */
  readonly busy: string;
  /** The buttons that change something may be pressed. */
  readonly free: boolean;
  /** The status is being read because the person asked. */
  readonly reading: boolean;
  readonly notice: string;
  readonly noticeLevel: ViewLevel;
}
