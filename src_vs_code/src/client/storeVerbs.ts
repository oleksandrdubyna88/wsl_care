import { runReadTail, type HistoryRead } from './verbs';

/**
 * The daemon's words for the log database (#285): `runs export` on each machine, and the `store` verbs of the bundled Windows exe.
 * A machine's id comes from its own answer, so only the one shape that the daemon writes may go into a command line.
 */

const SOURCE_ID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/** The id of a machine's run records, as `status` and `store status` name it. */
export type SourceId = string & { readonly sourceId: true };

export function sourceIdOf(value: unknown): SourceId | undefined {
  return typeof value === 'string' && SOURCE_ID.test(value) ? (value as SourceId) : undefined;
}

/** Asked with the request on stdin, also on a server: none of its values is in the command line. */
export const EXPORT_TAIL: readonly string[] = ['runs', 'export', '-'];

export const STORE_STATUS_TAIL: readonly string[] = ['store', 'status'];

export function storeRequestTail(id: SourceId): readonly string[] {
  return ['store', 'request', '--source', id];
}

export function storeAddTail(name: string): readonly string[] {
  return ['store', 'add', '-', '--name', name];
}

/** The same question that the machine itself would get, asked of its collected runs; `shared`: of the database of all PCs. */
export function storeReadTail(id: SourceId, shared: boolean, request: HistoryRead): readonly string[] {
  return ['store', 'read', '--source', id, ...(shared ? ['--shared'] : []), ...runReadTail(request)];
}
