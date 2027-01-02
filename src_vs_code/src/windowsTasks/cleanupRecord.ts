import { parseRuns, type RunLine, type RunLineAction } from '../cleanup/runAnswers';
import { DAEMON_EXIT } from '../client/exitCodes';
import type { JsonObject } from '../client/outcome';
import type { WindowsCareClient } from '../client/WindowsCareClient';
import { isJson, list, text } from '../panel/read';
import type { LastRun } from '../scheduler/schedulerAnswer';
import { utcInstantOf } from '../shared/instants';
import { whyNotRead } from './cleanupState';

/**
 * What the last run of the cleanup task did: Task Scheduler knows when it began and how it ended, and the run records of the Windows program
 * know what it deleted. A record belongs to that run only when the timer started it, when it holds the cleanup (A23), and when it began with it.
 */

const A23 = 'A23';

/** Task Scheduler names whole seconds, cut; the program starts after that, and a busy PC may take its time. */
const BEFORE_MS = 1_000;
const AFTER_MS = 120_000;

/** With these ends, and with every code of Task Scheduler itself, the program wrote no record. An older one must not be shown for it. */
const WITHOUT_RECORD: ReadonlySet<number> = new Set([DAEMON_EXIT.usage, DAEMON_EXIT.busy, DAEMON_EXIT.observeOnly, DAEMON_EXIT.notAsRoot]);
const LARGEST_EXIT = 0xffff;
/** `SCHED_S_TASK_TERMINATED`: the run began and was stopped. */
const STOPPED = 0x41306;

export type Ran = Extract<LastRun, { kind: 'ran' }>;

export interface CleanupRecord {
  readonly line: RunLine;
  readonly action: RunLineAction;
  /** How many entries the record lists as not deleted. The list is cut, so it is a lower bound when it is full. */
  readonly listed: number | undefined;
  /** Why it did nothing, in the words of the program. */
  readonly reason: string;
}

export type CleanupRecordRead =
  | { readonly kind: 'none' }
  | { readonly kind: 'unreadable'; readonly reason: string }
  | { readonly kind: 'found'; readonly record: CleanupRecord };

type Reader = Pick<WindowsCareClient, 'read'>;
type Found = Pick<CleanupRecord, 'line' | 'action'>;

export function mayHaveRecord({ result }: Ran): boolean {
  return (result <= LARGEST_EXIT || result === STOPPED) && !WITHOUT_RECORD.has(result);
}

function belongs({ trigger }: RunLine, apartMs: number): boolean {
  return trigger === 'timer' && apartMs >= -BEFORE_MS && apartMs <= AFTER_MS;
}

function ofCleanup(line: RunLine, startedMs: number): { readonly found: Found; readonly apartMs: number }[] {
  const action = line.actions.find(({ id }) => id === A23);
  const apartMs = Date.parse(line.startedAt) - startedMs;

  return action !== undefined && belongs(line, apartMs) ? [{ found: { line, action }, apartMs: Math.abs(apartMs) }] : [];
}

/** The record that began nearest to the start that Task Scheduler names. */
export function recordOf(lines: readonly RunLine[], startedMs: number): Found | undefined {
  return lines.flatMap((line) => ofCleanup(line, startedMs)).sort((a, b) => a.apartMs - b.apartMs)[0]?.found;
}

function objectOf(value: unknown): JsonObject {
  return isJson(value) ? value : {};
}

/** The cleanup in the detail of a run; empty when the program does not give it. */
async function detailOf(client: Reader, runId: string | undefined): Promise<JsonObject> {
  const show = runId === undefined ? undefined : await client.read({ read: 'runsShow', runId });

  return show?.kind === 'read' ? objectOf(list(show.body.detail, 'actions').find(({ id }) => id === A23)) : {};
}

/** What only the detail of the run has: the list of what stayed, and why the cleanup did nothing. */
async function detailed(client: Reader, found: Found): Promise<CleanupRecord> {
  const detail = await detailOf(client, found.line.runId);
  const { notRemoved } = objectOf(detail.run);

  return { ...found, listed: Array.isArray(notRemoved) ? notRemoved.length : undefined, reason: text(detail, 'reason', '') };
}

async function foundIn(client: Reader, found: Found | undefined): Promise<CleanupRecordRead> {
  return found === undefined ? { kind: 'none' } : { kind: 'found', record: await detailed(client, found) };
}

/** The record of this last run. A miss is an answer too: the program may not have written it yet, or the history was cleared. */
export async function readCleanupRecord(client: Reader, ran: Ran, nowUtcMs: number): Promise<CleanupRecordRead> {
  const startedMs = Date.parse(ran.utc);
  if (!Number.isFinite(startedMs)) {
    return { kind: 'unreadable', reason: 'Task Scheduler named no time of the last run' };
  }
  const to = Math.max(startedMs, Math.min(nowUtcMs, startedMs + AFTER_MS)) + 1_000;
  const runs = await client.read({ read: 'runs', from: utcInstantOf(startedMs - BEFORE_MS), to: utcInstantOf(to) });

  return runs.kind === 'read' ? foundIn(client, recordOf(parseRuns(runs.body), startedMs)) : { kind: 'unreadable', reason: whyNotRead(runs) };
}
