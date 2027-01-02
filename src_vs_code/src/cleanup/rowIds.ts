/**
 * The cleanup rows the panel offers a button for (E6.S3, plan §15j M8) — a COMPILED, closed enum: the page may send only
 * these, by value, and the host maps each to the action of the same id. They are the rows `preview --all` reports
 * (`CleanupPreview.Build`: A4, A5, A5Testcontainers, A6, A6Unused, A7, A8, A9); every member is an id of the
 * compiled action registry. A1–A3 and A10–A12, which §7.2 lists as "further
 * rows", have no preview row, so they have no button here.
 *
 * <p>Deliberately not imported from `root/`: the panel's message validator (`panel/messages.ts`) reads it, and no panel
 * module may import anything under `src/root/`.</p>
 */
export const ROW_IDS = ['A4', 'A5', 'A5Testcontainers', 'A6', 'A6Unused', 'A7', 'A8', 'A9'] as const;

export type RowId = (typeof ROW_IDS)[number];

/** What may be cleaned on a server. A4 is not here: an unattached volume there can hold a database. A new row is not either, until it is named. */
export const SERVER_ROW_IDS: readonly string[] = ['A5', 'A5Testcontainers', 'A6', 'A6Unused', 'A7', 'A8', 'A9'] satisfies readonly RowId[];

/** What may be cleaned on a server too, but by a button of its own: never beside another action. */
export const SERVER_ALONE_IDS: readonly string[] = ['A24'];

/** Every action with a question of its own. WSL containers (A25 to A27) exist on Windows only, so no server has them. */
export const ALONE_IDS: readonly string[] = [...SERVER_ALONE_IDS, 'A25', 'A26', 'A27'];

export function rowIdOf(value: unknown): RowId | undefined {
  return ROW_IDS.find((id) => id === value);
}
