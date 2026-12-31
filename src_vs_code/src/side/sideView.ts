import type { RowId } from '../cleanup/rowIds';
import type { CleanupControls, GpuView, PageAction, ViewLevel } from '../panel/view';
import type { Reminder } from '../reminders/reminders';

/** What the host posts to the side panel (`media/side.js`): plain strings, numbers and arrays, every daemon string cleaned. */

export interface SideFigure {
  readonly id: string;
  readonly label: string;
  readonly value: string;
  readonly level: ViewLevel;
}

/** One line of the table of the past. */
export interface SideTotals {
  readonly period: string;
  readonly runs: string;
  readonly cleanups: string;
  readonly freed: string;
}

export interface SideCleanup {
  readonly state: string;
  readonly stateLevel: ViewLevel;
  readonly reason: string;
  readonly check: boolean;
  /** The rows that *Clean…* takes: something to clean, and an action that the timer may run too. None greys the button. */
  readonly cleanRows: readonly RowId[];
  readonly cleanNote: string;
  readonly stop: CleanupControls['stop'];
  readonly stopText: string;
  readonly lastCheck: string;
  readonly lastCleanup: string;
  readonly totals: readonly SideTotals[];
  readonly results: CleanupControls['results'];
}

export interface SideView {
  readonly notice: string;
  readonly noticeLevel: ViewLevel;
  readonly reminders: readonly Reminder[];
  readonly actions: readonly { readonly id: PageAction; readonly label: string }[];
  readonly gpu: GpuView;
  readonly figures: readonly SideFigure[];
  readonly cleanup: SideCleanup;
}
