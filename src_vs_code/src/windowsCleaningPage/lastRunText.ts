import type { ViewLevel } from '../shared/viewLevel';
import { DAEMON_EXIT } from '../client/exitCodes';
import { SCHEDULER_RESULT, type LastRun } from '../scheduler/schedulerAnswer';
import { localTimeOf } from '../text/format';
import { safeText } from '../text/safeText';
import { entries, logicalSize } from '../windowsTasks/cleanupPrompts';
import type { CleanupRecord, CleanupRecordRead, Ran } from '../windowsTasks/cleanupRecord';
import { resultWords } from '../windowsTasks/tasksView';
import type { CleaningLine } from './cleaningView';

/** The last run of the cleanup in words: what it deleted, that it only counted, or why it did nothing. An interrupted run is never called finished. */

interface Part {
  readonly text: string;
  readonly level: ViewLevel;
}

const REASON_MAX = 300;

const STOPPED: Part = { text: 'It was stopped at its time limit. The next run goes on.', level: 'warn' };

/** The ends that say all by themselves. */
const ENDS: Readonly<Record<number, Part>> = {
  [DAEMON_EXIT.busy]: { text: 'It did nothing, because another run was busy. The next run tries again.', level: 'none' },
  [DAEMON_EXIT.notAsRoot]: { text: 'It refused to work, because Windows gives every program administrator rights here. Switch UAC on, or use a normal account.', level: 'warn' },
  [DAEMON_EXIT.observeOnly]: { text: 'It did nothing, because the settings file of the Windows program had an error.', level: 'warn' },
  [DAEMON_EXIT.taskEnded]: STOPPED,
  [SCHEDULER_RESULT.timeLimit]: STOPPED,
};

const OTHERS = 'Others could not be deleted completely for another reason.';

function sentences(...all: readonly string[]): string {
  return all.filter((text) => text !== '').join(' ');
}

function inUse(count: number): string {
  return count === 0 ? '' : `${entries(count)} stayed because a program uses ${count === 1 ? 'it' : 'them'}.`;
}

function stayedByList(listed: number, cut: number): string {
  return listed === 0 ? '' : `${listed >= cut ? 'At least ' : ''}${listed} could not be deleted completely, for example because a program uses ${listed === 1 ? 'it' : 'them'}.`;
}

/** The exact number when the program counted it. An older program only has a list, which is cut: then a full list is "at least". */
function stayed({ action: { keptInUse }, listed = 0 }: CleanupRecord, cut: number): string {
  return keptInUse === undefined ? stayedByList(listed, cut) : sentences(inUse(keptInUse), listed > keptInUse ? OTHERS : '');
}

function deleted(record: CleanupRecord, cut: number): string {
  const { count, freedBytes } = record.action;

  return sentences(`${entries(count)} deleted, ${logicalSize(freedBytes)}.`, stayed(record, cut));
}

/** What the program recorded of the cleanup, by its status. */
const STATES: Readonly<Record<string, (record: CleanupRecord, cut: number) => Part>> = {
  ran: (record, cut) => ({ text: deleted(record, cut), level: 'none' }),
  dryRun: () => ({ text: 'It only counted: nothing was deleted.', level: 'none' }),
  failed: (record, cut) => ({ text: `${deleted(record, cut)} It ended with an error.`, level: 'warn' }),
  interrupted: (record, cut) => ({ text: `${deleted(record, cut)} It was interrupted. The next run goes on.`, level: 'warn' }),
};

function didNothing({ reason }: CleanupRecord): Part {
  return { text: reason === '' ? 'It did nothing.' : `It did nothing: ${safeText(reason, REASON_MAX)}`, level: 'warn' };
}

function recorded(record: CleanupRecord, cut: number): Part {
  const { status } = record.action;

  return Object.hasOwn(STATES, status) ? (STATES[status] as (r: CleanupRecord, c: number) => Part)(record, cut) : didNothing(record);
}

function withoutRecord(read: Exclude<CleanupRecordRead, { kind: 'found' }> | undefined): Part {
  if (read === undefined) {
    return { text: 'Reading what it did…', level: 'none' };
  }

  return read.kind === 'none' ? { text: 'There is no record of what it did.', level: 'none' } : { text: `What it did could not be read: ${safeText(read.reason, REASON_MAX)}`, level: 'warn' };
}

/** An end that says nothing by itself: an error code of the program or of Task Scheduler. */
function otherEnd(result: number): Part[] {
  return result === DAEMON_EXIT.ok ? [] : [{ text: `It ended with: ${resultWords(result)}.`, level: 'warn' }];
}

function endOf(result: number): Part[] {
  return Object.hasOwn(ENDS, result) ? [ENDS[result] as Part] : [];
}

function partsOf({ result }: Ran, read: CleanupRecordRead | undefined, cut: number): Part[] {
  const end = endOf(result);
  if (read?.kind === 'found') {
    return [recorded(read.record, cut), ...end];
  }

  return end.length === 0 ? [...otherEnd(result), withoutRecord(read)] : end;
}

/** `cut`: how many entries the list of a record holds at most. */
export function lastRunLine(last: LastRun, read: CleanupRecordRead | undefined, { cut, now }: { readonly cut: number; readonly now: number }): CleaningLine {
  if (last.kind === 'never') {
    return { text: 'It has not run yet.', level: 'none' };
  }
  const parts = partsOf(last, read, cut);

  return { text: [`Last run: ${localTimeOf(last.utc, now, 'today ')}.`, ...parts.map(({ text }) => text)].join(' '), level: parts.some(({ level }) => level === 'warn') ? 'warn' : 'none' };
}
