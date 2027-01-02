/**
 * A list with a box for each line, as VS Code's quick pick shows it. VS Code knows headings and lines only, so "All of this volume" is a
 * line of its own: pressing it ticks or unticks the lines it covers. What is ticked is decided here and nowhere else. Pure.
 */

export type PickRow =
  | { readonly kind: 'heading'; readonly label: string }
  | { readonly kind: 'line'; readonly id: string; readonly label: string; readonly description: string; readonly detail?: string; readonly ticked: boolean }
  /** Ticks or unticks every line of `covers`. */
  | { readonly kind: 'all'; readonly id: string; readonly label: string; readonly detail?: string; readonly covers: readonly string[] };

export interface PickList {
  readonly title: string;
  readonly placeholder: string;
  readonly rows: readonly PickRow[];
}

type AllRow = Extract<PickRow, { kind: 'all' }>;

function allRows({ rows }: PickList): readonly AllRow[] {
  return rows.filter((row): row is AllRow => row.kind === 'all');
}

function lineIds({ rows }: PickList): readonly string[] {
  return rows.flatMap((row) => (row.kind === 'line' ? [row.id] : []));
}

/** The lines of `ticked`, and each "All" line whose lines are all in it. */
function withAll(list: PickList, ticked: ReadonlySet<string>): ReadonlySet<string> {
  return new Set([...ticked, ...allRows(list).filter(({ covers }) => covers.every((id) => ticked.has(id))).map(({ id }) => id)]);
}

/** What is ticked when the list opens. */
export function tickedFirst(list: PickList): ReadonlySet<string> {
  return withAll(list, new Set(list.rows.flatMap((row) => (row.kind === 'line' && row.ticked ? [row.id] : []))));
}

export interface Ticks {
  /** Every ticked line, the "All" lines among them. */
  readonly ticked: ReadonlySet<string>;
  /** An "All" line was pressed, so lines changed that a typed filter may hide. */
  readonly whole: boolean;
}

/** What is ticked after a press: `before` was ticked, and VS Code says `now`. */
export function tickedAfter(list: PickList, before: ReadonlySet<string>, now: ReadonlySet<string>): Ticks {
  const pressed = allRows(list).filter(({ id }) => before.has(id) !== now.has(id));
  const lines = new Set(lineIds(list).filter((id) => now.has(id)));
  for (const { id, covers } of pressed) {
    covers.forEach((line) => { lines[now.has(id) ? 'add' : 'delete'](line); });
  }

  return { ticked: withAll(list, lines), whole: pressed.length > 0 };
}

/** The ticked lines alone, in the order of the list: what an answer is made of. */
export function answerOf(list: PickList, ticked: ReadonlySet<string>): readonly string[] {
  return lineIds(list).filter((id) => ticked.has(id));
}

export function sameTicks(a: ReadonlySet<string>, b: ReadonlySet<string>): boolean {
  return a.size === b.size && [...a].every((id) => b.has(id));
}
