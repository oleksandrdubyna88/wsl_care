import type { VerbOutcome } from '../client/outcome';
import { rowIdOf, type RowId } from '../cleanup/rowIds';
import type { Snapshot } from '../state/outcomeStore';
import { list, text } from './read';
import type { CleanupControls } from './view';

/** Which rows the one *Clean…* button may take. Pure. */

export function bodyOfPreview(preview: VerbOutcome | undefined): unknown {
  return preview?.kind === 'answered' && preview.answer.verb === 'preview' ? preview.answer.body : undefined;
}

/** The rows a button may clean and the timer may clean too, by the daemon's own `auto`. */
function timerRows(snapshot: Snapshot): ReadonlySet<string> {
  return new Set(list(bodyOfPreview(snapshot.preview), 'rows').filter((row) => row.auto === true).map((row) => text(row, 'id')));
}

/** The rows with something to clean that the timer may clean too; none while the controls are greyed. */
export function eligibleRows(controls: CleanupControls, snapshot: Snapshot): readonly RowId[] {
  const timer = timerRows(snapshot);

  return controls.enabled ? controls.rows.filter((row) => row.enabled && timer.has(row.rowId)).flatMap((row) => rowIdOf(row.rowId) ?? []) : [];
}
