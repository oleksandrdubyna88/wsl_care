import type { RowId } from '../cleanup/rowIds';
import type { CleanupControls, GpuView, PageAction, ViewLevel } from '../panel/view';
import type { Reminder } from '../reminders/reminders';

/** What the host posts to the side panel (`media/side.js`): plain strings, numbers and arrays, every daemon string cleaned. */

export interface SideFigure {
  readonly id: string;
  readonly label: string;
  readonly value: string;
  readonly level: ViewLevel;
  /** All of it, when `value` is the short form. */
  readonly full?: string;
}

/** One line of the table of the past. */
export interface SideTotals {
  readonly period: string;
  readonly runs: string;
  readonly cleanups: string;
  readonly freed: string;
}

/** An alert of this PC: one line that stays in its place whatever machine is chosen, and its whole text on a click. */
export interface SideAlert {
  readonly level: GpuView['alerts'][number]['level'];
  readonly line: string;
  readonly details: readonly string[];
  readonly button: GpuView['alerts'][number]['button'];
}

export type OldFigures = 'no' | 'reading' | 'failed';

/** Why there are no figures, or why they are old; empty words when the newest read is good. */
export interface SideProblem {
  readonly title: string;
  readonly text: string;
  readonly level: ViewLevel;
  /** When a server is asked again. */
  readonly next: string;
}

export interface SideCleanup {
  /** One line that is always there: what a cleanup does now, or why it can not start. */
  readonly line: string;
  readonly check: boolean;
  /** The rows that *Clean…* takes: something to clean, and an action that the timer may run too. None greys the button. */
  readonly cleanRows: readonly RowId[];
  /** In the place of *Clean…*. */
  readonly stop: CleanupControls['stop'];
  /** What does not fit in the line. */
  readonly notes: CleanupControls['results'];
  readonly past: readonly SideFigure[];
  readonly totals: readonly SideTotals[];
  readonly results: CleanupControls['results'];
}

export interface SideView {
  readonly alerts: readonly SideAlert[];
  readonly problem: SideProblem;
  readonly reminders: readonly Reminder[];
  readonly actions: readonly { readonly id: PageAction; readonly label: string }[];
  /** The figures are the last ones: a newer answer is on its way, or it did not come. */
  readonly old: OldFigures;
  readonly figures: readonly SideFigure[];
  readonly ofThisPc: readonly SideFigure[];
  readonly cleanup: SideCleanup;
}
